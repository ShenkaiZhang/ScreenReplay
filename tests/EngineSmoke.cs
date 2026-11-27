using System;
using System.IO;
using System.Threading.Tasks;
using System.Net.WebSockets;
using System.Reflection;
using ScreenReplay;
class EngineSmoke {
    static void Check(bool value,string message){if(!value)throw new Exception(message);}
    static async Task Run(string root,string data){
        var engine=new CaptureEngine(root,data);engine.Notice+=Console.WriteLine;
        Exception failure=null;
        try{
            Check(!engine.Options.AutoStart&&!engine.Options.AutoReplay,"Dirty initial preferences");
            engine.Options.Folder=Path.Combine(data,"test-recordings");
            await engine.Client.SetMeters(false);await engine.Initialize();
            Check(!engine.ReplayActive&&!engine.RecordActive,"Unexpected automatic recording");
            await engine.StartReplay();await Task.Delay(4000);
            string first=await engine.SaveReplay();Check(File.Exists(first),"Replay file missing");
            await engine.ToggleRecord();await Task.Delay(2500);await engine.ToggleRecord();string continuous=engine.LastSaved;
            int pid=engine.EngineProcessId;
            ((ClientWebSocket)typeof(ObsClient).GetField("ws",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(engine.Client)).Abort();
            await Task.Delay(300);await engine.Initialize();Check(engine.EngineProcessId==pid&&engine.ReplayActive,"Reconnect lost engine or cache");
            var video=await engine.Client.Call("GetVideoSettings");Check(Json.Num(video,"outputWidth")<=1920&&Json.Num(video,"outputHeight")<=1080,"Low-resource sizing failed");
            await engine.StopReplay();await Task.Delay(500);engine.Options.Encoder="software";await engine.Configure();
            Check(engine.EngineProcessId!=pid,"Encoder switch did not reload output");
            await engine.StartReplay();await Task.Delay(4000);string cpu=await engine.SaveReplay();Check(File.Exists(cpu),"Software replay missing");
            await engine.StopReplay();await engine.Shutdown();
            await engine.Initialize();await engine.StartReplay();await Task.Delay(2500);string restarted=await engine.SaveReplay();
            Check(File.Exists(restarted),"Save after complete restart missing");
            var result=Json.Obj("passed",true,"firstReplay",first,"continuous",continuous,"softwareReplay",cpu,"restartedReplay",restarted,"video",video,"obsVersion",EngineRuntime.Version,"retentionMinutes",engine.Options.Minutes);
            File.WriteAllText(Path.Combine(data,"integration-result.json"),Json.Encode(result));
        }catch(Exception ex){failure=ex;}
        try{await engine.Shutdown();}catch(Exception ex){if(failure==null)failure=ex;}
        engine.Dispose();if(failure!=null)throw failure;
    }
    static async Task Cleanup(string root,string data){using(var engine=new CaptureEngine(root,data)){await engine.Initialize();await engine.Shutdown();}}
    [STAThread]static int Main(string[] args){try{Native.SetProcessDPIAware();if(args.Length>2&&args[2]=="--cleanup")Cleanup(args[0],args[1]).GetAwaiter().GetResult();else Run(args[0],args[1]).GetAwaiter().GetResult();return 0;}catch(Exception ex){File.WriteAllText(Path.Combine(args[1],"integration-error.txt"),ex.ToString());Console.Error.WriteLine(ex);return 1;}}
}
