using LagTrace;
using Frame=LagTrace.Frame;

internal static class BlackBoxChecks {
    static void Check(bool ok,string message){if(!ok)throw new Exception("Black Box: "+message);}
    static Frame Sample(DateTimeOffset at)=>new(at,19,55,6,"HiddenApp",123,Response.Ready,[new("HiddenTop",2,0)]){Delays=new(5,null,null,null,null)};
    public static async Task Child(string root) {
        var recorder=new BlackBoxRecorder(new(root,Hardware.Boot));
        var now=DateTimeOffset.Now;
        for(int i=-205;i<=0;i++) {
            recorder.Capture(Sample(now.AddSeconds(i)),false,false);
            await recorder.Store.Pending;
        }
        Console.WriteLine("READY");
        await Task.Delay(30000);
    }
    static Process Start(params string[] args) {
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardInput=true,CreateNoWindow=true};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        return Process.Start(info)!;
    }
    static string TestRoot(Guid id)=>Path.Combine(Path.GetTempPath(),"LagTraceHost-"+id.ToString("N"));
    public static void Host(Guid id,string phase) {
        var thread=new Thread(()=>{
            var root=TestRoot(id);
            var app=new Application();
            var w=new MainWindow(Path.Combine(root,"history.json")){
                SimulateLimitedAccess=true,ShowActivated=false,Opacity=0,HiddenTestPopup=true,ShowInTaskbar=false
            };
            app.Startup+=async (_,_)=>{
                w.Show();w.SetupGames(true);
                if(phase=="record") {
                    w.Tray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!w.IsVisible,"host in tray");
                    var rolling=Path.Combine(root,"black-box","rolling.json");
                    for(int i=0;i<100&&!File.Exists(rolling+".bak");i++)await Task.Delay(150);
                    Check(File.Exists(rolling+".bak"),"second real checkpoint");
                    Console.WriteLine("RECORDED");
                    await Task.Delay(20000);
                } else {
                    await w.recorder!.Store.Pending;
                    await w.Dispatcher.InvokeAsync(()=>w.UpdateLayout(),DispatcherPriority.Background);
                    Check(w.BoxNotice.IsVisible,"visible recovery notice");
                    w.BoxNotice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();
                    var restored=w.recorder.Store.Restored!;
                    Check(w.TitleText.Text=="Black Box"&&restored.Kind==BoxKind.Interrupted&&restored.Samples.Length>=5,"restored actual measurements");
                    Check(restored.Export().Count()==restored.Samples.Length+1,"restored CSV rows");
                    Console.WriteLine("RECOVERED");
                }
                w.Close();
            };
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    }
    static async Task RestartDashboard() {
        var id=Guid.NewGuid();string root=TestRoot(id);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root,"game-mode.txt"),"off");
        File.WriteAllText(Path.Combine(root,"mute-profile-tips"),"1");
        foreach(string phase in new[]{"record","recover"}) {
            using var app=Start("--box-host",id.ToString("N"),phase);
            try {
                var message=await app.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
                Check(message==(phase=="record"?"RECORDED":"RECOVERED"),"dashboard "+phase);
                if(phase=="record")app.Kill();
                await app.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                if(phase=="recover")Check(app.ExitCode==0,"dashboard clean exit");
            } finally {if(!app.HasExited){app.Kill();await app.WaitForExitAsync();}}
        }
        var store=new BlackBoxStore(root,Hardware.Boot);await store.Pending;
        Check(store.Reports.Count(t=>t.Kind==BoxKind.Interrupted)==1,"clean close does not produce another report");
        store.Clear();
        foreach(var file in new[]{"game-mode.txt","mute-profile-tips","history.json","history.json.tmp"})File.Delete(Path.Combine(root,file));
        Directory.Delete(root);
        Console.WriteLine("Tray WPF host killed after two checkpoints. Relaunch, recovery banner, CSV, clean exit and duplicate check passed.");
    }
    public static async Task Run() {
        string root=Directory.CreateTempSubdirectory("LagTraceBox-").FullName;
        string live=Path.Combine(root,"black-box","rolling.json");
        using(var p=Start("--box-child",root)) {
            Check(await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15))=="READY","child readiness");
            p.Kill();await p.WaitForExitAsync();
        }
        var raw=File.ReadAllText(live);
        Check(!raw.Contains("Hidden")&&!raw.Contains("Pid")&&!raw.Contains("Window"),"no process inventory in checkpoints");
        var store=new BlackBoxStore(root,Hardware.Boot);
        await store.Pending;
        var report=store.Reports.Single();
        Check(report.Kind==BoxKind.Interrupted&&report.Samples.Length==181&&!File.Exists(live),"recover 3 min after process kill");
        Check(!File.Exists(live+".bak"),"old backup consumed");
        store=new(root,Hardware.Boot);await store.Pending;
        Check(store.Reports.Single().Id==report.Id,"no duplicate");
        Console.WriteLine("Forced stop of isolated writer recovered 181 samples, idempotent reopen passed.");
        var box=new BlackBoxRecorder(store);
        var now=DateTimeOffset.Now.AddSeconds(-45);
        box.Capture(Sample(now),false,false);await store.Pending;
        box.Capture(Sample(now.AddSeconds(5)),false,false);await store.Pending;
        File.WriteAllText(live,"{truncated");
        var reboot=now.AddSeconds(20);
        store=new(root,reboot,()=>[new(reboot,41,"Kernel power")]);await store.Pending;
        Check(store.Incomplete&&store.Reports.Any(t=>t.Kind==BoxKind.UnexpectedRestart&&t.EventCode==41&&t.At==now),"damaged checkpoint fallback + restart evidence");
        store.Clear();box=new(store);
        box.Capture(Sample(now),false,false);await store.Pending;
        store=new(root,reboot,()=>[]);await store.Pending;
        Check(store.Reports.Single().Kind==BoxKind.Restart,"boot time alone never implies crash");
        store.Clear();box=new(store);
        box.Capture(Sample(now),false,false);box.Stop();await store.Pending;
        Check(!Directory.Exists(Path.GetDirectoryName(live)),"clean stop removes checkpoint");
        store.SetEnabled(false);box.Capture(Sample(now),false,false);
        Check(!new BlackBoxStore(root,Hardware.Boot).Enabled&&!File.Exists(live),"persistent opt out");
        store.SetEnabled(true);
        box.Capture(Sample(now),false,false,awakeTicks:0);
        box.Capture(Sample(now.AddSeconds(10)),false,false,awakeTicks:10_000_000);
        await store.Pending;
        Check(store.Reports.Length==0,"sleep excluded");
        box.Capture(Sample(now.AddSeconds(20)),false,false,awakeTicks:110_000_000);
        await store.Pending;Check(store.Reports.Single().Kind==BoxKind.Gap,"awake gap");
        box.Stop();store.Clear();
        Console.WriteLine("Boot evidence, corrupt checkpoint fallback, clean shutdown, opt-out and sleep tests passed.");
        var a=Sample(now) with {State=Response.Timeout,Memory=94,Delays=new(60,null,null,null,null)};
        box.Capture(a,false,false);
        box.Capture(a with {At=now.AddSeconds(1)},true,true);
        box.EndStall(now.AddSeconds(5));await store.Pending;
        var analysis=BoxAnalysis.Analyze(store.Reports.Single());
        Check(analysis.Timeline.Last().Label=="Application recovered"&&analysis.Why.Contains("Paging"),"recovery and localized explanation");
        box.Capture(a with {At=now.AddSeconds(7)},false,false);
        box.Capture(a with {At=now.AddSeconds(8)},true,true);box.EndStall(null);await store.Pending;
        Check(store.Reports.First().Recovered==null,"focus change is not recovery");
        var mock=BoxAnalysis.Example();
        var flagged=mock with {Samples=mock.Samples.Select(p=>p with {Thermal=true,GpuC=47,Game="PrivateName"}).ToArray()};
        Check(BoxAnalysis.Analyze(flagged).Why.Contains("Paging"),"thermal flag cannot mask disk or RAM");
        var idle=flagged with {Samples=[flagged.Samples[0]]};
        Check(BoxAnalysis.Analyze(idle).Why.Contains("cannot establish"),"thermal uncertainty");
        var csv=flagged.Export().ToArray();
        Check(csv.Length==13&&csv.All(s=>s.Split(',').Length==14&&!s.Contains("PrivateName")&&!s.Contains("2026"))&&csv[1].StartsWith("-7,"),"relative and redacted export");
        var data=new GameData(true);
        data.Add("a",0,186);data.Add("a",0,8);data.Add("b",0,300);
        Check(data.TakeBoxSample().Peak==186&&data.TakeBoxSample().Peak==null,"busiest swap chain incremental peak");
        using(var proc=Start("--box-exit")) {
            var target=new GameTarget(proc.Id,proc.StartTime.ToFileTimeUtc(),"Test game");
            Check(GameDetector.ObserveExit(target with {Born=1})==null,"wrong creation time");
            using var handle=GameDetector.ObserveExit(target)??throw new Exception("Cannot observe test exit");
            await proc.StandardInput.WriteLineAsync("exit");await proc.WaitForExitAsync();
            box.GameExit(target.Name,0,now.AddSeconds(10));box.GameExit(target.Name,null,now.AddSeconds(10));
            Check(store.Reports.Length==2,"ignore normal or unavailable exit");
            data.Ping(0,2,172);data.AddThermal(new(0,CpuC:63,GpuC:71,CoreMax:72,GpuHot:87,SsdC:49));
            data.Add("a",1,186);
            box.GameExit(target.Name,GameDetector.ExitCode(handle),now.AddSeconds(9),data.TakeBoxSample());await store.Pending;
            Check(store.Reports[0].Samples[^1] is {CpuC:63,GpuC:71,Lan:2,Wan:172,CoreMax:72,GpuHot:87,SsdC:49}&&data.TakeBoxSample().Wan==null,"thermal and network readings");
            var fault=store.Reports[0];
            Check(BoxAnalysis.Analyze(fault with {Samples=fault.Samples.Select(s=>s with {Thermal=true}).ToArray()}).Why.Contains("access violation"),"exception before limit flag");
            var exit=BoxAnalysis.Analyze(store.Reports[0]);
            Check(exit.Title=="Likely game crash"&&exit.Timeline.Any(t=>t.Label.Contains("186 ms")),"process exit capture");
        }
        for(int i=0;i<15;i++)box.GameExit("Game",1,now.AddSeconds(15+i));
        await store.Pending;
        Check(store.Reports.Length==12&&BoxAnalysis.Analyze(store.Reports[0]).Title=="Nonzero game exit","bounded archive and uncertain nonzero");
        box.GameExit("Game",1,now.AddSeconds(31));box.Stop();store.Clear();
        Check(!Directory.Exists(Path.GetDirectoryName(live))&&store.Reports.Length==0,"pending writes cleared");
        Directory.Delete(root);
        Console.WriteLine("Stall recovery, game peak, process exit status, limits and clear during pending save passed.");
        await RestartDashboard();
    }
}
