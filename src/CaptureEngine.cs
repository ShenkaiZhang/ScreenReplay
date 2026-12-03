using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;

namespace ScreenReplay {
public class Choice {
    public string Name,Value;
    public Choice(string name,string value){Name=name;Value=value;}
    public override string ToString(){return Name;}
}
public class Settings {
    public int Minutes=20, Fps=30, Bitrate=6000;
    public bool LowResource=true;
    public bool Desktop=true, Microphone=true;
    public bool AutoStart=false, AutoReplay=false;
    public uint SaveKey=121, SaveModifiers=3;
    public string Monitor="", Mic="default", Folder="";
    public string Encoder="auto";
    public double DesktopVolume=1.0, MicVolume=1.0;
    public static Settings Load(string path) { try { return new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path)); } catch { return new Settings(); } }
}
public sealed class CaptureEngine : IDisposable {
    public readonly string Root,Data,Config;
    public readonly ObsClient Client=new ObsClient();
    public Settings Options;
    public List<Choice> Monitors=new List<Choice>(),Microphones=new List<Choice>();
    public event Action<string> Notice;
    public bool ReplayActive,RecordActive;
    public DateTime ReplayStarted;
    public string LastSaved="";
    Process process;
    int port;
    string password;
    readonly SemaphoreSlim initializeLock=new SemaphoreSlim(1,1);
    readonly SemaphoreSlim audioLock=new SemaphoreSlim(1,1);
    bool audioConfigured;
    string audioSignature;
    public int EngineProcessId {get{return process!=null&&!process.HasExited?process.Id:0;}}
    const string Scene="ScreenReplay", Display="整屏画面", MicName="麦克风";
    readonly bool hasNvidia=EncodingProfile.HasNvidia();
    bool softwareFallback;
    string encoderId;
    public string EncoderLabel {get{return encoderId=="obs_x264"?"CPU 软件编码":"NVIDIA NVENC";}}
    string DesiredEncoder {get{return softwareFallback&&Options.Encoder=="auto"?"obs_x264":EncodingProfile.Select(Options.Encoder,hasNvidia);}}
    public CaptureEngine(string root,string dataDirectory=null) {
        Root=root;Data=dataDirectory??EngineRuntime.DefaultData;Config=Path.Combine(EngineRuntime.RuntimeDirectory(Data),"config","obs-studio");Directory.CreateDirectory(Data);
        Options=Settings.Load(Path.Combine(Data,"settings.json"));if(string.IsNullOrWhiteSpace(Options.Folder))Options.Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ScreenReplay");
        encoderId=DesiredEncoder;
        Client.Event+=(name,d)=> { if(name=="ReplayBufferSaved") {LastSaved=Json.Str(d,"savedReplayPath");Say("回放已保存："+LastSaved);} };
    }
    public void Say(string text) { File.AppendAllText(Path.Combine(Data,"app.log"),DateTime.Now.ToString("s")+" "+text+Environment.NewLine);var h=Notice;if(h!=null)h(text); }
    static void Write(string path,string text) {Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,text,new UTF8Encoding(false));}
    public void SaveSettings(){Write(Path.Combine(Data,"settings.json"),Json.Encode(Options));}
    public async Task Initialize() {await initializeLock.WaitAsync();try{await InitializeCore();}finally{initializeLock.Release();}}
    async Task InitializeCore() {
        string exe=await EngineRuntime.EnsureAsync(Data,Say);
        string runtime=EngineRuntime.RuntimeDirectory(Data),working=Path.Combine(runtime,"bin","64bit");
        string connection=Path.Combine(Data,"connection.json");
        if(!Client.Connected&&File.Exists(connection)) {
            var c=Json.Parse(File.ReadAllText(connection));Process existing=null;
            try{existing=Process.GetProcessById((int)Json.Num(c,"pid"));}catch(ArgumentException){}
            if(existing!=null&&!existing.HasExited&&string.Equals(Json.Str(c,"config"),Config,StringComparison.OrdinalIgnoreCase)&&string.Equals(existing.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase)&&(Json.Str(c,"started")==""||Json.Str(c,"started")==existing.StartTime.ToUniversalTime().Ticks.ToString())) {
                process=existing;var retainedHandle=process.Handle;port=(int)Json.Num(c,"port");password=Json.Str(c,"password");
                for(int attempt=0;attempt<3&&!existing.HasExited;attempt++){try{await Client.Connect(port,password);break;}catch{Client.Dispose();}await Task.Delay(400);}
                if(!Client.Connected&&!existing.HasExited)throw new IOException("本程序的 OBS 仍在运行但无法连接。请先关闭 OBS 的错误提示或结束该实例，再点“重新连接”。为避免重复占用资源，不会另开一个 OBS。");
            }
        }
        if(!Client.Connected) {
            audioConfigured=false;audioSignature=null;
            encoderId=DesiredEncoder;
            var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
            byte[] secret=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(secret);password=Convert.ToBase64String(secret);
            Write(Path.Combine(Config,"plugin_config","obs-websocket","config.json"),Json.Encode(Json.Obj("first_load",false,"server_enabled",true,"server_port",port,"alerts_enabled",false,"auth_required",true,"server_password",password)));
            string appIni="[General]\nLanguage=zh-CN\nFirstRun=true\nMaxLogs=10\nEnableAutoUpdates=false\nLastVersion=536936960\n\n[Basic]\nProfile=ScreenReplay\nProfileDir=ScreenReplay\nSceneCollection=ScreenReplay\nSceneCollectionFile=ScreenReplay\n\n[BasicWindow]\nPreviewEnabled=false\nSysTrayEnabled=true\nSysTrayWhenStarted=true\nWarnBeforeStartingStream=false\nWarnBeforeStoppingStream=false\nWarnBeforeStoppingRecord=false\n";
            Write(Path.Combine(Config,"global.ini"),appIni);Write(Path.Combine(Config,"user.ini"),appIni);
            WriteProfile();
            string scenes=Path.Combine(Config,"basic","scenes","ScreenReplay.json");if(!File.Exists(scenes))Write(scenes,Json.Encode(Json.Obj("name","ScreenReplay","current_scene",Scene,"current_program_scene",Scene,"scene_order",new[]{Json.Obj("name",Scene)},"sources",new[]{Json.Obj("name",Scene,"id","scene","versioned_id","scene","settings",Json.Obj("items",new object[0]))})));
            // The downloaded portable runtime and its config live entirely in our per-user directory.
            var start=new ProcessStartInfo(exe,"--portable --multi --profile ScreenReplay --collection ScreenReplay --minimize-to-tray --disable-updater --disable-shutdown-check --only-bundled-plugins --websocket_ipv4_only") {WorkingDirectory=working,UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            process=Process.Start(start);Write(connection,Json.Encode(Json.Obj("pid",process.Id,"port",port,"password",password,"config",Config,"started",process.StartTime.ToUniversalTime().Ticks.ToString())));
            Exception last=null;
            for(int i=0;i<40;i++) { if(process.HasExited)throw new IOException("OBS 启动失败。请检查显卡驱动及 Microsoft Visual C++ x64 运行库；日志目录："+Path.Combine(Config,"logs"));try{await Client.Connect(port,password);last=null;break;}catch(Exception ex){last=ex;}await Task.Delay(600); }
            if(last!=null)throw new IOException("无法连接录制引擎",last);
        }
        // WebSocket authentication can complete before OBS finishes loading its profile and outputs.
        Exception startupError=null;
        for(int attempt=0;attempt<100;attempt++) {
            try { await RefreshStatus();startupError=null;break; }
            catch(IOException ex) { if(!ex.Message.Contains("(207)"))throw;startupError=ex; }
            await Task.Delay(250);
        }
        if(startupError!=null)throw new IOException("录制引擎仍在初始化，请稍后重新打开程序。",startupError);
        if(ReplayActive||RecordActive){var liveEncoder=await Client.Call("GetProfileParameter",Json.Obj("parameterCategory","AdvOut","parameterName","RecEncoder"));encoderId=Json.Str(liveEncoder,"parameterValue",encoderId);}
        var scenesReply=await Client.Call("GetSceneList");if(!Json.List(scenesReply["scenes"]).Any(x=>Json.Str(Json.Map(x),"sceneName")==Scene))await Client.Call("CreateScene",Json.Obj("sceneName",Scene));
        await Client.Call("SetCurrentProgramScene",Json.Obj("sceneName",Scene));
        await EnsureInput(Display,"monitor_capture",Json.Obj("method",2,"capture_cursor",true,"force_sdr",true));
        Monitors=await Choices(Display,"monitor_id");Monitors=Monitors.Where(x=>x.Value!="DUMMY").ToList();Microphones=AudioRouting.Microphones();
        if(Monitors.Count==0)throw new IOException("未检测到可录制的显示器");
        if(!Monitors.Any(x=>x.Value==Options.Monitor))Options.Monitor=Monitors[0].Value;
        if(!Microphones.Any(x=>x.Value==Options.Mic))Microphones.Add(new Choice("已选麦克风（暂不可用）",Options.Mic));
        if(!ReplayActive&&!RecordActive)await Configure();else await ConfigureAudio();
        Say("录制引擎已就绪；选择整屏捕获，切换应用不会切换录制源。");
    }
    void WriteProfile() {
        var screen=Screen.PrimaryScreen.Bounds;
        string path=Options.Folder.Replace('\\','/');
        string ini="[General]\nName=ScreenReplay\n\n[Output]\nMode=Simple\nFilenameFormatting=%CCYY-%MM-%DD_%hh-%mm-%ss\nOverwriteIfExists=false\n\n[SimpleOutput]\nFilePath="+path+"\nRecFormat2=fragmented_mp4\nRecQuality=Stream\nStreamEncoder=nvenc\nRecEncoder=nvenc\nStreamAudioEncoder=aac\nRecAudioEncoder=aac\nVBitrate="+Options.Bitrate+"\nABitrate=192\nUseAdvanced=false\nNVENCPreset2=p5\nRecTracks=1\nRecRB=true\nRecRBTime="+(Options.Minutes*60)+"\nRecRBSize=4096\nRecRBPrefix=Replay\n\n[Video]\nBaseCX="+screen.Width+"\nBaseCY="+screen.Height+"\nOutputCX="+screen.Width+"\nOutputCY="+screen.Height+"\nFPSType=0\nFPSCommon="+Options.Fps+"\nScaleType=bicubic\nColorFormat=NV12\nColorSpace=709\nColorRange=Partial\n\n[Audio]\nSampleRate=48000\nChannelSetup=Stereo\n\n[Hotkeys]\nOBSBasic.SaveReplayBuffer={\"bindings\":[]}\nReplayBuffer={\"ReplayBuffer.Save\":[]}\n";
        ini=ini.Replace("Mode=Simple","Mode=Advanced");
        ini+="\n[AdvOut]\nRecType=Standard\nEncoder=obs_nvenc_h264_tex\nAudioEncoder=ffmpeg_aac\nRecEncoder=obs_nvenc_h264_tex\nRecAudioEncoder=ffmpeg_aac\nRecFilePath="+path+"\nRecFormat2=fragmented_mp4\nRecTracks=1\nTrackIndex=1\nRecRescale=false\nRecRB=true\nRecRBTime="+(Options.Minutes*60)+"\nRecRBSize=4096\nTrack1Bitrate=192\nApplyServiceSettings=false\n";
        ini=ini.Replace("Encoder=obs_nvenc_h264_tex","Encoder="+encoderId);
        Write(Path.Combine(Config,"basic","profiles","ScreenReplay","basic.ini"),ini);
        WriteEncoderSettings();
    }
    void WriteEncoderSettings(){var encoder=EncodingProfile.Settings(encoderId,Options.Bitrate,Options.LowResource);foreach(string name in new[]{"recordEncoder.json","streamEncoder.json"})Write(Path.Combine(Config,"basic","profiles","ScreenReplay",name),Json.Encode(encoder));}
    async Task EnsureInput(string name,string kind,Dictionary<string,object> settings) {
        var inputs=await Client.Call("GetInputList");if(!Json.List(inputs["inputs"]).Any(x=>Json.Str(Json.Map(x),"inputName")==name))await Client.Call("CreateInput",Json.Obj("sceneName",Scene,"inputName",name,"inputKind",kind,"inputSettings",settings,"sceneItemEnabled",true));
        // The dedicated replay scene must capture the display even if an older session hid it.
        if(name==Display){var item=await Client.Call("GetSceneItemId",Json.Obj("sceneName",Scene,"sourceName",name));await Client.Call("SetSceneItemEnabled",Json.Obj("sceneName",Scene,"sceneItemId",(int)Json.Num(item,"sceneItemId"),"sceneItemEnabled",true));}
    }
    async Task<List<Choice>> Choices(string input,string property) {
        var r=await Client.Call("GetInputPropertiesListPropertyItems",Json.Obj("inputName",input,"propertyName",property));
        return Json.List(r["propertyItems"]).Select(Json.Map).Where(x=>Json.Bool(x,"itemEnabled")).Select(x=>new Choice(Json.Str(x,"itemName"),Json.Str(x,"itemValue"))).ToList();
    }
    public async Task Configure() {
        await RefreshStatus();if(ReplayActive||RecordActive)throw new InvalidOperationException("请先停止回放和持续录制，再修改录制设置。");
        if(encoderId!=DesiredEncoder){await Shutdown();encoderId=DesiredEncoder;await Initialize();return;}
        Options.Minutes=Math.Max(1,Math.Min(30,Options.Minutes));Options.Fps=Options.Fps==60?60:30;Options.Bitrate=Math.Max(4000,Math.Min(30000,Options.Bitrate));
        Directory.CreateDirectory(Options.Folder);
        var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Options.Folder)));if(drive.IsReady&&drive.AvailableFreeSpace<1024L*1024*1024)throw new IOException("保存位置剩余空间不足 1 GB，请更换目录。");
        await Client.Call("SetInputSettings",Json.Obj("inputName",Display,"inputSettings",Json.Obj("monitor_id",Options.Monitor,"method",2,"capture_cursor",true,"force_sdr",true),"overlay",true));
        await Task.Delay(600);
        var item=await Client.Call("GetSceneItemId",Json.Obj("sceneName",Scene,"sourceName",Display));int id=(int)Json.Num(item,"sceneItemId");
        var t=Json.Map((await Client.Call("GetSceneItemTransform",Json.Obj("sceneName",Scene,"sceneItemId",id)))["sceneItemTransform"]);
        int w=(int)Json.Num(t,"sourceWidth"),h=(int)Json.Num(t,"sourceHeight");
        // With the engine minimized and preview disabled, WGC creates its frame pool only when an output starts.
        // The monitor property supplies the physical dimensions before the first video frame arrives.
        if(w<2||h<2) {var choice=Monitors.FirstOrDefault(x=>x.Value==Options.Monitor);var match=Regex.Match(choice==null?"":choice.Name,@"(\d{3,5})\s*[x×]\s*(\d{3,5})");if(match.Success){w=int.Parse(match.Groups[1].Value);h=int.Parse(match.Groups[2].Value);}else{w=Screen.PrimaryScreen.Bounds.Width;h=Screen.PrimaryScreen.Bounds.Height;}}
        double ratio=Options.LowResource?Math.Min(1.0,Math.Min(1920.0/w,1080.0/h)):1.0;
        int ow=Math.Max(2,(int)(w*ratio)/2*2),oh=Math.Max(2,(int)(h*ratio)/2*2);
        await Client.Call("SetVideoSettings",Json.Obj("baseWidth",ow,"baseHeight",oh,"outputWidth",ow,"outputHeight",oh,"fpsNumerator",Options.Fps,"fpsDenominator",1));
        await Client.Call("SetSceneItemTransform",Json.Obj("sceneName",Scene,"sceneItemId",id,"sceneItemTransform",Json.Obj("positionX",0,"positionY",0,"scaleX",ow/(double)w,"scaleY",oh/(double)h,"rotation",0,"alignment",5,"boundsType","OBS_BOUNDS_NONE")));
        await ConfigureAudio();
        var parameters=new Dictionary<string,string>{{"RecRB","true"},{"RecRBTime",(Options.Minutes*60).ToString()},{"RecRBSize","4096"},{"FilePath",Options.Folder},{"VBitrate",Options.Bitrate.ToString()},{"RecFormat2","fragmented_mp4"},{"RecQuality","Stream"}};
        foreach(var p in parameters)await Client.Call("SetProfileParameter",Json.Obj("parameterCategory","SimpleOutput","parameterName",p.Key,"parameterValue",p.Value));
        var advanced=new Dictionary<string,string>{{"RecRB","true"},{"RecRBTime",(Options.Minutes*60).ToString()},{"RecRBSize","4096"},{"RecFilePath",Options.Folder},{"RecFormat2","fragmented_mp4"},{"Track1Bitrate","192"}};
        foreach(var p in advanced)await Client.Call("SetProfileParameter",Json.Obj("parameterCategory","AdvOut","parameterName",p.Key,"parameterValue",p.Value));
        WriteEncoderSettings();
        // The controller owns the global save shortcut so it can be changed without restarting capture.
        SaveSettings();Say("设置已应用：整屏输出 "+ow+"×"+oh+"，"+Options.Fps+" 帧，"+(Options.Bitrate/1000)+" Mbps；"+(Options.LowResource?"低占用编码；":"")+"电脑声音跟随当前播放设备，麦克风按所选输入录制。");
    }
    async Task ConfigureAudio(){audioConfigured=true;audioSignature=null;await RefreshAudioRouting();}
    async Task RefreshAudioRouting(){
        if(!audioConfigured)return;
        await audioLock.WaitAsync();
        try {
            var plan=AudioRouting.Plan(Options,Options.Desktop?AudioRouting.DefaultDevice(false):null,
                Options.Microphone&&Options.Mic=="default"?AudioRouting.DefaultDevice(true):null,
                AudioRouting.Microphones().Select(x=>x.Value));
            string signature=Json.Encode(plan);
            if(signature==audioSignature)return;
            await AudioRouting.Apply((kind,data)=>Client.Call(kind,data),plan);
            audioSignature=signature;
        }finally{audioLock.Release();}
    }
    public async Task<byte[]> CaptureSample() {
        var result=await Client.Call("GetSourceScreenshot",Json.Obj("sourceName",Display,"imageFormat","png","imageWidth",DesktopReference.Width,"imageHeight",DesktopReference.Height),4000);
        return DesktopReference.Decode(Json.Str(result,"imageData"));
    }
    public async Task RecoverCapture() {
        if(!DesktopReference.Bounds(Options.Monitor).HasValue)throw new IOException("所选显示器暂不可用，请连接后再恢复画面。");
        var current=await Client.Call("GetInputSettings",Json.Obj("inputName",Display));
        if(Json.Str(current,"inputKind")!="monitor_capture")throw new IOException("整屏画面不是显示器采集源，请检查 OBS 场景。");
        // OBS monitor_capture duplicator_capture_update sets reset_wgc even for unchanged settings.
        // Overlay only this source: keep scene item transforms, output encoders and audio intact.
        await Client.Call("SetInputSettings",Json.Obj("inputName",Display,"inputSettings",Json.Obj("monitor_id",Options.Monitor,"method",2),"overlay",true));
    }
    public async Task RefreshStatus() {var r=await Client.Call("GetReplayBufferStatus");ReplayActive=Json.Bool(r,"outputActive");var f=await Client.Call("GetRecordStatus");RecordActive=Json.Bool(f,"outputActive");await RefreshAudioRouting();}
    async Task StartOutput(string request){IOException failure;try{await Client.Call(request);return;}catch(IOException ex){failure=ex;}if(!Client.Connected||Options.Encoder!="auto"||encoderId=="obs_x264")throw failure;await RefreshStatus();if(ReplayActive||RecordActive)throw failure;Say("硬件编码启动失败，正在切换至 CPU 兼容编码…");await Shutdown();softwareFallback=true;encoderId=DesiredEncoder;await Initialize();await Client.Call(request);}
    public async Task StartReplay() {await RefreshStatus();if(ReplayActive)return;await StartOutput("StartReplayBuffer");for(int i=0;i<150;i++){await Task.Delay(100);var status=await Client.Call("GetReplayBufferStatus");if(Json.Bool(status,"outputActive")){ReplayStarted=DateTime.UtcNow;ReplayActive=true;Say("即时回放已启动（"+EncoderLabel+"）。");return;}}throw new TimeoutException("即时回放尚未完成启动，请检查录制引擎日志。");}
    public async Task StopReplay() {await Client.Call("StopReplayBuffer");for(int i=0;i<100;i++){await Task.Delay(100);var status=await Client.Call("GetReplayBufferStatus");if(!Json.Bool(status,"outputActive")){ReplayActive=false;Say("即时回放已停止，已保存的录像保持不变。");return;}}throw new TimeoutException("回放引擎尚未完成停止，请等待后重试。");}
    public async Task<string> SaveReplay() {
        await RefreshStatus();if(!ReplayActive)throw new InvalidOperationException("请先启动即时回放。");
        string previous="";try{previous=Json.Str(await Client.Call("GetLastReplayBufferReplay"),"savedReplayPath");}catch{}
        await Client.Call("SaveReplayBuffer");
        for(int i=0;i<240;i++){await Task.Delay(500);string p="";try{p=Json.Str(await Client.Call("GetLastReplayBufferReplay"),"savedReplayPath");}catch{} if(p!=""&&p!=previous&&File.Exists(p)){LastSaved=p;return p;}}
        throw new TimeoutException("保存回放仍未完成。请勿退出，检查磁盘空间与引擎日志。");
    }
    public async Task StopRecording() {
        // Shutdown must never toggle: OBS can complete a pending stop between status queries.
        var status=await Client.Call("GetRecordStatus");
        if(!Json.Bool(status,"outputActive")){RecordActive=false;return;}
        var result=await Client.Call("StopRecord",null,120000);
        for(int i=0;i<150;i++) {
            await Task.Delay(100);status=await Client.Call("GetRecordStatus");
            if(!Json.Bool(status,"outputActive")){RecordActive=false;LastSaved=Json.Str(result,"outputPath");Say("持续录像已保存："+LastSaved);return;}
        }
        throw new TimeoutException("持续录制尚未停止，请等待后重试。");
    }
    public async Task ToggleRecord() {await RefreshStatus();if(RecordActive)await StopRecording();else{await StartOutput("StartRecord");RecordActive=true;Say("持续录制已启动。");}}
    public async Task Shutdown() {if(!Client.Connected&&process!=null&&!process.HasExited)throw new IOException("OBS 仍在运行但未连接，请先重新连接，以便安全停止录制。");if(Client.Connected){await RefreshStatus();await StopRecording();if(ReplayActive)await StopReplay();}Client.Dispose();if(process!=null&&!process.HasExited){if(!Native.CloseOwnedWindows(process.Id))throw new IOException("无法定位本程序的 OBS 主窗口，请检查是否存在 OBS 崩溃提示。");for(int i=0;i<150&&!process.HasExited;i++)await Task.Delay(100);if(!process.HasExited)throw new IOException("OBS 未能正常退出，请检查其错误提示。录制已停止。");if(process.ExitCode!=0)Say("OBS 退出代码："+process.ExitCode);}}
    public void Dispose(){Client.Dispose();}
}
}
