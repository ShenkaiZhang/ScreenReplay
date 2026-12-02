using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenReplay {
public static class Native {
    [DllImport("user32.dll")]public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]public static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")]public static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumProc callback,IntPtr arg);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
    delegate bool EnumProc(IntPtr window,IntPtr arg);
    public static bool CloseOwnedWindows(int pid){bool sent=false;EnumWindows((w,a)=>{uint p;GetWindowThreadProcessId(w,out p);if(p!=pid||GetWindow(w,4)!=IntPtr.Zero)return true;var title=new StringBuilder(1024);GetWindowText(w,title,title.Capacity);string text=title.ToString();if(text.StartsWith("OBS ",StringComparison.Ordinal)&&text.Contains("ScreenReplay")){sent=PostMessage(w,0x10,IntPtr.Zero,IntPtr.Zero);return false;}return true;},IntPtr.Zero);return sent;}
}
public class LevelMeter : Control {
    double level;
    public double Level {set{level=Math.Max(0,Math.Min(1,value));Invalidate();}}
    public LevelMeter(){DoubleBuffered=true;Height=9;}
    protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(Color.FromArgb(220,229,233));using(var b=new SolidBrush(level>.92?Color.FromArgb(197,75,69):Color.FromArgb(30,128,142)))e.Graphics.FillRectangle(b,0,0,(int)(Width*Math.Pow(level,.4)),Height);}
}
public class MainForm : Form {
    readonly CaptureEngine engine;
    readonly CaptureHealth health;
    readonly DesktopReference desktopReference;
    readonly bool selfTest,background;
    readonly SaveShortcutRegistration saveHotkey;
    readonly TextBox shortcutBox=new TextBox();
    readonly CheckBox autoStart=new CheckBox(),autoReplay=new CheckBox();
    readonly Button preferences=new Button();
    Label shortcutHint;
    SaveShortcut pendingShortcut;
    bool initializing;
    string hotkeyWarning="";
    readonly Label state=new Label(),buffer=new Label(),details=new Label(),notice=new Label(),saved=new Label();
    readonly Button replay=new Button(),save=new Button(),record=new Button(),apply=new Button(),reconnect=new Button();
    readonly ComboBox monitor=new ComboBox(),mic=new ComboBox(),fps=new ComboBox(),quality=new ComboBox(),encoder=new ComboBox();
    readonly NumericUpDown minutes=new NumericUpDown();
    readonly CheckBox desktopOn=new CheckBox(),micOn=new CheckBox(),lowResource=new CheckBox();
    readonly TextBox folder=new TextBox();
    readonly LevelMeter desktopMeter=new LevelMeter(),micMeter=new LevelMeter();
    readonly TrackBar desktopVolume=new TrackBar(),micVolume=new TrackBar();
    readonly NotifyIcon tray=new NotifyIcon();
    readonly Timer clock=new Timer();
    bool busy,ready,quitting,polling,disconnected;
    bool resumeAfterReconnect;
    double desktopPeak,micPeak;
    int ticks;
    DateTime lastMeterPaint;
    public MainForm(string root,bool test=false,bool startHidden=false,string dataDirectory=null) {
        selfTest=test;background=startHidden;engine=new CaptureEngine(root,dataDirectory??(test?Path.Combine(root,"test-data"):null));
        Text="屏幕回放";Font=new Font("Microsoft YaHei UI",10);BackColor=Color.FromArgb(243,247,249);ForeColor=Color.FromArgb(30,51,66);StartPosition=FormStartPosition.CenterScreen;ClientSize=new Size(920,790);MinimumSize=new Size(860,780);AutoScaleMode=AutoScaleMode.Dpi;
        if(File.Exists(Path.Combine(root,"app.ico")))Icon=new Icon(Path.Combine(root,"app.ico"));
        Build();
        engine.Notice+=s=>UI(()=>{notice.Text=s;if(s.StartsWith("画面自动恢复已限流"))tray.ShowBalloonTip(8000,"录制画面需要检查",s,ToolTipIcon.Warning);if(s.StartsWith("回放已保存")){saved.Text=s;tray.ShowBalloonTip(2500,"回放已保存",Path.GetFileName(engine.LastSaved),ToolTipIcon.Info);}});
        engine.Client.Disconnected+=s=>UI(()=>MarkDisconnected());
        engine.Client.Event+=OnEngineEvent;
        tray.Icon=Icon;tray.Text="屏幕回放 · 未启动回放";tray.Visible=true;tray.DoubleClick+=(s,e)=>Restore();
        var menu=new ContextMenuStrip();menu.Items.Add("显示控制面板",null,(s,e)=>Restore());menu.Items.Add("保存最近一段",null,async(s,e)=>await Run(()=>Save()));menu.Items.Add("打开录像目录",null,(s,e)=>OpenFolder());menu.Items.Add(new ToolStripSeparator());menu.Items.Add("退出",null,async(s,e)=>await Quit());tray.ContextMenuStrip=menu;
        menu.Items.Insert(2,new ToolStripMenuItem("恢复画面 / 连接 OBS",null,async(s,e)=>await Run(()=>ReconnectEngine())));
        FormClosing+=(s,e)=>{if(e.CloseReason==CloseReason.WindowsShutDown){quitting=true;clock.Stop();tray.Visible=false;engine.Dispose();return;}if(!quitting){e.Cancel=true;Hide();tray.ShowBalloonTip(2000,"已收起到托盘","录制状态保持不变。右键托盘图标可退出。",ToolTipIcon.Info);}};
        Shown+=(s,e)=>BeginInitialize();
        clock.Interval=1000;clock.Tick+=async(s,e)=>await Tick();clock.Start();
        VisibleChanged+=async(s,e)=>{try{await engine.Client.SetMeters(Visible);}catch{if(!quitting)MarkDisconnected();}};
        saveHotkey=new SaveShortcutRegistration(Handle);
        desktopReference=new DesktopReference(Handle);
        health=new CaptureHealth(()=>engine.CaptureSample(),()=>desktopReference.Capture(engine.Options.Monitor),()=>engine.RecoverCapture(),engine.Say);
        pendingShortcut=new SaveShortcut(engine.Options.SaveKey,engine.Options.SaveModifiers);
        try{saveHotkey.Apply(pendingShortcut);}catch(Exception ex){hotkeyWarning=ex.Message;engine.Say(hotkeyWarning);}
        LoadPreferences();
        FormClosed+=(s,e)=>{desktopReference.Dispose();saveHotkey.Dispose();Native.UnregisterHotKey(Handle,100);};
        if(!Native.RegisterHotKey(Handle,100,0x4000|2|1,(uint)Keys.F9))notice.Text="Ctrl+Alt+F9 被其他程序占用，可使用界面按钮启动/停止回放。";
    }
    public async void BeginInitialize() {
        if(initializing)return;initializing=true;
        await Run(async()=>{
            await engine.Client.SetMeters(Visible);
            Exception last=null;
            for(int attempt=0;attempt<(background?6:1);attempt++) {
                try{await engine.Initialize();last=null;break;}catch(Exception ex){last=ex;}
                if(background&&attempt<5){engine.Say("登录后录制设备尚未就绪，10 秒后重试："+last.Message);await Task.Delay(10000);}
            }
            if(last!=null)throw last;
            LoadChoices();disconnected=false;ready=true;state.Text="准备就绪";notice.Text="点击“启动即时回放”后开始缓存；保存按钮会保留最近一段。";
            if(engine.ReplayActive){engine.ReplayStarted=DateTime.MinValue;notice.Text="已连接现有回放，缓存继续保留。";}
            else if(engine.Options.AutoReplay&&!selfTest){await engine.StartReplay();notice.Text="已自动启动即时回放；保存快捷键："+pendingShortcut;}
            engine.Say("画面健康监测已启用：每 10 秒对照桌面检查，正常静止画面不会触发恢复。");
            if(hotkeyWarning!=""){notice.Text=hotkeyWarning;tray.ShowBalloonTip(7000,"保存快捷键未启用",hotkeyWarning,ToolTipIcon.Warning);}
            else if(background&&engine.ReplayActive)tray.ShowBalloonTip(3000,"后台回放已启动","保存最近一段："+pendingShortcut,ToolTipIcon.Info);
        });
        if(selfTest){if(ready)await SelfTest();else{try{await engine.Shutdown();}catch{}quitting=true;tray.Visible=false;Close();}}
    }
    void MarkDisconnected(){if(quitting||IsDisposed)return;resumeAfterReconnect|=engine.ReplayActive;disconnected=true;ready=false;engine.ReplayActive=false;engine.RecordActive=false;state.Text="OBS 未连接";buffer.Text="--:-- / "+TimeSpan.FromMinutes(engine.Options.Minutes).ToString(@"mm\:ss");notice.Text="点击“恢复画面 / 连接 OBS”恢复；若 OBS 已退出，未保存的缓存无法恢复。";tray.Text="屏幕回放 · OBS 未连接";desktopMeter.Level=0;micMeter.Level=0;UpdateButtons();}
    async Task ReconnectEngine(){if(ready&&!disconnected&&engine.Client.Connected){health.Reset();await engine.RecoverCapture();engine.Say("屏幕采集已重建；回放缓存和声音继续运行，请查看后续保存画面。");return;}health.Reset();await engine.Client.SetMeters(Visible);await engine.Initialize();LoadChoices();disconnected=false;ready=true;if(engine.ReplayActive){engine.ReplayStarted=DateTime.MinValue;notice.Text="已重新连接原有 OBS，回放缓存继续保留。";}else if(resumeAfterReconnect||engine.Options.AutoReplay){await engine.StartReplay();notice.Text="OBS 已连接，即时回放已重新开始缓存。";}else notice.Text="OBS 已连接，可点击启动即时回放。";resumeAfterReconnect=false;UpdateButtons();}
    void LoadPreferences(){pendingShortcut=new SaveShortcut(engine.Options.SaveKey,engine.Options.SaveModifiers);shortcutBox.Text=pendingShortcut.ToString();shortcutHint.Text=saveHotkey.IsRegistered?saveHotkey.Current.ToString():"快捷键未启用";autoStart.Checked=StartupRegistration.IsEnabled(Application.ExecutablePath);autoReplay.Checked=engine.Options.AutoReplay;}
    void ApplyPreferences() {
        pendingShortcut.Validate();
        string executable=Application.ExecutablePath;
        bool oldStartup=StartupRegistration.IsEnabled(executable),oldAutoStart=engine.Options.AutoStart,oldAutoReplay=engine.Options.AutoReplay,oldRegistered=saveHotkey.IsRegistered;
        var oldShortcut=new SaveShortcut(engine.Options.SaveKey,engine.Options.SaveModifiers);
        // Acquire first, before mutating the startup entry or persisted preferences.
        saveHotkey.Apply(pendingShortcut);
        try {
            StartupRegistration.SetEnabled(executable,autoStart.Checked);
            engine.Options.SaveKey=pendingShortcut.Key;engine.Options.SaveModifiers=pendingShortcut.Modifiers;engine.Options.AutoStart=autoStart.Checked;engine.Options.AutoReplay=autoReplay.Checked;engine.SaveSettings();
        } catch {
            engine.Options.SaveKey=oldShortcut.Key;engine.Options.SaveModifiers=oldShortcut.Modifiers;engine.Options.AutoStart=oldAutoStart;engine.Options.AutoReplay=oldAutoReplay;
            if(oldRegistered)saveHotkey.Apply(oldShortcut);else saveHotkey.Dispose();
            StartupRegistration.SetEnabled(executable,oldStartup);throw;
        }
        hotkeyWarning="";LoadPreferences();engine.Say("偏好已保存；快捷键立即生效，启动选项下次启动生效。");
    }
    Label LabelAt(string text,int x,int y,int w,int h=28,float size=10,bool bold=false){var l=new Label{Text=text,Location=new Point(x,y),Size=new Size(w,h),Font=new Font(Font.FontFamily,size,bold?FontStyle.Bold:FontStyle.Regular)};Controls.Add(l);return l;}
    void StyleButton(Button b,string text,int x,int y,int w,bool primary=false){b.Text=text;b.SetBounds(x,y,w,42);b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=primary?0:1;b.FlatAppearance.BorderColor=Color.FromArgb(180,200,210);b.BackColor=primary?Color.FromArgb(33,94,132):Color.White;b.ForeColor=primary?Color.White:ForeColor;b.Cursor=Cursors.Hand;Controls.Add(b);}
    void Combo(ComboBox c,int x,int y,int w){c.DropDownStyle=ComboBoxStyle.DropDownList;c.SetBounds(x,y,w,32);Controls.Add(c);}
    void Build(){
        LabelAt("屏幕回放",30,24,330,43,24,true);LabelAt("把刚刚发生的事留下来",33,72,430,26,10);
        state.SetBounds(615,34,270,34);state.Text="正在准备录制引擎…";state.TextAlign=ContentAlignment.MiddleRight;state.Font=new Font(Font.FontFamily,13,FontStyle.Bold);Controls.Add(state);
        var line=new Panel{BackColor=Color.FromArgb(202,216,224),Location=new Point(32,111),Size=new Size(854,1)};Controls.Add(line);
        buffer.SetBounds(30,133,380,56);buffer.Text="00:00 / 20:00";buffer.Font=new Font("Segoe UI",30,FontStyle.Regular);Controls.Add(buffer);
        details.SetBounds(34,194,820,42);details.Text="循环保留最近 20 分钟 · 尚未开始缓存";Controls.Add(details);
        StyleButton(replay,"启动即时回放",32,250,215,true);StyleButton(save,"保存最近一段",260,250,215);StyleButton(record,"开始持续录制",488,250,190);
        StyleButton(reconnect,"恢复画面 / 连接 OBS",691,250,194);reconnect.Font=new Font(Font.FontFamily,9);reconnect.Click+=async(s,e)=>await Run(()=>ReconnectEngine());
        LabelAt("Ctrl + Alt + F9",35,300,215,22,9);shortcutHint=LabelAt("Ctrl + Alt + F10",263,300,220,22,9);LabelAt("直接录制，手动结束",490,300,230,22,9);
        LabelAt("录制范围",32,350,100);Combo(monitor,145,346,380);LabelAt("回放时长",557,350,95);minutes.Minimum=1;minutes.Maximum=30;minutes.SetBounds(662,346,85,32);Controls.Add(minutes);LabelAt("分钟",756,350,60);
        LabelAt("画面",32,396,100);Combo(fps,145,391,130);fps.Items.AddRange(new object[]{"30 帧 / 秒","60 帧 / 秒"});Combo(quality,287,391,238);quality.Items.AddRange(new object[]{"省内存 · 6 Mbps","标准 · 8 Mbps","清晰 · 12 Mbps","高画质 · 20 Mbps"});
        lowResource.Text="低占用 1080p";lowResource.SetBounds(557,390,150,32);Controls.Add(lowResource);Combo(encoder,710,391,175);encoder.Items.AddRange(new object[]{"自动选择编码","NVIDIA NVENC","CPU 兼容编码"});
        LabelAt("保存位置",32,441,100);folder.SetBounds(145,437,620,30);Controls.Add(folder);var browse=new Button();StyleButton(browse,"选择…",780,434,105);browse.Height=34;browse.Click+=(s,e)=>{using(var dialog=new FolderBrowserDialog{SelectedPath=folder.Text,Description="选择录像保存文件夹"})if(dialog.ShowDialog()==DialogResult.OK)folder.Text=dialog.SelectedPath;};
        desktopOn.Text="电脑声音（当前播放设备）";desktopOn.SetBounds(32,488,280,28);Controls.Add(desktopOn);desktopMeter.SetBounds(36,526,245,9);Controls.Add(desktopMeter);desktopVolume.Minimum=0;desktopVolume.Maximum=150;desktopVolume.TickFrequency=25;desktopVolume.SetBounds(290,489,150,48);Controls.Add(desktopVolume);
        micOn.Text="麦克风";micOn.SetBounds(475,488,120,28);Controls.Add(micOn);Combo(mic,592,483,292);micMeter.SetBounds(478,526,245,9);Controls.Add(micMeter);micVolume.Minimum=0;micVolume.Maximum=150;micVolume.TickFrequency=25;micVolume.SetBounds(734,516,150,42);Controls.Add(micVolume);
        LabelAt("保存快捷键",32,568,110);shortcutBox.ReadOnly=true;shortcutBox.SetBounds(145,562,285,32);Controls.Add(shortcutBox);
        shortcutBox.KeyDown+=(s,e)=>{e.SuppressKeyPress=true;e.Handled=true;if(e.KeyCode==Keys.ControlKey||e.KeyCode==Keys.Menu||e.KeyCode==Keys.ShiftKey)return;var candidate=new SaveShortcut((uint)e.KeyCode,(uint)((e.Alt?1:0)|(e.Control?2:0)|(e.Shift?4:0)));try{candidate.Validate();pendingShortcut=candidate;shortcutBox.Text=candidate.ToString();notice.Text="点击“保存偏好”后生效。";}catch(Exception ex){notice.Text=ex.Message;}};
        var resetShortcut=new Button();StyleButton(resetShortcut,"恢复默认",445,560,110);resetShortcut.Height=34;resetShortcut.Click+=(s,e)=>{pendingShortcut=SaveShortcut.Default;shortcutBox.Text=pendingShortcut.ToString();};
        LabelAt("点击输入框，按下想用的组合键",574,568,310,25,9);
        autoStart.Text="开机自启动（登录后在托盘运行）";autoStart.SetBounds(32,610,360,30);Controls.Add(autoStart);
        autoReplay.Text="启动后自动开启即时回放";autoReplay.SetBounds(402,610,300,30);Controls.Add(autoReplay);
        StyleButton(preferences,"保存偏好",755,607,130);preferences.Height=35;preferences.Click+=async(s,e)=>await Run(()=>{ApplyPreferences();return Task.FromResult(0);});
        StyleButton(apply,"应用设置",32,660,125);apply.Height=35;var open=new Button();StyleButton(open,"打开录像目录",172,660,170);open.Height=35;open.Click+=(s,e)=>OpenFolder();var exit=new Button();StyleButton(exit,"退出",780,660,105);exit.Height=35;exit.Click+=async(s,e)=>await Quit();
        notice.SetBounds(34,710,850,34);notice.Font=new Font(Font.FontFamily,9);Controls.Add(notice);saved.SetBounds(34,748,850,26);saved.Font=new Font(Font.FontFamily,8);saved.ForeColor=Color.FromArgb(74,99,113);saved.AutoEllipsis=true;Controls.Add(saved);
        replay.Click+=async(s,e)=>await Run(()=>ToggleReplay());
        save.Click+=async(s,e)=>await Run(()=>Save());record.Click+=async(s,e)=>await Run(async()=>{if(!engine.RecordActive&&!engine.ReplayActive){ReadChoices();await engine.Configure();}await engine.ToggleRecord();});apply.Click+=async(s,e)=>await Run(async()=>{ReadChoices();await engine.Configure();});
        UpdateButtons();
    }
    void LoadChoices(){monitor.Items.Clear();monitor.Items.AddRange(engine.Monitors.ToArray());mic.Items.Clear();mic.Items.AddRange(engine.Microphones.ToArray());monitor.SelectedItem=engine.Monitors.FirstOrDefault(x=>x.Value==engine.Options.Monitor);mic.SelectedItem=engine.Microphones.FirstOrDefault(x=>x.Value==engine.Options.Mic);minutes.Value=Math.Max(1,Math.Min(30,engine.Options.Minutes));fps.SelectedIndex=engine.Options.Fps==60?1:0;quality.SelectedIndex=engine.Options.Bitrate>=20000?3:engine.Options.Bitrate>=12000?2:engine.Options.Bitrate>=8000?1:0;lowResource.Checked=engine.Options.LowResource;encoder.SelectedIndex=engine.Options.Encoder=="software"?2:engine.Options.Encoder=="nvenc"?1:0;desktopOn.Checked=engine.Options.Desktop;micOn.Checked=engine.Options.Microphone;folder.Text=engine.Options.Folder;desktopVolume.Value=(int)(engine.Options.DesktopVolume*100);micVolume.Value=(int)(engine.Options.MicVolume*100);}
    void ReadChoices(){health.Reset();if(monitor.SelectedItem!=null)engine.Options.Monitor=((Choice)monitor.SelectedItem).Value;if(mic.SelectedItem!=null)engine.Options.Mic=((Choice)mic.SelectedItem).Value;engine.Options.Minutes=(int)minutes.Value;engine.Options.Fps=fps.SelectedIndex==1?60:30;engine.Options.Bitrate=quality.SelectedIndex==3?20000:quality.SelectedIndex==2?12000:quality.SelectedIndex==1?8000:6000;engine.Options.LowResource=lowResource.Checked;engine.Options.Encoder=encoder.SelectedIndex==2?"software":encoder.SelectedIndex==1?"nvenc":"auto";engine.Options.Folder=Path.GetFullPath(folder.Text.Trim());engine.Options.Desktop=desktopOn.Checked;engine.Options.Microphone=micOn.Checked;engine.Options.DesktopVolume=desktopVolume.Value/100.0;engine.Options.MicVolume=micVolume.Value/100.0;}
    async Task ToggleReplay(){if(engine.ReplayActive){var answer=MessageBox.Show(this,"停止后，尚未保存的缓存会释放。是否先保存？","停止即时回放",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(answer==DialogResult.Cancel)return;if(answer==DialogResult.Yes)await Save();await engine.StopReplay();}else{ReadChoices();if(!engine.RecordActive)await engine.Configure();await engine.StartReplay();}}
    async Task Save(){notice.Text="正在保存回放，后台缓存继续运行…";string p=await engine.SaveReplay();saved.Text="最近保存："+p;notice.Text="保存完成。即时回放仍在继续。";}
    async Task Run(Func<Task> work){if(busy)return;busy=true;UpdateButtons();try{while(polling)await Task.Delay(50);await work();}catch(Exception ex){engine.Say("操作失败："+ex.Message);if(!selfTest){if(background&&!Visible)tray.ShowBalloonTip(7000,"屏幕回放需要处理",ex.Message,ToolTipIcon.Warning);else MessageBox.Show(this,ex.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}else File.WriteAllText(Path.Combine(engine.Data,"selftest-error.txt"),ex.ToString());}finally{busy=false;UpdateButtons();}}
    void UpdateButtons(){bool ok=ready&&!busy&&!disconnected;preferences.Enabled=!busy;reconnect.Enabled=!busy;replay.Enabled=ok;save.Enabled=ok&&engine.ReplayActive;record.Enabled=ok;apply.Enabled=ok&&!engine.ReplayActive&&!engine.RecordActive;replay.Text=engine.ReplayActive?"停止即时回放":"启动即时回放";record.Text=engine.RecordActive?"结束持续录制":"开始持续录制";foreach(Control c in new Control[]{monitor,mic,minutes,fps,quality,lowResource,encoder,folder,desktopOn,micOn,desktopVolume,micVolume})c.Enabled=ok&&!engine.ReplayActive&&!engine.RecordActive;}
    async Task Tick(){if(!ready||disconnected)return;int seconds=engine.ReplayActive?(engine.ReplayStarted==DateTime.MinValue?engine.Options.Minutes*60:(int)(DateTime.UtcNow-engine.ReplayStarted).TotalSeconds):0;seconds=Math.Max(0,Math.Min(engine.Options.Minutes*60,seconds));buffer.Text=TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss")+" / "+TimeSpan.FromMinutes(engine.Options.Minutes).ToString(@"mm\:ss");double memory=(engine.Options.Bitrate+192)*engine.Options.Minutes*60.0/8/1000/1000;details.Text=(engine.Options.LowResource?"整屏 / 最高1080p · ":"整屏 / 原始分辨率 · ")+engine.Options.Fps+" 帧 / 秒 · "+(engine.Options.Bitrate/1000)+" Mbps · 满额回放约 "+memory.ToString("0.0")+" GB（另有 OBS 开销） · "+engine.EncoderLabel;if(engine.ReplayStarted==DateTime.MinValue&&engine.ReplayActive)details.Text+="（重连后时长为上限估计）";
        state.Text=engine.ReplayActive?(engine.RecordActive?"回放与持续录制中":"即时回放中"):(engine.RecordActive?"持续录制中":"准备就绪");tray.Text="屏幕回放 · "+state.Text;
        if(++ticks%5==0&&!polling&&!busy){polling=true;try{await engine.RefreshStatus();UpdateButtons();}catch{MarkDisconnected();}try{if(!disconnected&&(engine.ReplayActive||engine.RecordActive))await health.Check(DesktopReference.Now);else health.Reset();}finally{polling=false;}}
    }
    void OnEngineEvent(string name,Dictionary<string,object>d){if(name!="InputVolumeMeters"||!d.ContainsKey("inputs"))return;double desktop=0,microphone=0;foreach(var input in Json.List(d["inputs"])){var a=Json.Map(input);string n=Json.Str(a,"inputName");if(!a.ContainsKey("inputLevelsMul"))continue;double peak=0;foreach(var channel in Json.List(a["inputLevelsMul"])){var values=Json.List(channel);if(values.Length>1)peak=Math.Max(peak,Convert.ToDouble(values[1]));}if(n=="麦克风")microphone=Math.Max(microphone,peak);else if(n.StartsWith("电脑声音 "))desktop=Math.Max(desktop,peak);}desktopPeak=Math.Max(desktopPeak,desktop);micPeak=Math.Max(micPeak,microphone);if((DateTime.UtcNow-lastMeterPaint).TotalMilliseconds<100)return;lastMeterPaint=DateTime.UtcNow;UI(()=>{desktopMeter.Level=desktop;micMeter.Level=microphone;});}
    void UI(Action action){if(IsDisposed)return;try{if(InvokeRequired)BeginInvoke(action);else action();}catch(InvalidOperationException){}}
    void Restore(){Show();WindowState=FormWindowState.Normal;Activate();}
    void OpenFolder(){Directory.CreateDirectory(engine.Options.Folder);Process.Start(new ProcessStartInfo(engine.Options.Folder){UseShellExecute=true});}
    async Task Quit(){if(busy)return;if(engine.ReplayActive){var answer=MessageBox.Show(this,"是否保存最近一段回放后退出？\n选择“否”会放弃尚未保存的缓存；已保存文件不会删除。","退出屏幕回放",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);if(answer==DialogResult.Cancel)return;if(answer==DialogResult.Yes){bool saveSucceeded=false;await Run(async()=>{await Save();saveSucceeded=true;});if(!saveSucceeded)return;}}
        await Run(async()=>{await engine.Shutdown();quitting=true;clock.Stop();tray.Visible=false;tray.Dispose();Native.UnregisterHotKey(Handle,100);engine.Dispose();Close();});}
    protected override void WndProc(ref Message m){if(desktopReference!=null&&desktopReference.Message(m.Msg,m.WParam,m.LParam)&&health!=null)health.Reset();if(m.Msg==0x312&&ready&&!busy){int id=m.WParam.ToInt32();if(id==100)BeginInvoke(new Action(async()=>await Run(()=>ToggleReplay())));else if(saveHotkey!=null&&saveHotkey.Matches(id)&&!shortcutBox.Focused&&engine.ReplayActive)BeginInvoke(new Action(async()=>await Run(()=>Save())));}base.WndProc(ref m);}
    async Task SelfTest(){
        try {
            File.WriteAllText(Path.Combine(engine.Data,"selftest-error.txt"),"");
            engine.Options.Minutes=1;engine.Options.Folder=Path.Combine(engine.Data,"test-recordings");await engine.Configure();LoadChoices();await engine.StartReplay();
            var windows=new List<Form>();
            for(int i=0;i<3;i++){var f=new Form{Text="ScreenReplay 连续捕获验证 "+i,BackColor=new[]{Color.RoyalBlue,Color.OrangeRed,Color.MediumSeaGreen}[i],StartPosition=FormStartPosition.Manual,Location=new Point(120,120),Size=new Size(700,450)};var l=new Label{Text="切换窗口验证 "+(i+1),ForeColor=Color.White,Font=new Font(Font.FontFamily,30,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter};f.Controls.Add(l);windows.Add(f);}
            for(int i=0;i<3;i++){windows[i].Show();windows[i].Activate();if(i>0)windows[i-1].Hide();System.Media.SystemSounds.Asterisk.Play();await Task.Delay(4500);}
            foreach(var w in windows)w.Close();Restore();await Task.Delay(1500);string first=await engine.SaveReplay();
            await engine.ToggleRecord();await Task.Delay(6000);await engine.ToggleRecord();string continuous=engine.LastSaved;
            // Run past the one-minute retention limit to test rolling eviction, not just a short recording.
            await Task.Delay(46000);string second=await engine.SaveReplay();await engine.RefreshStatus();
            var stats=await engine.Client.Call("GetStats");
            var hotkeys=await engine.Client.Call("GetHotkeyList");
            var result=Json.Obj("firstReplay",first,"secondReplay",second,"continuousRecording",continuous,"replayContinuedAfterSave",engine.ReplayActive,"desktopPeak",desktopPeak,"microphonePeak",micPeak,"stats",stats,"registeredHotkeys",hotkeys);
            File.WriteAllText(Path.Combine(engine.Data,"selftest-result.json"),Json.Encode(result));
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(Path.Combine(engine.Data,"interface.png"));}
            await engine.StopReplay();engine.Options.Minutes=20;engine.Options.Folder=Path.Combine(engine.Root,"录像");await engine.Configure();LoadChoices();
            using(var bmp=new Bitmap(Width,Height)){DrawToBitmap(bmp,new Rectangle(0,0,Width,Height));bmp.Save(Path.Combine(engine.Data,"interface-ready.png"));}
            await engine.Shutdown();
        } catch(Exception ex){File.WriteAllText(Path.Combine(engine.Data,"selftest-error.txt"),ex.ToString());}
        try{await engine.Shutdown();}catch{}
        quitting=true;tray.Visible=false;engine.Dispose();Close();
    }
}
}
