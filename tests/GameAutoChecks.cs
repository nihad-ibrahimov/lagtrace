using LagTrace;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using Frame=LagTrace.Frame;
internal static partial class GameAutoChecks {
    sealed class FakeCpu : ICpuReader {
        public bool Closed;
        public Task<CpuHeat> Read(CancellationToken token)=>Task.FromResult(new CpuHeat(61,69));
        public void Dispose()=>Closed=true;
    }
    static async Task WaitUntil(Func<bool> ready,int timeout=6000) {
        long deadline=Environment.TickCount64+timeout;
        while(!ready()&&Environment.TickCount64<deadline)await Task.Delay(80);
    }
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
            var obj=VisualTreeHelper.GetChild(root,i);
            if(obj is T t)yield return t;
            foreach(var c in Children<T>(obj))yield return c;
        }
    }
    internal static void Snap(Window w,string name) {
        w.UpdateLayout();
        var root=(FrameworkElement)w.Content;
        var image=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        Directory.CreateDirectory("artifacts");
        using var file=File.Create("artifacts/"+name+".png");encoder.Save(file);
    }
    public static async Task Run() {
        await GameHistoryChecks.Run();
        using(var helper=await GameFrames.Open(false)) {
            Check(helper.Ready,"helper setup");
            using var token=new CancellationTokenSource(4000);
            for(int i=0;i<2;i++)Check((await helper.Capture(new(Environment.ProcessId,1,"Invalid"),new(true),token.Token)).Contains("not running"),"unrelated process rejected");
        }
        Console.WriteLine("Non-elevated helper connected and rejected two unrelated PIDs.");
        var thread=new Thread(Ui);
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    }
    static void Ui() {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var folder=Directory.CreateTempSubdirectory("LagTraceAuto").FullName;
        var interrupted=new BlackBoxStore(folder,Hardware.Boot);
        var now=DateTimeOffset.Now;
        interrupted.Write(new(Guid.NewGuid(),BoxKind.Rolling,now,[new(now,11,21,31,4)]));
        interrupted.Pending.GetAwaiter().GetResult();
        int id=0;
        var fakeCpu=new FakeCpu();
        int cpuStarts=0,sensorReads=0;
        bool simulateRadeon=false;
        var w=new MainWindow(Path.Combine(folder,"history.json")){
            CpuProbe=_=>++cpuStarts==1?Task.FromException<ICpuReader>(new System.ComponentModel.Win32Exception(1223)):Task.FromResult<ICpuReader>(fakeCpu),
            DriverProbe=(cancel,started)=>{
                started();
                var hits=Enumerable.Range(0,6).Select(i=>new DriverHit("ndis.sys","DPC",1,1000-i,1000-i,System.Diagnostics.Stopwatch.GetTimestamp()))
                    .Append(new DriverHit("testdevice.sys","ISR",12,550,1200,System.Diagnostics.Stopwatch.GetTimestamp())).ToArray();
                return Task.FromResult(new DriverReport(hits,0,0,18));
            },
            SensorProbe=sec=>{Interlocked.Increment(ref sensorReads);
                if(Volatile.Read(ref simulateRadeon))return DirectChecks.RxSample(sec);
                return new(sec,58,3740,GpuC:51,GpuMHz:1470,GpuW:10.5,GpuLimited:false,
                CoreMax:64,GpuHot:67,BusyCore:82,CoreIndex:2,VramMiB:4096,CapacityMiB:8192,Supply:1,SsdC:49,DirectSsd:true,NativeHot:true);},
            SimulateLimitedAccess=true,DetectGame=()=>id==0?null:new(id,1,id==91?"Counter-Strike 2":"VALORANT"),IsGameAlive=t=>id==t.Pid,ShowActivated=false,Opacity=0,HiddenTestPopup=true,ShowInTaskbar=false
        };
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Button ByName(string name)=>Children<Button>(w.Other).First(x=>x.Content as string==name);
        app.Startup+=async (_,_)=>{
            w.Show();w.SetupGames(false);w.UpdateLayout();
            Snap(w,"cs2-start");
            await w.recorder!.Store.Pending;Click(w.Home);w.UpdateLayout();
            Check(w.BoxNotice.Visibility==Visibility.Visible,"recovery banner");Click(w.BoxNotice);w.UpdateLayout();
            Check(w.BoxNotice.Visibility==Visibility.Collapsed&&Children<TextBlock>(w.Other).Any(t=>t.Text.Trim()=="Recording interrupted"),"recovered report");
            Click(w.BlackBox);w.UpdateLayout();Click(ByName("Try example"));Snap(w,"black-box");
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="Application recovered"),"box timeline");
            Click(ByName("Show all readings  (12)"));w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text.Contains("Frame ms")&&t.Text.Contains("WAN ms")),"sensor columns");
            Click(ByName("Close example"));w.UpdateLayout();Click(ByName("Turn off"));w.UpdateLayout();
            Check(w.recorder?.Store.Enabled==false,"off control");Click(ByName("Turn on"));Click(w.Game);w.UpdateLayout();
            await ProfileUiChecks.Run(w,folder);
            Click(w.Thermal);await Task.Delay(1350);Snap(w,"thermal-live");
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="51 °C"),"live thermal reading");
            foreach(var expected in new[]{"64 °C","67 °C","16 °C","50%","Thread 2","AC"})
                Check(Children<TextBlock>(w.Other).Any(t=>t.Text==expected),"thermal UI "+expected);
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text.Contains("49 °C")),"shared SSD temperature");
            Click(ByName("Scan drivers · 15 s"));w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text.Contains("testdevice.sys")),"device shown after shared modules");
            Click(ByName("Show top 7  ▾"));w.UpdateLayout();Click(ByName("Show fewer  ▴"));
            Volatile.Write(ref simulateRadeon,true);
            w.CpuAccessPreview=new(false,false,true,true);
            Click(w.Settings);w.UpdateLayout();
            Check(ByName("Set up CPU").IsEnabled,"settings setup on clean PC");
            Click(w.Thermal);w.UpdateLayout();
            Check(ByName("Set up CPU").IsEnabled&&Children<TextBlock>(w.Other).Any(t=>t.Text.Contains("signed PawnIO")),"clean PC setup hint");
            Check(!Children<Button>(w.Other).Any(b=>b.Content as string is "Allow once" or "Enable CPU"),"no unusable manual option");
            await WaitUntil(()=>Children<TextBlock>(w.Other).Any(t=>t.Text=="GPU · Radeon"));
            foreach(string expected in new[]{"GPU · Radeon","65 °C","82 °C","17 °C","50%"})
                Check(Children<TextBlock>(w.Other).Any(t=>t.Text==expected),"Radeon UI "+expected);
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text.StartsWith("GPU load")&&t.Text.Contains("91%")),"Radeon load");
            Snap(w,"thermal-first-run");
            Volatile.Write(ref simulateRadeon,false);
            w.CpuAccessPreview=new(true,false,true,true);
            Click(w.Settings);Click(w.Thermal);w.UpdateLayout();
            Check(ByName("Set up CPU").IsEnabled&&ByName("Allow once").IsEnabled&&cpuStarts==0,"driver already installed");
            w.CpuAccessPreview=null;
            Click(w.Settings);Click(w.Thermal);w.UpdateLayout();
            Click(ByName("Enable CPU"));w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="CPU access declined."),"CPU denial handled");
            Click(ByName("Enable CPU"));
            await WaitUntil(()=>Children<TextBlock>(w.Other).Any(t=>t.Text=="69 °C"));
            w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="69 °C"),"direct hottest core");
            Check(ByName("Stop CPU").IsEnabled,"temporary CPU sensor");
            Snap(w,"thermal-direct");
            Click(ByName("Stop CPU"));w.UpdateLayout();
            Check(fakeCpu.Closed,"CPU helper released");
            Click(w.Settings);w.UpdateLayout();Snap(w,"release-settings");
            int before=sensorReads;await Task.Delay(2250);
            Check(before==sensorReads,"no hidden sensor work");
            var autos=new List<FakeCpu>();
            w.AutoCpuProbe=_=>{var next=new FakeCpu();autos.Add(next);return Task.FromResult<ICpuReader>(next);};
            Click(w.Thermal);await WaitUntil(()=>autos.Count>0&&Children<TextBlock>(w.Other).Any(t=>t.Text=="69 °C"));w.UpdateLayout();
            Console.WriteLine($"Auto CPU starts {autos.Count}, manual requests {cpuStarts}, total samples {sensorReads}, buttons {string.Join(",",Children<Button>(w.Other).Select(b=>b.Content as string))}");
            Check(autos.Count==1&&cpuStarts==2&&ByName("Stop CPU").IsEnabled,"automatic start without prompt");
            Snap(w,"thermal-auto");
            Click(w.Pause);w.UpdateLayout();
            Check(autos[0].Closed,"paused service released");
            Click(w.Pause);await WaitUntil(()=>autos.Count>=2);w.UpdateLayout();
            Check(autos.Count==2&&cpuStarts==2,"automatic restart");
            Click(ByName("Stop CPU"));await Task.Delay(2200);w.UpdateLayout();
            Check(autos[1].Closed&&autos.Count==2,"manual stop persists");
            Click(ByName("Start CPU"));w.UpdateLayout();
            Check(autos.Count==3&&cpuStarts==2,"manual resume without prompt");
            Click(w.Settings);w.UpdateLayout();
            Check(ByName("Remove CPU service").IsEnabled,"account removal control");
            await WaitUntil(()=>autos[2].Closed,12000);
            Check(autos[2].Closed&&autos.Count==3,"service idle release");
            w.AutoCpuProbe=null;
            Check(ByName("Check now").IsEnabled,"manual update check");Click(w.Thermal);
            Click(w.Pause);w.UpdateLayout();Check(!Children<TextBlock>(w.Other).Any(t=>t.Text=="51 °C"),"clear on pause");Click(w.Pause);
            Click(w.Internet);Snap(w,"internet-ready");Click(ByName("Try example"));Snap(w,"internet-detective");
            var net=Children<GamePlot>(w.Other).Single();
            Click(Children<Button>(w.Other).Single(x=>AutomationProperties.GetName(x).StartsWith("Inspect network event")));
            Check(net.Selected==21&&net.WindowSeconds==15,"timeout streak zoom");
            w.Width=850;w.Height=560;Snap(w,"internet-narrow");
            Check(w.Settings.ActualHeight>0&&w.Tray.ActualHeight>0,"navigation at minimum height");
            var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceled=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            w.ProbePath=async (data,token,limit,progress)=>{data.Ping(0,2,15);progress.Report(1);entered.SetResult();using var reg=token.Register(()=>canceled.SetResult());await Task.Delay(-1,token);};
            Click(ByName("Run 30 s test"));await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(80);w.UpdateLayout();Check(Children<GamePlot>(w.Other).Any(),"live internet plot");
            Click(w.Pause);await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));w.UpdateLayout();
            Check(!ByName("Run 30 s test").IsEnabled,"paused");Click(w.Pause);w.UpdateLayout();
            w.ProbePath=(data,token,limit,progress)=>{for(int i=0;i<limit;i++)data.Ping(i,3,18);progress.Report(limit);return Task.CompletedTask;};
            Click(ByName("Run 30 s test"));
            for(int tries=0;tries<50&&!Children<TextBlock>(w.Other).Any(t=>t.Text=="No internet spikes detected");tries++){await Task.Delay(40);w.UpdateLayout();}
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="No internet spikes detected"),"completed check");
            Click(ByName("Try example"));w.UpdateLayout();Click(ByName("Close example"));w.UpdateLayout();Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="No internet spikes detected"),"real test preserved");
            Click(ByName("Clear"));w.Width=1190;w.Height=830;Click(w.Game);w.UpdateLayout();
            var ping=Children<CheckBox>(w.Other).Single();ping.IsChecked=false;ping.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click(ByName("Enable game reports"));
            Check(File.ReadAllText(Path.Combine(folder,"game-mode.txt"))=="games","Opt-in");
            Snap(w,"games-ready");
            if(GameCapture.Bundled)Check(ByName("One-time FPS setup").IsEnabled&&ByName("Allow once").IsEnabled,"explicit FPS options");
            Click(ByName("Manage games"));
            w.ChangeRule(@"D:\Indie\Space Racer.exe",true);w.ChangeRule(@"D:\Games\Utility.exe",false);
            w.Width=850;w.Height=740;Snap(w,"games-rules");Click(ByName("Manage games"));Click(w.Tray);
            Check(!w.IsVisible,"hidden");
            id=91;w.PollGame();Check(w.MatchRunning,"auto start");
            w.Accept(new Frame(DateTimeOffset.UtcNow,42,20,15,"test",91,Response.Ready,[]));
            await Task.Delay(1500);
            id=0;
            for(int i=0;i<40&&w.MatchAlert==null;i++)await Task.Delay(100);
            Check(w.MatchAlert!=null&&!w.MatchRunning&&w.LastMatch!.Result.Points[0].Cpu!=null,"exit report");
            Check(w.LastMatch!.Result.Thermals.Any(s=>s.GpuC==51),"tray thermal samples without FPS access");
            var toast=w.MatchAlert!;
            Check(toast.IsVisible&&!toast.ShowActivated&&toast.Left>0&&toast.Top>0,"bottom-right placement");
            Snap(toast,"games-alert");
            Click(Children<Button>(toast).Single(b=>b.Content?.ToString()?.StartsWith("Open report")==true));
            Check(w.IsVisible&&w.MatchAlert==null&&w.TitleText.Text.Contains("Game session"),"direct report navigation");
            Snap(w,"cs2-report");
            Click(w.Game);w.UpdateLayout();Snap(w,"cs2-latest");id=92;w.PollGame();Check(w.MatchRunning,"second launch");
            Check(w.LastMatch!.GameName=="Counter-Strike 2","first report identity");
            id=0;for(int i=0;i<45&&w.MatchAlert==null;i++)await Task.Delay(100);
            Check(w.LastMatch?.GameName=="VALORANT"&&w.MatchAlert!=null,"second game report");
            w.DismissGameAlert();id=94;w.PollGame();Check(w.MatchRunning,"third match");
            Click(w.Pause);w.PollGame();Check(!w.MatchRunning&&w.MatchAlert==null,"pause");
            Click(w.Pause);w.PollGame();Check(!w.MatchRunning,"suppress duplicate");
            w.UpdateLayout();Click(ByName("Disable"));id=93;w.PollGame();Check(!w.MatchRunning,"opt-out");
            var fixture=new GameData(true);
            var rng=new Random(27);
            for(int i=0;i<2736;i++) {
                double peak=i switch {75=>5510.8,67=>2409.3,92=>1498.5,848=>880.2,2720=>848.9,_=>rng.NextDouble()<.042?39+rng.Next(100):6+rng.NextDouble()*9};
                if(i%2==0)fixture.AddThermal(new(i,67+Math.Round(7*Math.Sin(i*.029))+i/300,3900,62,2400,false,Math.Round(68+17*Math.Min(1,i/1200d)+Math.Sin(i*.04)),i is >=2000 and <=2100?1410:2070,81,null,66,i is >=2010 and <=2050,92));
                fixture.Add("game",i,peak);
                for(int j=1;j<166;j++)fixture.Add("game",i,5.35+.29*Math.Sin(i*.019)+.17*Math.Cos(i*.098)+.28*Math.Sin(i*.55)+rng.NextDouble()*.9);
                fixture.Ping(i,i%365==0?80:1+rng.Next(3),i%365==0||i%499==0?110:14+rng.Next(5)+((i>700&&i<760||i>1990&&i<2000)?10:0));fixture.SystemSample(i,20+rng.Next(31),62,i==75?27.8:8+i%7);
            }
            var report=GameActivityChecks.Fixture(fixture.Report());
            w.Announce(new("CS2  ·  Simulated session",report,"",false,"Counter-Strike 2"));
            Click(Children<Button>(w.MatchAlert!).First(x=>x.Content?.ToString()?.StartsWith("Open report")==true));
            w.Width=1290;w.Height=950;Snap(w,"cs2-dashboard");
            w.Width=850;w.Height=650;Snap(w,"cs2-narrow");
            Click(ByName("Evidence  ▾"));w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text=="Why did I lose FPS?"),"short verdict");
            Click(ByName("Evidence  ▾"));
            Click(Children<Button>(w.Other).First(b=>b.Content?.ToString()?.StartsWith("Worst hitch")==true));
            Click(w.Tray);w.Restore();
            Check(Children<GamePlot>(w.Other).Single().Selected==75,"restore focused hitch");
            Click(ByName("Reset"));
            w.Scroll.ScrollToEnd();Snap(w,"cs2-events");
            var plot=Children<GamePlot>(w.Other).Single();
            Click(Children<Button>(w.Other).First(b=>AutomationProperties.GetName(b).StartsWith("Inspect Frame hitch")));
            Check(plot.Selected==75&&plot.WindowSeconds==15,"event zoom");
            w.UpdateLayout();Snap(w,"cs2-zoom");
            Check(Children<Button>(w.Other).Count(b=>AutomationProperties.GetName(b).StartsWith("Inspect background activity"))==3,"focus app signals");
            w.Width=1160;w.Height=955;w.UpdateLayout();plot.BringIntoView();Snap(w,"game-hitches");
            Click(ByName("Thermal Detective  ↓"));Snap(w,"thermal-game");
            Click(ByName("33:30  ↑"));w.UpdateLayout();Check(plot.Selected==2010,"thermal event zoom");
            Click(Children<Button>(w.Other).First(b=>b.Content?.ToString()?.StartsWith("Worst hitch")==true));w.UpdateLayout();
            Click(ByName("Freeze Autopsy  ↓"));Snap(w,"freeze-game");
            Check(Children<TextBlock>(w.Other).Any(t=>t.Text.StartsWith("Worst burst"))&&Children<TextBlock>(w.Other).Any(t=>t.Text=="Disk busy"),"worst burst and host load");
            Click(ByName("Later  ›"));w.UpdateLayout();Check(plot.Selected>75,"later burst");
            Click(ByName("‹  Earlier"));w.UpdateLayout();Check(plot.Selected==75,"previous burst");
            w.Width=850;w.Height=600;w.UpdateLayout();Click(ByName("Freeze Autopsy  ↓"));Snap(w,"freeze-narrow");
            Click(ByName("View peak  ↑"));w.UpdateLayout();Check(plot.Selected==75&&plot.WindowSeconds==15,"go to burst");
            Click(ByName("Show overview"));w.UpdateLayout();
            Click(Children<Button>(w.Other).First(b=>AutomationProperties.GetName(b).StartsWith("Inspect background activity")));
            Check(plot.WindowSeconds==15&&plot.Selected==75,"inspect signal timeline");
            Click(ByName("Reset"));Check(plot.Selected==-1&&plot.WindowSeconds==0,"reset zoom");
            Click(Children<Button>(w.Other).First(b=>b.Content?.ToString()?.StartsWith("Network  ")==true));
            Click(ByName("Next"));Click(ByName("Previous"));Click(ByName("Sort by time"));
            Click(ByName("Details"));w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.IsVisible&&t.Text.Contains("busiest swap chain")),"show measurements");
            id=0;Click(w.Game);w.UpdateLayout();Click(ByName("Enable game reports"));
            var start=DateTimeOffset.Now;
            w.Announce(new("VALORANT  ·  Example",report with{Fps=212.7,Low1=109.5},"",false,"VALORANT"){Started=start.AddHours(2)});
            w.Announce(new("Counter-Strike 2  ·  Example",report with{Fps=148,Low1=64.8,Internet=report.Internet with {Median=24}},"",false,"Counter-Strike 2"){Started=start.AddHours(3)});
            w.Announce(new("Counter-Strike 2  ·  Simulated session",report,"",false,"Counter-Strike 2"){Started=start.AddHours(4)});
            w.DismissGameAlert();Click(w.Game);w.Width=1150;w.Height=890;Snap(w,"games-history");
            var keep=Children<CheckBox>(w.Other).Single(x=>AutomationProperties.GetName(x)=="Keep game sessions on this PC");
            keep.IsChecked=true;ClickToggle(keep);
            static void ClickToggle(CheckBox c)=>c.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            w.UpdateLayout();Click(ByName("Open latest"));Snap(w,"games-comparison");
            var changed=Children<Button>(w.Other).First(b=>b.Content?.ToString()?.StartsWith("What changed on my PC?")==true);
            Click(changed);w.UpdateLayout();
            Check(Children<TextBlock>(w.Other).Any(t=>t.IsVisible&&t.Text.StartsWith("GPU at")),"matched cooling comparison");
            Click(w.Thermal);w.UpdateLayout();Click(ByName("Latest game report  ›"));w.UpdateLayout();
            Check(Children<Button>(w.Other).Any(b=>b.Content as string=="Thermal Detective  ↓"),"latest report navigation");
            Click(w.Internet);w.UpdateLayout();Click(ByName("Latest game ping  ›"));Snap(w,"internet-game");
            Click(Children<Button>(w.Other).Single(x=>AutomationProperties.GetName(x).StartsWith("Inspect network event")));Check(Children<GamePlot>(w.Other).Single().Selected>=0,"game ping zoom");
            Click(ByName("Open previous  ›"));w.UpdateLayout();Check(w.Subtitle.Text.Contains("Counter-Strike 2  ·  Example"),"previous saved match");
            Click(w.Game);w.Width=850;w.Height=730;w.UpdateLayout();Click(Children<Button>(w.Other).First(b=>b.Content?.ToString()?.StartsWith("View all  (")==true));Snap(w,"games-history-small");
            Click(ByName("Disable"));
            w.ClearHistory();Check(w.LastMatch==null,"clear game library");
            w.Close();File.Delete(Path.Combine(folder,"game-sessions","keep"));Directory.Delete(Path.Combine(folder,"game-sessions"));File.Delete(Path.Combine(folder,"game-mode.txt"));
            await GameDetectionChecks.Run(folder);
            app.Shutdown();
        };
        app.Run();
        File.Delete(Path.Combine(folder,"game-mode.txt"));File.Delete(Path.Combine(folder,"history.json"));Directory.Delete(folder);
        Console.WriteLine("Opt-in, simulated launch, tray, CPU fallback, exit alert, direct report, second game, pause and opt-out passed.");
    }
}
