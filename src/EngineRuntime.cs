using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace ScreenReplay {
// Owns only its private portable runtime; never changes a user's installed OBS.
public static class EngineRuntime {
    public const string Version="33.0.3";
    public const string ArchiveName="OBS-Studio-33.0.3-Windows-x64.zip";
    public const string DownloadUrl="https://github.com/obsproject/obs-studio/releases/download/33.0.3/"+ArchiveName;
    public const string ArchiveSha256="18a68c325adbda6f6082d5281021a8d1e35a6432842800618e8690b71925c107";
    public static string DefaultData {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ScreenReplayCommunity");}}
    public static string RuntimeDirectory(string data){return Path.Combine(data,"engine",Version);}
    public static string Executable(string data){return Path.Combine(RuntimeDirectory(data),"bin","64bit","obs64.exe");}
    public static bool IsReady(string data){string runtime=RuntimeDirectory(data);return File.Exists(Executable(data))&&File.Exists(Path.Combine(runtime,"bin","64bit","obs.dll"))&&Directory.Exists(Path.Combine(runtime,"data"))&&Directory.Exists(Path.Combine(runtime,"core"))&&File.Exists(Path.Combine(runtime,"screenreplay-verified.txt"))&&File.ReadAllText(Path.Combine(runtime,"screenreplay-verified.txt")).Trim()==ArchiveSha256;}
    public static bool VerifyArchive(string file){using(var sha=SHA256.Create())using(var stream=File.OpenRead(file))return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant()==ArchiveSha256;}
    public static void ExtractChecked(string archive,string destination){
        string prefix=Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        Directory.CreateDirectory(prefix);
        using(var zip=ZipFile.OpenRead(archive))foreach(var entry in zip.Entries){
            string name=entry.FullName.Replace('/',Path.DirectorySeparatorChar);
            if(name.IndexOf(':')>=0||Path.IsPathRooted(name))throw new InvalidDataException("压缩包包含无效路径。");
            string path=Path.GetFullPath(Path.Combine(prefix,name));
            if(!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("压缩包包含越界路径。");
            if(string.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(path);continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var input=entry.Open())using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
        }
    }
    public static async Task<string> EnsureAsync(string data,Action<string> progress){
        if(IsReady(data))return Executable(data);
        Directory.CreateDirectory(data);
        string archive=Path.Combine(data,ArchiveName);
        if(File.Exists(archive)&&!await Task.Run(()=>VerifyArchive(archive)))throw new InvalidDataException("本地 OBS 压缩包校验失败。请移走该文件后重试："+archive);
        if(!File.Exists(archive)){
            string partial=archive+".download";
            progress("首次准备：从 OBS 官方下载约 236 MB，完成后可离线使用…");
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            using(var client=new WebClient()){
                client.Headers[HttpRequestHeader.UserAgent]="ScreenReplay/1.1.3";
                int last=-1;client.DownloadProgressChanged+=(s,e)=>{if(e.ProgressPercentage!=last){last=e.ProgressPercentage;progress("正在下载官方 OBS："+last+"%（首次准备）");}};
                await client.DownloadFileTaskAsync(new Uri(DownloadUrl),partial);
            }
            progress("正在校验官方 OBS 文件…");
            if(!await Task.Run(()=>VerifyArchive(partial)))throw new InvalidDataException("OBS 下载校验失败，请点击重新连接重试。");
            File.Move(partial,archive);
        }
        string runtime=RuntimeDirectory(data);
        if(Directory.Exists(runtime))throw new IOException("OBS 目录不完整。请先关闭本程序，再将该目录改名后重试："+runtime);
        string staging=runtime+".preparing-"+Guid.NewGuid().ToString("N");
        progress("正在解压录制引擎…");
        await Task.Run(()=>ExtractChecked(archive,staging));
        if(!File.Exists(Path.Combine(staging,"bin","64bit","obs64.exe")))throw new InvalidDataException("OBS 压缩包结构不正确。");
        File.WriteAllText(Path.Combine(staging,"screenreplay-verified.txt"),ArchiveSha256);
        Directory.Move(staging,runtime);
        // Only this verified download is removed; user recordings are never pruned.
        File.Delete(archive);
        return Executable(data);
    }
}
}
