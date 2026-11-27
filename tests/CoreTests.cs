using System;
using System.IO;
using System.IO.Compression;
using ScreenReplay;
class CoreTests {
    static int count;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    static int Main(){try{
        var settings=new Settings();Check(settings.Minutes==20&&settings.Bitrate==6000&&settings.Fps==30&&settings.LowResource,"portable defaults");
        Check(!settings.AutoStart&&!settings.AutoReplay,"no unsolicited startup or recording");
        Check(settings.Folder==""&&settings.Monitor==""&&settings.Encoder=="auto","no machine identifiers");
        Check(EncodingProfile.Select("auto",true)=="obs_nvenc_h264_tex","automatic NVIDIA selection");
        Check(EncodingProfile.Select("auto",false)=="obs_x264","other GPUs use software");
        Check(EncodingProfile.Select("software",true)=="obs_x264","explicit software override");
        var nv=EncodingProfile.Settings("obs_nvenc_h264_tex",6000,true);Check((string)nv["preset"]=="p1"&&(string)nv["multipass"]=="disabled"&&!(bool)nv["lookahead"],"low-resource NVENC profile");
        var cpu=EncodingProfile.Settings("obs_x264",6000,true);Check((string)cpu["preset"]=="ultrafast"&&(int)cpu["bitrate"]==6000,"CPU compatibility profile");
        SaveShortcut.Default.Validate();Check(SaveShortcut.Default.Key==121,"default F10 shortcut");
        bool rejected=false;try{new SaveShortcut(65,0).Validate();}catch(ArgumentException){rejected=true;}Check(rejected,"plain typing cannot become a hotkey");
        string temp=Path.Combine(Path.GetTempPath(),"ScreenReplayTests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try{
            string archive=Path.Combine(temp,"unsafe.zip");using(var zip=ZipFile.Open(archive,ZipArchiveMode.Create)){using(var writer=new StreamWriter(zip.CreateEntry("../escape.txt").Open()))writer.Write("test");}
            rejected=false;try{EngineRuntime.ExtractChecked(archive,Path.Combine(temp,"safe"));}catch(InvalidDataException){rejected=true;}Check(rejected&&!File.Exists(Path.Combine(temp,"escape.txt")),"zip traversal rejected");
            Check(!EngineRuntime.VerifyArchive(archive),"wrong download digest rejected");Check(!EngineRuntime.IsReady(temp),"partial runtime not accepted");
        }finally{Directory.Delete(temp,true);}
        Console.WriteLine(count+" checks passed");return 0;
    }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
