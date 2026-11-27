using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ScreenReplay {
static class Program {
    [STAThread]static void Main(string[] args) {
        try{Run(args);}catch(Exception ex){MessageBox.Show(ex.Message,"屏幕回放启动失败",MessageBoxButtons.OK,MessageBoxIcon.Error);Environment.ExitCode=1;}
    }
    static void Run(string[] args) {
        if(!Environment.Is64BitOperatingSystem)throw new PlatformNotSupportedException("需要 Windows 10/11 64 位系统。");
        if(Environment.OSVersion.Version.Major<10||Environment.OSVersion.Version.Build<19045)throw new PlatformNotSupportedException("需要 Windows 10 22H2 或更新的 Windows 11 系统。");
        bool background=Array.IndexOf(args,"--background")>=0;
        bool created;using(var mutex=new Mutex(true,"Local\\ScreenReplayCommunity_Control",out created)) {
            if(!created){if(!background)MessageBox.Show("屏幕回放已在运行，请从系统托盘打开。","屏幕回放");return;}
            Native.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException+=(s,e)=>{MessageBox.Show(e.Exception.Message,"屏幕回放");};
            var form=new MainForm(AppDomain.CurrentDomain.BaseDirectory,Array.IndexOf(args,"--self-test")>=0,background);
            if(background){var context=new ApplicationContext();form.FormClosed+=(s,e)=>context.ExitThread();form.BeginInvoke(new Action(form.BeginInitialize));Application.Run(context);}
            else Application.Run(form);
        }
    }
}
}
