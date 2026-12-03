using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;
using ScreenReplay;

class CaptureHealthIntegration : Form {
    readonly string root;
    readonly CaptureEngine engine;
    DesktopReference reference;
    double desktopPeak;
    int resets;
    bool injected;
    readonly List<string> messages=new List<string>();
    readonly List<string> checks=new List<string>();
    static int exitCode=1;
    CaptureHealthIntegration(string root) {
        this.root=root;engine=new CaptureEngine(AppDomain.CurrentDomain.BaseDirectory,root);
        engine.Options.Minutes=1;engine.Options.Folder=Path.Combine(root,"recordings");
        Text="ScreenReplay 冻结恢复验证";FormBorderStyle=FormBorderStyle.None;TopMost=true;
        StartPosition=FormStartPosition.Manual;Bounds=DesktopReference.Bounds(engine.Options.Monitor)??Screen.PrimaryScreen.Bounds;
        BackColor=Color.RoyalBlue;
        Controls.Add(new Label{Text="屏幕回放：自动恢复测试\n测试完成后自动关闭",ForeColor=Color.White,Font=new Font("Microsoft YaHei UI",28),AutoSize=true,Location=new Point(80,80)});
        Shown+=async(s,e)=>await Test();
    }
    [STAThread]static int Main(string[] args){Native.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new CaptureHealthIntegration(args[0]));return exitCode;}
    void Log(string text){messages.Add(text);File.AppendAllText(Path.Combine(root,"progress.txt"),DateTime.Now.ToString("s")+" "+text+Environment.NewLine);}
    void Assert(bool ok,string text){if(!ok)throw new Exception(text);checks.Add(text);Log("PASS: "+text);}
    async Task<string> AudioState() {
        var inputs=Json.List((await engine.Client.Call("GetInputList"))["inputs"]).Select(Json.Map).Where(x=>Json.Str(x,"inputKind").StartsWith("wasapi"));
        var states=new List<object>();
        foreach(var input in inputs){string name=Json.Str(input,"inputName");states.Add(Json.Obj("name",name,"settings",await engine.Client.Call("GetInputSettings",Json.Obj("inputName",name)),"mute",await engine.Client.Call("GetInputMute",Json.Obj("inputName",name)),"volume",await engine.Client.Call("GetInputVolume",Json.Obj("inputName",name))));}
        return Json.Encode(states);
    }
    static MemoryStream Tone() {
        var stream=new MemoryStream();var w=new BinaryWriter(stream);int size=48000*2;
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+size);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(48000);w.Write(96000);w.Write((short)2);w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(size);
        for(int i=0;i<48000;i++)w.Write((short)(Math.Sin(i*2*Math.PI*440/48000)*1800));stream.Position=0;return stream;
    }
    async Task Test() {
        string replay="",record="";int obsPid=0;
        try {
            reference=new DesktopReference(Handle);
            engine.Notice+=Log;
            engine.Client.Event+=(name,d)=>{if(name!="InputVolumeMeters"||!d.ContainsKey("inputs"))return;foreach(var item in Json.List(d["inputs"])){var input=Json.Map(item);if(!Json.Str(input,"inputName").StartsWith("电脑声音 ")||!input.ContainsKey("inputLevelsMul"))continue;foreach(var level in Json.List(input["inputLevelsMul"])){var channel=Json.List(level);if(channel.Length>1)desktopPeak=Math.Max(desktopPeak,Convert.ToDouble(channel[1]));}}};
            await engine.Initialize();Bounds=DesktopReference.Bounds(engine.Options.Monitor)??Screen.PrimaryScreen.Bounds;obsPid=engine.EngineProcessId;
            var display=await engine.Client.Call("GetSceneItemId",Json.Obj("sceneName","ScreenReplay","sourceName","整屏画面"));int displayId=(int)Json.Num(display,"sceneItemId");
            await engine.Client.Call("SetSceneItemEnabled",Json.Obj("sceneName","ScreenReplay","sceneItemId",displayId,"sceneItemEnabled",false));
            if(Json.Bool(await engine.Client.Call("GetSceneItemEnabled",Json.Obj("sceneName","ScreenReplay","sceneItemId",displayId)),"sceneItemEnabled"))throw new Exception("Hidden-display fixture was not applied");
            await engine.Initialize();
            Assert(Json.Bool(await engine.Client.Call("GetSceneItemEnabled",Json.Obj("sceneName","ScreenReplay","sceneItemId",displayId)),"sceneItemEnabled"),"Initialization restores a hidden display in an existing replay scene");
            await engine.StartReplay();await engine.ToggleRecord();
            await Task.Delay(17000);
            var reconnectBefore=await engine.Client.Call("GetRecordStatus");
            await engine.Client.Call("SetSceneItemEnabled",Json.Obj("sceneName","ScreenReplay","sceneItemId",displayId,"sceneItemEnabled",false));
            engine.Client.Dispose();await engine.Initialize();
            var reconnectAfter=await engine.Client.Call("GetRecordStatus");
            Assert(Json.Bool(await engine.Client.Call("GetSceneItemEnabled",Json.Obj("sceneName","ScreenReplay","sceneItemId",displayId)),"sceneItemEnabled")&&engine.EngineProcessId==obsPid&&engine.ReplayActive&&engine.RecordActive&&Json.Num(reconnectAfter,"outputDuration")>=Json.Num(reconnectBefore,"outputDuration"),"Reconnection restores a hidden display without restarting OBS or active outputs");
            await Task.Delay(2000);
            byte[] frozen=await engine.CaptureSample();var real=reference.Capture(engine.Options.Monitor);
            Assert(real!=null,"Independent desktop capture is available");
            Assert(FreezeDetector.Difference(frozen,real)<.10,"OBS and desktop capture select the same monitor");
            string audioBefore=await AudioState();
            var before=await engine.Client.Call("GetRecordStatus");
            var events=new List<string>();engine.Client.Event+=(name,d)=>{if(name=="RecordStateChanged"||name=="ReplayBufferStateChanged")events.Add(name+":"+Json.Str(d,"outputState"));};
            var health=new CaptureHealth(async()=>injected?frozen:await engine.CaptureSample(),()=>reference.Capture(engine.Options.Monitor),async()=>{resets++;await engine.RecoverCapture();injected=false;},Log);
            await health.Check(DesktopReference.Now);
            // Exercise actual scheduler and desktop probe. Only the incoming OBS sample is
            // held constant to model WGC handing OBS the same texture after a device event.
            injected=true;BackColor=Color.OrangeRed;
            using(var tone=Tone())using(var player=new SoundPlayer(tone)) {
                player.Play();
                for(int i=0;i<5;i++){await Task.Delay(10500);await health.Check(DesktopReference.Now);}
                player.Play();await Task.Delay(2500);
            }
            Assert(resets==1,"Frozen-sample injection triggered exactly one real source rebuild");
            Assert(messages.Any(x=>x.StartsWith("画面恢复已验证")),"Fresh OBS frames after rebuild were verified against desktop");
            await engine.RefreshStatus();var after=await engine.Client.Call("GetRecordStatus");
            Assert(engine.EngineProcessId==obsPid&&engine.ReplayActive&&engine.RecordActive,"Same OBS process, replay and recording remain active");
            Assert(Json.Num(after,"outputDuration")>Json.Num(before,"outputDuration")+40000,"Recording duration continues without resetting");
            Assert(events.Count==0,"No replay/record stop or restart events during recovery");
            Assert(audioBefore==await AudioState(),"Desktop and microphone settings, mute and volume are unchanged");
            Assert(desktopPeak>.001,"Desktop test tone reached OBS audio input");
            // Use a third visual state to ensure the saved output contains fresh frames.
            BackColor=Color.MediumSeaGreen;await Task.Delay(4000);
            replay=await engine.SaveReplay();await engine.StopRecording();record=engine.LastSaved;
            await engine.StopRecording();
            Assert(!Json.Bool(await engine.Client.Call("GetRecordStatus"),"outputActive"),"Repeated stop remains stopped instead of starting a new recording");
            await engine.StopReplay();
            exitCode=0;
        }catch(Exception e){Log("FAIL: "+e);}
        {
            try{await engine.Shutdown();}catch(Exception e){Log("Shutdown: "+e.Message);exitCode=1;}
            engine.Dispose();if(reference!=null)reference.Dispose();
            File.WriteAllText(Path.Combine(root,"result.json"),Json.Encode(Json.Obj("passed",exitCode==0,"checks",checks,"sourceRebuilds",resets,"desktopPeak",desktopPeak,"obsPid",obsPid,"replay",replay,"record",record,"messages",messages)));
            Close();
        }
    }
    protected override void WndProc(ref Message m){if(reference!=null)reference.Message(m.Msg,m.WParam,m.LParam);base.WndProc(ref m);}
}
