using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ScreenReplay;

class AudioRoutingTests {
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;Console.WriteLine("PASS "+message);}
    sealed class FakeObs {
        internal readonly Dictionary<string,Dictionary<string,object>> Inputs=new Dictionary<string,Dictionary<string,object>>();
        internal readonly Dictionary<string,string> Devices=new Dictionary<string,string>();
        internal readonly List<string> Calls=new List<string>();
        internal void Add(string name,string kind,string device){Inputs[name]=Json.Obj("inputName",name,"inputKind",kind);Devices[name]=device;}
        internal Task<Dictionary<string,object>> Call(string kind,Dictionary<string,object> data){
            Calls.Add(kind);
            if(kind=="GetInputList")return Task.FromResult(Json.Obj("inputs",Inputs.Values.Cast<object>().ToArray()));
            string name=Json.Str(data,"inputName");
            if(kind=="RemoveInput"){Inputs.Remove(name);Devices.Remove(name);}
            if(kind=="CreateInput")Add(name,Json.Str(data,"inputKind"),Json.Str(Json.Map(data["inputSettings"]),"device_id"));
            if(kind=="SetInputSettings")Devices[name]=Json.Str(Json.Map(data["inputSettings"]),"device_id");
            return Task.FromResult(Json.Obj());
        }
    }
    static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine(checks+" audio routing checks passed");return 0;}catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}}
    static async Task Run(){
        var settings=new Settings{Desktop=true,Microphone=true,Mic="default"};
        var plan=AudioRouting.Plan(settings,"wired-output","wired-mic",new[]{"wired-mic","bluetooth-mic"});
        Check(plan.Count==2&&plan.All(x=>!x.Device.Contains("bluetooth")),"only current playback and multimedia microphone are captured");
        Check(plan.All(x=>x.Device!="default"),"OBS communication-default microphone is never used implicitly");
        var obs=new FakeObs();
        obs.Add("电脑声音设备","wasapi_output_capture","default");
        obs.Add("电脑声音 1","wasapi_output_capture","bluetooth-output");
        obs.Add("电脑声音 2","wasapi_output_capture","spare-output");
        obs.Add("麦克风","wasapi_input_capture","default");
        obs.Add("整屏画面","monitor_capture","display");
        await AudioRouting.Apply(obs.Call,plan);
        Check(obs.Inputs.Count==3&&obs.Devices["电脑声音 1"]=="wired-output"&&obs.Devices["麦克风"]=="wired-mic","legacy all-output scene migrates to selected devices");
        Check(!obs.Inputs.ContainsKey("电脑声音设备")&&!obs.Inputs.ContainsKey("电脑声音 2")&&obs.Calls.Contains("RemoveInput"),"unused device sources are removed, not merely muted");
        Check(obs.Devices["整屏画面"]=="display","screen capture remains unchanged");
        settings.Mic="bluetooth-mic";
        plan=AudioRouting.Plan(settings,"wired-output","wired-mic",new[]{"wired-mic","bluetooth-mic"});
        Check(plan.Single(x=>x.Kind=="wasapi_input_capture").Device=="bluetooth-mic","explicit microphone choice is respected");
        plan=AudioRouting.Plan(settings,"wired-output","wired-mic",new[]{"wired-mic"});
        Check(plan.All(x=>x.Kind!="wasapi_input_capture"),"missing selected microphone never falls back to another device");
        settings.Desktop=false;settings.Microphone=false;
        await AudioRouting.Apply(obs.Call,AudioRouting.Plan(settings,"wired-output","wired-mic",new[]{"wired-mic"}));
        Check(obs.Inputs.Count==1&&obs.Inputs.ContainsKey("整屏画面"),"disabling audio releases all owned audio sources");
        settings.Desktop=true;settings.Microphone=true;settings.Mic="default";
        await AudioRouting.Apply(obs.Call,AudioRouting.Plan(settings,"new-output","new-mic",new[]{"new-mic"}));
        Check(obs.Devices["电脑声音 1"]=="new-output"&&obs.Devices["麦克风"]=="new-mic","new defaults recreate only the new selected routes");
        Check(AudioRouting.Plan(settings,null,null,new string[0]).Count==0,"absent endpoints do not trigger a default fallback");
    }
}
