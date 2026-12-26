using LagTrace;
using Forms=System.Windows.Forms;
if(args.Contains("--footprint")){Footprint.Run(args.Contains("--software"));return;}
if(args.Contains("--bench")){MonitorBench.Run();return;}
if(args.Contains("--integration")){StallIntegration.Run();return;}
ToolChecks.Run();
if(args.Contains("--tools")){ToolChecks.Real();return;}
InsightChecks.Run();
if(args.Contains("--insights")){InsightChecks.Device();return;}
FeatureChecks.Run();
if(args.Contains("--features"))return;
Checks.Run();
var got=new TaskCompletionSource<Forms.Form>();
var thread=new Thread(()=>{
    using var f=new Forms.Form{ShowInTaskbar=false};
    f.CreateControl();
    _=f.Handle;
    got.SetResult(f);
    Forms.Application.Run();
}){IsBackground=true};
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
var target=await got.Task;
var hwnd=target.Handle;
using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(19))) {
    foreach(int pause in new[]{710,2730,3680}) {
        using var precise=new Sampler();
        var tracking=new Engine(new());
        double? recovered=null;
        precise.MissEnded+=t=>{if(tracking.EndStall(t))recovered=t;};
        tracking.Add(await precise.NextAsync(deadline.Token,hwnd));
        var actual=new Stopwatch();
        target.BeginInvoke(()=>{actual.Start();Thread.Sleep(pause);actual.Stop();});
        int total=pause/1000+2;
        for(int i=0;i<total;i++) {
            var frame=await precise.NextAsync(deadline.Token,hwnd);
            tracking.Add(frame,precise.MissSeconds);
        }
        if(actual.IsRunning||actual.ElapsedMilliseconds<pause-20)throw new Exception("Test window did not recover");
        if(pause<1000) {
            if(tracking.Data.Events.Count>0)throw new Exception("Short pause counted");
            Console.WriteLine("Short pause ignored.");
        } else {
            var error=Math.Abs(tracking.Data.Events.Single().Seconds-actual.Elapsed.TotalSeconds);
            Console.WriteLine($"Hidden window: actual {actual.Elapsed.TotalSeconds:F3} s, measured {recovered:F3} s, error {error:F3} s");
            if(recovered==null||error>.25||tracking.Stalled)throw new Exception("Precision regression");
        }
    }
}
using var sampler=new Sampler();
var frames=new List<LagTrace.Frame>();
using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
for(int i=0;i<8;i++) {
    await timer.WaitForNextTickAsync();
    if(i==2) target.BeginInvoke(()=>Thread.Sleep(3350));
    var sw=Stopwatch.StartNew();
    var f=sampler.Sample(hwnd);frames.Add(f);
    Console.WriteLine($"{i} CPU {f.Cpu}, RAM {f.Memory}, Disk {f.Disk}, {f.Top.Length} processes, {f.State}, {sw.ElapsedMilliseconds} ms");
}
target.BeginInvoke(()=>Forms.Application.ExitThread());
thread.Join(1500);
if(frames.Count(x=>x.State==Response.Timeout)<2 || frames[^1].State!=Response.Ready || frames[^1].Top.Length==0) throw new Exception("Real probe failed");
var engine=new Engine(new());
foreach(var f in frames)engine.Add(f);
if(engine.Data.Events.Count!=1||engine.Stalled||engine.Data.Events[0].Seconds<2)throw new Exception("Stall detection failed");
Console.WriteLine("Real window: stall and recovery passed.");
