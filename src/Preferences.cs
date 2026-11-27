using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenReplay {
public struct SaveShortcut {
    public uint Key,Modifiers;
    public SaveShortcut(uint key,uint modifiers){Key=key;Modifiers=modifiers;}
    public static SaveShortcut Default {get{return new SaveShortcut((uint)Keys.F10,3);}}
    public void Validate() {
        bool function=Key>=(uint)Keys.F1&&Key<=(uint)Keys.F24;
        bool letter=Key>=(uint)Keys.A&&Key<=(uint)Keys.Z;
        bool number=Key>=(uint)Keys.D0&&Key<=(uint)Keys.D9;
        bool numpad=Key>=(uint)Keys.NumPad0&&Key<=(uint)Keys.NumPad9;
        if((Modifiers&~7u)!=0||(!function&&!letter&&!number&&!numpad))throw new ArgumentException("请使用 F1—F24、字母或数字，可搭配 Ctrl、Alt、Shift。");
        if(!function&&(Modifiers&3u)==0)throw new ArgumentException("字母或数字快捷键至少需要搭配 Ctrl 或 Alt，避免打字时误触。");
        if(Key==(uint)Keys.F9&&Modifiers==3)throw new ArgumentException("Ctrl+Alt+F9 已用于启动/停止回放，请选择其他组合。");
        if((Key==(uint)Keys.F4&&(Modifiers&1)!=0)||Key==(uint)Keys.F12)throw new ArgumentException("该按键为系统保留组合，请选择其他快捷键。");
    }
    public override string ToString(){var names=new List<string>();if((Modifiers&2)!=0)names.Add("Ctrl");if((Modifiers&1)!=0)names.Add("Alt");if((Modifiers&4)!=0)names.Add("Shift");string key=((Keys)Key).ToString();if(Key>=(uint)Keys.D0&&Key<=(uint)Keys.D9)key=((char)Key).ToString();names.Add(key);return string.Join(" + ",names);}
}
public sealed class SaveShortcutRegistration : IDisposable {
    readonly IntPtr window;
    int id=101;
    bool registered;
    public SaveShortcut Current {get;private set;}
    public bool IsRegistered {get{return registered;}}
    public SaveShortcutRegistration(IntPtr handle){window=handle;}
    public void Apply(SaveShortcut next) {
        next.Validate();
        if(registered&&next.Key==Current.Key&&next.Modifiers==Current.Modifiers)return;
        // Acquire the new binding first: a conflict must leave the previous shortcut working.
        int nextId=registered?(id==101?102:101):101;
        if(!Native.RegisterHotKey(window,nextId,next.Modifiers|0x4000,next.Key))throw new InvalidOperationException("快捷键 "+next+" 已被其他程序占用或被系统保留，请更换组合。原快捷键保持不变。");
        if(registered)Native.UnregisterHotKey(window,id);
        id=nextId;Current=next;registered=true;
    }
    public bool Matches(int messageId){return registered&&messageId==id;}
    public void Dispose(){if(registered){Native.UnregisterHotKey(window,id);registered=false;}}
}
public static class StartupRegistration {
    const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run",Name="ScreenReplayCommunity";
    public static string Command(string executable){return "\""+Path.GetFullPath(executable)+"\" --background";}
    public static bool IsEnabled(string executable){using(var key=Registry.CurrentUser.OpenSubKey(RunPath))return key!=null&&string.Equals(Convert.ToString(key.GetValue(Name)),Command(executable),StringComparison.OrdinalIgnoreCase);}
    public static void SetEnabled(string executable,bool enabled){using(var key=Registry.CurrentUser.CreateSubKey(RunPath)){if(enabled)key.SetValue(Name,Command(executable),RegistryValueKind.String);else if(string.Equals(Convert.ToString(key.GetValue(Name)),Command(executable),StringComparison.OrdinalIgnoreCase))key.DeleteValue(Name,false);}}
}
}
