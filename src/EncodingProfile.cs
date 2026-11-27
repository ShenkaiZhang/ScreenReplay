using System;
using System.Collections.Generic;
using System.Management;

namespace ScreenReplay {
public static class EncodingProfile {
    public static string Select(string mode,bool hasNvidia){
        if(mode=="software")return "obs_x264";
        if(mode=="nvenc")return "obs_nvenc_h264_tex";
        if(mode!="auto")throw new ArgumentException("不支持的编码模式："+mode);
        return hasNvidia?"obs_nvenc_h264_tex":"obs_x264";
    }
    public static bool HasNvidia(){try{using(var search=new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))using(var results=search.Get())foreach(ManagementObject item in results){using(item)if(Convert.ToString(item["Name"]).IndexOf("NVIDIA",StringComparison.OrdinalIgnoreCase)>=0)return true;}}catch{}return false;}
    public static Dictionary<string,object> Settings(string encoder,int bitrate,bool lowResource){
        if(encoder=="obs_x264")return Json.Obj("rate_control","CBR","bitrate",bitrate,"keyint_sec",2,"preset",lowResource?"ultrafast":"veryfast","profile","high");
        return Json.Obj("rate_control","CBR","bitrate",bitrate,"keyint_sec",2,"preset",lowResource?"p1":"p5","multipass",lowResource?"disabled":"qres","tune","hq","profile","high","lookahead",false,"adaptive_quantization",!lowResource,"bf",2,"opts",lowResource?"enableLookahead=0 enableAQ=0 enableTemporalAQ=0":"enableLookahead=0");
    }
}
}
