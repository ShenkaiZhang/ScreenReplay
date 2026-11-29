using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace ScreenReplay {
// Endpoint discovery reads metadata only; it never opens a capture or playback stream.
public static class AudioRouting {
    public sealed class Input {
        public string Name,Kind,Device;
        public double Volume;
    }
    [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerator {}
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")] interface IEnum {
        [PreserveSig] int EnumAudioEndpoints(int flow,uint state,out ICollection collection);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice endpoint);
    }
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")] interface ICollection {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index,out IDevice endpoint);
    }
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("D666063F-1587-4E43-81F1-B948E807363F")] interface IDevice {
        [PreserveSig] int Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object value);
        [PreserveSig] int OpenPropertyStore(uint access,out IProperties store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);
        [PreserveSig] int GetState(out uint state);
    }
    [StructLayout(LayoutKind.Sequential)] struct Key {public Guid Guid;public uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Variant {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }
    [ComImport,InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")] interface IProperties {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index,out Key key);
        [PreserveSig] int GetValue(ref Key key,out Variant value);
    }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Variant value);
    static void Release(object value){if(value!=null&&Marshal.IsComObject(value))Marshal.ReleaseComObject(value);}
    public static string DefaultDevice(bool capture) {
        IEnum e=null;IDevice d=null;
        try {
            e=(IEnum)new Enumerator();
            // eMultimedia: OBS's "default" microphone uses eCommunications instead.
            if(e.GetDefaultAudioEndpoint(capture?1:0,1,out d)<0||d==null)return null;
            string id;uint state;if(d.GetState(out state)<0||state!=1||d.GetId(out id)<0)return null;return id;
        }finally{Release(d);Release(e);}
    }
    public static List<Choice> Microphones() {
        var result=new List<Choice>{new Choice("默认麦克风（跟随系统输入）","default")};
        IEnum e=null;ICollection collection=null;
        try {
            e=(IEnum)new Enumerator();Marshal.ThrowExceptionForHR(e.EnumAudioEndpoints(1,1,out collection));
            uint count;Marshal.ThrowExceptionForHR(collection.GetCount(out count));
            for(uint i=0;i<count;i++) {
                IDevice d=null;IProperties p=null;
                try {
                    if(collection.Item(i,out d)<0||d==null)continue;
                    string id;if(d.GetId(out id)<0)continue;
                    string name="麦克风";
                    if(d.OpenPropertyStore(0,out p)>=0&&p!=null) {
                        var key=new Key{Guid=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Id=14};Variant v;
                        if(p.GetValue(ref key,out v)>=0)try{if(v.Type==31)name=Marshal.PtrToStringUni(v.Pointer);}finally{PropVariantClear(ref v);}
                    }
                    result.Add(new Choice(name,id));
                }finally{Release(p);Release(d);}
            }
        }finally{Release(collection);Release(e);}
        return result;
    }
    public static List<Input> Plan(Settings options,string playback,string microphone,IEnumerable<string> availableMicrophones) {
        var plan=new List<Input>();
        if(options.Desktop&&!string.IsNullOrEmpty(playback))plan.Add(new Input{Name="电脑声音 1",Kind="wasapi_output_capture",Device=playback,Volume=options.DesktopVolume});
        string selected=options.Mic=="default"?microphone:options.Mic;
        if(options.Microphone&&!string.IsNullOrEmpty(selected)&&availableMicrophones.Contains(selected))
            plan.Add(new Input{Name="麦克风",Kind="wasapi_input_capture",Device=selected,Volume=options.MicVolume});
        return plan;
    }
    static bool Owned(string name){return name=="麦克风"||name=="电脑声音设备"||name.StartsWith("电脑声音 ",StringComparison.Ordinal);}
    public static async Task Apply(Func<string,Dictionary<string,object>,Task<Dictionary<string,object>>> call,List<Input> plan) {
        var reply=await call("GetInputList",null);
        var existing=Json.List(reply["inputs"]).Select(Json.Map).ToDictionary(x=>Json.Str(x,"inputName"));
        // Muting is insufficient: WASAPI keeps the device open. Remove obsolete sources.
        foreach(var item in existing.ToArray()) {
            var desired=plan.FirstOrDefault(x=>x.Name==item.Key);
            if(Owned(item.Key)&&(desired==null||Json.Str(item.Value,"inputKind")!=desired.Kind)) {
                await call("RemoveInput",Json.Obj("inputName",item.Key));existing.Remove(item.Key);
            }
        }
        foreach(var input in plan) {
            var settings=Json.Obj("device_id",input.Device,"use_device_timing",false);
            if(!existing.ContainsKey(input.Name))await call("CreateInput",Json.Obj("sceneName","ScreenReplay","inputName",input.Name,"inputKind",input.Kind,"inputSettings",settings,"sceneItemEnabled",true));
            else await call("SetInputSettings",Json.Obj("inputName",input.Name,"inputSettings",settings,"overlay",true));
            await call("SetInputMute",Json.Obj("inputName",input.Name,"inputMuted",false));
            await call("SetInputVolume",Json.Obj("inputName",input.Name,"inputVolumeMul",input.Volume));
        }
    }
}
}
