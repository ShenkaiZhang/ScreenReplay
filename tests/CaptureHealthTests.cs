using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ScreenReplay;

class CaptureHealthTests {
    static int checks;
    static void Assert(bool value,string name){if(!value)throw new Exception("FAIL: "+name);checks++;Console.WriteLine("PASS: "+name);}
    static byte[] Frame(byte value){return Enumerable.Repeat(value,160*90*3).ToArray();}
    static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Passed "+checks+" checks");return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
    static async Task Run() {
        var a=Frame(40);var b=Frame(200);var detector=new FreezeDetector();bool froze=false;
        // A constant color-space discrepancy between GDI and OBS must not be called a freeze.
        for(int t=0;t<86400;t+=10)froze|=detector.Observe(a,b,t);
        Assert(!froze,"24 hours of static desktop, including cross-path color differences");
        detector.Reset();froze=false;
        for(int t=0;t<600;t+=10){var cursor=Frame(40);for(int i=0;i<36;i++)cursor[(t*17+i)%cursor.Length]=220;froze|=detector.Observe(cursor,a,t);}
        Assert(!froze,"cursor and tiny clock-like changes are ignored");
        detector.Reset();froze=false;
        for(int t=0;t<600;t+=10){var f=t%20==0?a:b;froze|=detector.Observe(f,f,t);}
        Assert(!froze,"normally changing desktop and OBS frames");
        detector.Reset();Assert(!detector.Observe(a,a,0),"initial baseline");
        Assert(!detector.Observe(a,b,10)&&!detector.Observe(a,b,20),"no early alarm");
        Assert(detector.Observe(a,b,30),"frozen source after one desktop transition, then static");
        Assert(!detector.Observe(b,b,40),"source catches up");
        detector.Reset();detector.Observe(a,a,0);detector.Observe(a,b,10);
        Assert(!detector.Observe(a,b,100),"sampling gap rebaselines after suspend");
        detector.Observe(null,null,110);
        Assert(!detector.Observe(a,b,120),"unavailable desktop does not count as freeze");

        int recoveries=0;double now=0;byte[] source=a;var logs=new List<string>();
        var health=new CaptureHealth(()=>Task.FromResult(source),()=>now==0?a:b,()=>{recoveries++;source=b;return Task.FromResult(0);},logs.Add);
        for(now=0;now<=60;now+=10)await health.Check(now);
        Assert(recoveries==1,"real health scheduler recovers persistent frozen samples once");
        Assert(logs.Any(x=>x.StartsWith("画面恢复已验证")),"success requires a fresh matching frame");

        recoveries=0;logs.Clear();source=a;
        health=new CaptureHealth(()=>Task.FromResult(a),()=>now==0?a:b,()=>{recoveries++;return Task.FromResult(0);},logs.Add);
        for(now=0;now<=300;now+=10)await health.Check(now);
        Assert(recoveries==3,"failed recovery is retried with cooldown and capped at three");
        Assert(!logs.Any(x=>x.StartsWith("画面恢复已验证"))&&logs.Any(x=>x.Contains("限流")),"failed recovery is never reported as success");

        recoveries=0;logs.Clear();
        health=new CaptureHealth(()=>Task.FromResult(a),()=>now==0?a:b,()=>{recoveries++;throw new Exception("injected rebuild failure");},logs.Add);
        for(now=0;now<=300;now+=10)await health.Check(now);
        Assert(recoveries==3,"rebuild exceptions retain evidence and respect retry limits");

        recoveries=0;logs.Clear();
        health=new CaptureHealth(()=>{throw new Exception("injected screenshot error");},()=>a,()=>{recoveries++;return Task.FromResult(0);},logs.Add);
        for(now=0;now<=300;now+=10)await health.Check(now);
        Assert(recoveries==0&&logs.Count<=6,"screenshot failures do not restart capture or flood logs");

        var pending=new TaskCompletionSource<byte[]>();int requests=0;
        health=new CaptureHealth(()=>{requests++;return pending.Task;},()=>a,()=>{recoveries++;return Task.FromResult(0);},logs.Add);
        var check=health.Check(0);await health.Check(10);health.Reset();pending.SetResult(a);await check;
        Assert(requests==1&&recoveries==0,"no overlapping sampling; reset invalidates in-flight sample");
    }
}
