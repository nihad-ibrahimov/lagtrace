using LagTrace;
using Forms=System.Windows.Forms;
if(args is ["--box-host",var tokenId,var phase]){BlackBoxChecks.Host(Guid.ParseExact(tokenId,"N"),phase);return;}
if(args is ["--box-child",var boxRoot]){await BlackBoxChecks.Child(boxRoot);return;}
if(args is ["--box-exit"]){Console.ReadLine();Environment.Exit(unchecked((int)0xC0000005));return;}
if(args is ["--black-box"]){await BlackBoxChecks.Run();return;}
if(args is ["--cpu-temperatures",var cpuPipe,var cpuOwner]){await CpuReader.Serve(cpuPipe,cpuOwner);return;}
if(args is ["--cpu-live"] or ["--cpu-standard"]) {
    using var reader=await CpuReader.Start(default,args[0]=="--cpu-live");
    for(int i=0;i<3;i++){
        var heat=await reader.Read(default);
        Console.WriteLine(heat);
        if(args[0]=="--cpu-live"&&!heat.Any)Environment.ExitCode=1;
        if(i<2)await Task.Delay(2000);
    }
    return;
}
if(args is ["--driver-scan",var channel,var owner]){await DriverScan.Serve(channel,owner);return;}
if(args is ["--driver-live"]) {
    var report=await DriverScan.Start(default,()=>Console.WriteLine("15 second trace connected"));
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report));
    if(report.Hits.Length==0)Environment.ExitCode=1;
    return;
}
if(args is ["--driver-probe"]){Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(await DriverScan.Start(default,()=>Console.WriteLine("Trace connected"),false)));return;}
if(args is ["--profile-worker"]){ProfileWorker.Serve();return;}
if(args is ["--game-fps",var name,var parent]){await GameFrames.Serve(name,parent);return;}
if(args is ["--profile-parent",var targetPath]){await ProfileChecks.Parent(targetPath);return;}
if(args is ["--profile-sleeper"]){await Task.Delay(90000);return;}
if(args.FirstOrDefault()=="--profiles"){await ProfileChecks.Run(args.ElementAtOrDefault(1));return;}
if(args.Contains("--test-game-window")){GameDetectionChecks.TestWindow();return;}
if(args.Contains("--game-auto")){await GameAutoChecks.Run();return;}
if(args.Contains("--footprint")){Footprint.Run(args.Contains("--software"));return;}
if(args.Contains("--bench")){MonitorBench.Run();return;}
if(args.Contains("--integration")){StallIntegration.Run();return;}
if(args.Contains("--direct-device")||args.Contains("--thermal-device")){using var sensor=new ThermalSensors();for(int i=0;i<3;i++){await Task.Delay(1100);Console.WriteLine(sensor.Read(i,!args.Contains("--direct-device")));}return;}
if(args is ["--package-update",var oldExe,var newExe]){await ReviewChecks.Portable(oldExe,newExe);return;}
if(args.Contains("--release-feed")) {
    using var http=new System.Net.Http.HttpClient();
    http.DefaultRequestHeaders.UserAgent.ParseAdd("LagTrace/"+Release.Current);
    var json=await http.GetStringAsync("https://api.github.com/repos/nihad-ibrahimov/lagtrace/releases/latest");
    var live=Release.Parse(json,new Version(0,8,0))??throw new InvalidOperationException("Missing asset");
    var folder=Directory.CreateTempSubdirectory("LagTraceFeed");
    try {
        var path=Path.Combine(folder.FullName,"LagTrace.exe.download");
        await live.DownloadTo(path,default);
        Console.WriteLine($"Verified published asset {live.Version} · {live.Bytes} bytes · SHA-256, EXE metadata and redirect passed. Not executed.");
    } finally {folder.Delete(true);}
    return;
}
if(args.Contains("--ssd")){foreach(var disk in await DiskReading.Scan(CancellationToken.None))Console.WriteLine(disk.Caption);return;}
if(args is ["--direct-bench"]){await DirectChecks.Bench();return;}
if(args is ["--service-live"]){await ServiceChecks.Live();return;}
if(args is ["--cpu-ui"] or ["--radeon-ui"] or ["--radeon-sim"]){GameAutoChecks.ThermalUi(args[0]);return;}
await ServiceChecks.Run();
DirectChecks.Run();
DriverChecks.Run();
await ReviewChecks.Run();
ThermalChecks.Run();
AutopsyChecks.Run();
InternetChecks.Run();
if(args.Contains("--internet-device")){await InternetChecks.Device();return;}
GameActivityChecks.Run();
GameChecks.Run();
if(args.Contains("--activity-device")){await GameChecks.ActivityDevice();return;}
if(args.Contains("--game-device")){await GameChecks.Device();return;}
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
        precise.MissEnded+=(t,_)=>{if(tracking.EndStall(t))recovered=t;};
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
var stall=engine.Data.Events.Single();
var autopsy=FreezeAutopsy.Desktop(stall,Explanation.For(stall));
if(autopsy is not {Before:>0,During:>=2,After:>0})throw new Exception("Real freeze phases missing");
Console.WriteLine($"Real window: stall and recovery passed. Freeze Autopsy checks: {autopsy.Before} before, {autopsy.During} during, {autopsy.After} after.");
