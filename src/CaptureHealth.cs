using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenReplay {
// Compare changes within each capture path, not hashes alone: a still desktop is healthy.
public sealed class FreezeDetector {
    byte[] sourceAnchor,desktopAnchor;
    double since,last;
    int evidence;
    public void Reset(){sourceAnchor=null;desktopAnchor=null;evidence=0;}
    public static double Difference(byte[] a,byte[] b) {
        if(a==null||b==null||a.Length!=b.Length||a.Length==0)return 1;
        int changed=0;
        for(int i=0;i<a.Length;i+=3)
            if(Math.Max(Math.Abs(a[i]-b[i]),Math.Max(Math.Abs(a[i+1]-b[i+1]),Math.Abs(a[i+2]-b[i+2])))>=24)changed++;
        return changed/(a.Length/3.0);
    }
    public bool Observe(byte[] source,byte[] desktop,double now) {
        if(source==null||desktop==null||source.Length!=desktop.Length||source.Length==0||source.Length%3!=0){Reset();return false;}
        if(sourceAnchor==null||now-last>30||now<last||Difference(source,sourceAnchor)>=.01) {
            sourceAnchor=(byte[])source.Clone();desktopAnchor=(byte[])desktop.Clone();since=now;evidence=0;
        }
        last=now;
        // The cross-path check also vetoes a source that caught up between the two samples.
        bool mismatch=Difference(desktop,desktopAnchor)>=.02&&Difference(source,desktop)>=.10;
        evidence=mismatch?evidence+1:0;
        return evidence>=3&&now-since>=30;
    }
}

public sealed class CaptureHealth {
    readonly FreezeDetector detector=new FreezeDetector();
    readonly Func<Task<byte[]>> source;
    readonly Func<byte[]> desktop;
    readonly Func<Task> recover;
    readonly Action<string> log;
    readonly Queue<double> attempts=new Queue<double>();
    double nextSample,nextRecovery,nextError;
    bool running,limitReported;
    int generation;
    byte[] pendingFrame;
    public CaptureHealth(Func<Task<byte[]>> source,Func<byte[]> desktop,Func<Task> recover,Action<string> log) {
        this.source=source;this.desktop=desktop;this.recover=recover;this.log=log;
    }
    public void Reset(){generation++;detector.Reset();pendingFrame=null;}
    public async Task Check(double now) {
        if(running||now<nextSample)return;
        running=true;nextSample=now+10;int epoch=generation;bool rebuilding=false;
        try {
            var reference=desktop();
            if(reference==null){Reset();return;}
            var frame=await source();
            if(epoch!=generation)return;
            // Recheck desktop availability after the asynchronous OBS request (lock/sleep race).
            var after=desktop();
            if(after==null){Reset();return;}
            if(pendingFrame!=null&&FreezeDetector.Difference(frame,pendingFrame)>=.01&&FreezeDetector.Difference(frame,after)<.10) {
                pendingFrame=null;log("画面恢复已验证：录制画面重新跟随桌面变化。");
            }
            if(!detector.Observe(frame,reference,now)||now<nextRecovery)return;
            while(attempts.Count>0&&now-attempts.Peek()>=600)attempts.Dequeue();
            if(attempts.Count>=3){if(!limitReported){log("画面自动恢复已限流：10 分钟内已尝试 3 次，请使用“恢复画面 / 连接 OBS”检查。");limitReported=true;}return;}
            attempts.Enqueue(now);nextRecovery=now+60;limitReported=false;pendingFrame=frame;
            log("检测到桌面已变化，但录制画面持续冻结，正在重建屏幕采集。");
            rebuilding=true;
            await recover();
            // Keep the pre-freeze reference until the source really changes, so an unsuccessful
            // rebuild can be retried even when the desktop becomes still after the first change.
            log("屏幕采集已重建，等待画面更新验证；回放缓存和音频继续运行。");
        } catch(Exception ex) {
            if(!rebuilding)detector.Reset();
            if(now>=nextError){nextError=now+60;log("画面健康检查暂不可用："+ex.Message);}
        } finally {running=false;}
    }
}

// Low-resolution independent GDI reference; no full-size desktop bitmap and no disk screenshots.
public sealed class DesktopReference : IDisposable {
    public const int Width=160,Height=90;
    readonly IntPtr window,powerNotification;
    bool displayOn=true,locked;
    double settleUntil;
    static readonly Guid DisplayState=new Guid("6fe69556-704a-47a0-8f24-c28d936fda47");
    public static double Now {get{return Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;}}
    public DesktopReference(IntPtr window) {
        this.window=window;var setting=DisplayState;
        powerNotification=RegisterPowerSettingNotification(window,ref setting,0);
        WTSRegisterSessionNotification(window,0);
    }
    public bool Message(int message,IntPtr w,IntPtr l) {
        bool changed=false;
        if(message==0x7e)changed=true; // WM_DISPLAYCHANGE
        if(message==0x2b1){if(w.ToInt32()==7){locked=true;changed=true;}if(w.ToInt32()==8){locked=false;changed=true;}}
        if(message==0x218) {
            int kind=w.ToInt32();
            if(kind==4){locked=true;changed=true;}
            if(kind==7||kind==18){locked=false;changed=true;}
            if(kind==0x8013&&l!=IntPtr.Zero&&(Guid)Marshal.PtrToStructure(l,typeof(Guid))==DisplayState&&Marshal.ReadInt32(l,16)==4) {
                displayOn=Marshal.ReadInt32(l,20)!=0;changed=true;
            }
        }
        if(changed)settleUntil=Now+15;
        return changed;
    }
    public static Rectangle? Bounds(string monitorId) {
        if(string.IsNullOrEmpty(monitorId))return null;
        foreach(var screen in Screen.AllScreens) {
            var d=new DisplayDevice();d.cb=Marshal.SizeOf(d);
            if(EnumDisplayDevices(screen.DeviceName,0,ref d,1)&&string.Equals(d.DeviceID,monitorId,StringComparison.OrdinalIgnoreCase))return screen.Bounds;
        }
        return null; // Never guess a different monitor as the reference.
    }
    public byte[] Capture(string monitorId) {
        if(locked||!displayOn||Now<settleUntil||!InteractiveDesktop())return null;
        var area=Bounds(monitorId);if(!area.HasValue||area.Value.Width<2||area.Value.Height<2)return null;
        using(var bmp=new Bitmap(Width,Height,PixelFormat.Format24bppRgb)) {
            IntPtr screen=GetDC(IntPtr.Zero);if(screen==IntPtr.Zero)return null;
            try {using(var g=Graphics.FromImage(bmp)) {
                IntPtr dc=g.GetHdc();
                try {SetStretchBltMode(dc,4);var r=area.Value;if(!StretchBlt(dc,0,0,Width,Height,screen,r.X,r.Y,r.Width,r.Height,0x00CC0020))return null;}
                finally {g.ReleaseHdc(dc);}
            }}finally{ReleaseDC(IntPtr.Zero,screen);}
            var bytes=Pixels(bmp);
            // An all-black reference is inconclusive (display off, secure/protected content).
            int max=0;foreach(byte b in bytes)max=Math.Max(max,b);return max<8?null:bytes;
        }
    }
    static bool InteractiveDesktop() {
        IntPtr desktop=OpenInputDesktop(0,false,1);if(desktop==IntPtr.Zero)return false;
        try {var name=new StringBuilder(256);int needed;return GetUserObjectInformation(desktop,2,name,name.Capacity*2,out needed)&&name.ToString()=="Default";}
        finally{CloseDesktop(desktop);}
    }
    public static byte[] Decode(string dataUri) {
        int comma=dataUri.IndexOf(',');if(comma<0)throw new IOException("OBS 返回的画面格式无效。");
        using(var stream=new MemoryStream(Convert.FromBase64String(dataUri.Substring(comma+1))))
        using(var image=Image.FromStream(stream))
        using(var bmp=new Bitmap(Width,Height,PixelFormat.Format24bppRgb)) {
            using(var g=Graphics.FromImage(bmp))g.DrawImage(image,0,0,Width,Height);
            return Pixels(bmp);
        }
    }
    static byte[] Pixels(Bitmap bmp) {
        var data=bmp.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.ReadOnly,PixelFormat.Format24bppRgb);
        try{var bytes=new byte[Width*Height*3];for(int y=0;y<Height;y++)Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),bytes,y*Width*3,Width*3);return bytes;}
        finally{bmp.UnlockBits(data);}
    }
    public void Dispose(){if(powerNotification!=IntPtr.Zero)UnregisterPowerSettingNotification(powerNotification);WTSUnRegisterSessionNotification(window);}
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]struct DisplayDevice {
        public int cb;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)]public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string DeviceString;
        public int StateFlags;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string DeviceKey;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool EnumDisplayDevices(string device,uint number,ref DisplayDevice display,uint flags);
    [DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")]static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")]static extern bool StretchBlt(IntPtr target,int x,int y,int w,int h,IntPtr source,int sx,int sy,int sw,int sh,uint operation);
    [DllImport("user32.dll")]static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder info,int length,out int needed);
    [DllImport("user32.dll")]static extern IntPtr RegisterPowerSettingNotification(IntPtr recipient,ref Guid setting,uint flags);
    [DllImport("user32.dll")]static extern bool UnregisterPowerSettingNotification(IntPtr handle);
    [DllImport("wtsapi32.dll")]static extern bool WTSRegisterSessionNotification(IntPtr window,int flags);
    [DllImport("wtsapi32.dll")]static extern bool WTSUnRegisterSessionNotification(IntPtr window);
}
}
