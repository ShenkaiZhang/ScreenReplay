using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScreenReplay {
public static class Json {
    public static Dictionary<string,object> Obj(params object[] pairs) { var d=new Dictionary<string,object>(); for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1]; return d; }
    public static string Encode(object value) { return new JavaScriptSerializer { MaxJsonLength=16000000 }.Serialize(value); }
    public static Dictionary<string,object> Parse(string text) { return new JavaScriptSerializer { MaxJsonLength=16000000 }.Deserialize<Dictionary<string,object>>(text); }
    public static Dictionary<string,object> Map(object o) { return (Dictionary<string,object>)o; }
    public static object[] List(object o) { var a=o as object[]; if(a!=null)return a; var b=o as ArrayList; return b==null?new object[0]:b.ToArray(); }
    public static string Str(Dictionary<string,object>d,string k,string fallback="") { return d.ContainsKey(k)&&d[k]!=null?Convert.ToString(d[k]):fallback; }
    public static double Num(Dictionary<string,object>d,string k,double fallback=0) { return d.ContainsKey(k)&&d[k]!=null?Convert.ToDouble(d[k]):fallback; }
    public static bool Bool(Dictionary<string,object>d,string k) { return d.ContainsKey(k)&&Convert.ToBoolean(d[k]); }
}
public sealed class ObsClient : IDisposable {
    ClientWebSocket ws;
    CancellationTokenSource lifetime;
    readonly SemaphoreSlim sendLock=new SemaphoreSlim(1,1);
    readonly ConcurrentDictionary<string,TaskCompletionSource<Dictionary<string,object>>> pending=new ConcurrentDictionary<string,TaskCompletionSource<Dictionary<string,object>>>();
    public event Action<string,Dictionary<string,object>> Event;
    public event Action<string> Disconnected;
    bool metersEnabled=true;
    bool identified;
    public bool Connected { get { return identified&&ws!=null&&ws.State==WebSocketState.Open; } }
    static string Hash(string s) { using(var h=SHA256.Create())return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
    async Task<Dictionary<string,object>> Receive(ClientWebSocket socket,CancellationToken ct) {
        using(var ms=new MemoryStream()) {
            var b=new byte[16384]; WebSocketReceiveResult r;
            do { r=await socket.ReceiveAsync(new ArraySegment<byte>(b),ct); if(r.MessageType==WebSocketMessageType.Close)throw new IOException("录制引擎连接已关闭"); ms.Write(b,0,r.Count); if(ms.Length>16000000)throw new IOException("引擎响应过大"); } while(!r.EndOfMessage);
            return Json.Parse(Encoding.UTF8.GetString(ms.ToArray()));
        }
    }
    async Task Send(ClientWebSocket socket,object obj,CancellationToken ct) {
        await sendLock.WaitAsync(ct); try { var b=Encoding.UTF8.GetBytes(Json.Encode(obj)); await socket.SendAsync(new ArraySegment<byte>(b),WebSocketMessageType.Text,true,ct); } finally { sendLock.Release(); }
    }
    int Subscriptions {get{return 1|4|8|64|256|(metersEnabled?65536:0);}}
    public async Task SetMeters(bool enabled){metersEnabled=enabled;var socket=ws;var source=lifetime;if(Connected)await Send(socket,Json.Obj("op",3,"d",Json.Obj("eventSubscriptions",Subscriptions)),source.Token);}
    public async Task Connect(int port,string password) {
        DisposeSocket(); ws=new ClientWebSocket(); ws.Options.Proxy=null; lifetime=new CancellationTokenSource();
        var socket=ws;var source=lifetime;
        using(var timeout=new CancellationTokenSource(6000)) {
            await socket.ConnectAsync(new Uri("ws://127.0.0.1:"+port),timeout.Token);
            var hello=Json.Map((await Receive(socket,timeout.Token))["d"]);
            var identify=Json.Obj("rpcVersion",1,"eventSubscriptions",Subscriptions);
            if(hello.ContainsKey("authentication")) { var auth=Json.Map(hello["authentication"]); identify["authentication"]=Hash(Hash(password+Json.Str(auth,"salt"))+Json.Str(auth,"challenge")); }
            await Send(socket,Json.Obj("op",1,"d",identify),timeout.Token);
            if(Json.Num(await Receive(socket,timeout.Token),"op")!=2)throw new IOException("录制引擎身份验证失败");
        }
        identified=true;
        var ignored=ReceiveLoop(socket,source.Token);
        await SetMeters(metersEnabled);
    }
    async Task ReceiveLoop(ClientWebSocket socket,CancellationToken ct) {
        try {
            while(!ct.IsCancellationRequested) {
                var message=await Receive(socket,ct);if(ct.IsCancellationRequested||!object.ReferenceEquals(ws,socket))return;int op=(int)Json.Num(message,"op"); var d=Json.Map(message["d"]);
                if(op==7) { TaskCompletionSource<Dictionary<string,object>> t; if(pending.TryRemove(Json.Str(d,"requestId"),out t))t.TrySetResult(d); }
                else if(op==5) { var handler=Event; if(handler!=null)handler(Json.Str(d,"eventType"),d.ContainsKey("eventData")?Json.Map(d["eventData"]):Json.Obj()); }
            }
        } catch(Exception ex) { if(!ct.IsCancellationRequested&&object.ReferenceEquals(ws,socket)) {socket.Abort();foreach(var item in pending)item.Value.TrySetException(new IOException("引擎连接中断",ex)); var h=Disconnected;if(h!=null)h(ex.Message); } }
    }
    public async Task<Dictionary<string,object>> Call(string type,Dictionary<string,object> data=null,int timeoutMs=12000) {
        if(!Connected)throw new IOException("录制引擎未连接");
        string id=Guid.NewGuid().ToString("N"); var t=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously); pending[id]=t;
        try {
            using(var timeout=new CancellationTokenSource(timeoutMs)) {
                await Send(ws,Json.Obj("op",6,"d",Json.Obj("requestType",type,"requestId",id,"requestData",data??Json.Obj())),timeout.Token);
                if(await Task.WhenAny(t.Task,Task.Delay(timeoutMs))!=t.Task)throw new TimeoutException(type+" 等待超时");
                var reply=await t.Task; var status=Json.Map(reply["requestStatus"]);
                if(!Json.Bool(status,"result"))throw new IOException(type+": "+Json.Str(status,"comment")+" ("+Json.Num(status,"code")+")");
                return reply.ContainsKey("responseData")?Json.Map(reply["responseData"]):Json.Obj();
            }
        } finally { TaskCompletionSource<Dictionary<string,object>> old;pending.TryRemove(id,out old); }
    }
    void DisposeSocket() { identified=false;if(lifetime!=null)lifetime.Cancel();if(ws!=null)ws.Dispose();foreach(var item in pending)item.Value.TrySetException(new IOException("录制引擎连接已重置")); }
    public void Dispose() { DisposeSocket(); }
}
}
