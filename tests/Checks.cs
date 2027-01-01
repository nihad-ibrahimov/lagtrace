using LagTrace;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using Frame=LagTrace.Frame;
using Activity=LagTrace.Activity;

internal static class Checks
{
    [DllImport("user32")] static extern nint SendMessageW(nint handle,int message,nint wParam,nint lParam);
    static void Assert(bool ok,string message) {
        if(!ok)throw new Exception(message);
    }
    public static void Run() {
        var random=new Random(42);
        foreach(int size in new[]{0,1,4,5,6,7,12,150,480}) {
            for(int trial=0;trial<10;trial++) {
                var totals=new Dictionary<string,(double cpu,double io)>();
                for(int i=0;i<size;i++)totals.Add($"p{i}",trial==0?(0,0):
                    trial==1?(i,size-i):(random.Next(0,110)+random.NextDouble()*.01,random.Next(0,10)+random.NextDouble()*.01));
                var all=totals.Select(g=>new Activity(g.Key,Math.Round(Math.Min(100,g.Value.cpu),2),Math.Round(g.Value.io,2))).ToArray();
                var expected=all.OrderByDescending(x=>x.Cpu).Take(6).Union(all.OrderByDescending(x=>x.Io).Take(4)).ToArray();
                Assert(expected.SequenceEqual(Sampler.TopActivities(totals)),"Process ranking changed");
            }
        }
        Console.WriteLine("90 process ranking comparisons passed.");
        var start=DateTimeOffset.UtcNow.AddMinutes(-4);
        Frame F(int second,Response r=Response.Ready,int window=1,double cpu=15) =>
            new Frame(start.AddSeconds(second),cpu,55,13,"Sample",23,r,[new Activity("Editor",3,1)]){Window=window};
        var e=new Engine(new());
        e.Add(F(0,Response.Timeout));
        e.Add(F(1,Response.Timeout,2));
        Assert(!e.Stalled,"Two windows combined");
        e.Add(F(2,Response.Unknown));e.Add(F(3,Response.Timeout));
        e.Add(F(10,Response.Timeout));
        Assert(!e.Stalled,"Gap combined with timeout");
        e.Add(F(11,Response.Timeout,1,96));
        e.Bookmark(F(0));
        e.Add(F(12,Response.Timeout));
        var summary=Summary.Of(e.Data.Buckets);
        Assert(summary is {Samples:7, Checked:6, Stalls:1, Seconds:3}&&e.Data.Events.Count==2,"Counts failed");
        Assert(e.Data.Events[0].Note.Title.Contains("CPU")&&e.Data.Events[1].Manual,"Snapshot overwritten");
        e.Break();e.Add(F(13,Response.Timeout));Assert(!e.Stalled,"Pause joined events");
        e.Mark(start.AddSeconds(14),"Tab cleanup");
        e.Add(F(15));Assert(e.Data.Buckets.Count==4 && e.Data.Buckets[^1].Count==1,"Missing comparison split");
        e.Mark(start.AddSeconds(17),"Late sample");
        e.Add(F(16));e.Add(F(18));
        Assert(e.Data.Buckets[^1].At==F(18).At,"Sample crossed checkpoint");
        Assert(!LagTrace.Diagnostics.Spike(Enumerable.Repeat(1d,19),80,22),"Short baseline");
        Assert(LagTrace.Diagnostics.Spike(Enumerable.Repeat(1d,28),50,22),"Spike missed");
        Assert(LagTrace.Diagnostics.Explain(F(16) with {Memory=99},[]).Title.Contains("Memory"),"Memory reasoning");
        Assert(LagTrace.Diagnostics.Explain(F(16) with {Disk=91},[]).Title.Contains("Disk"),"Disk reasoning");
        Assert(LagTrace.Diagnostics.Explain(F(16,Response.Unknown),[]).Title.Contains("Limited"),"Unknown response");
        var multi=F(20,Response.Timeout,1,95) with {Memory=97,Disk=99};
        foreach(int mask in new[]{0,1,2,3,4,5,6,7}) {
            var frame=multi with {Cpu=(mask&1)>0?95:9,Memory=(mask&2)>0?97:52,Disk=(mask&4)>0?99:5};
            var note=LagTrace.Diagnostics.Explain(frame,[]);
            var count=System.Numerics.BitOperations.PopCount((uint)mask);
            Assert(note.SignalCount==count,"Incorrect simultaneous pressure count");
            if(count>1) {
                Assert(note.Explanation.Contains("CPU 95%")==((mask&1)>0),"CPU evidence");
                Assert(note.Explanation.Contains("Memory 97%")==((mask&2)>0),"Memory evidence");
                Assert(note.Explanation.Contains("Disk 99%")==((mask&4)>0),"Disk evidence");
            }
        }
        var timed=new Engine(new());
        Assert(!timed.Add(multi,1.1)&&timed.Add(multi with {At=start.AddSeconds(21)},2.04),"Stall confirmation");
        timed.Bookmark(F(18));
        Assert(timed.EndStall(2.68)&&!timed.EndStall(2.8),"Duplicate completion");
        Assert(Math.Abs(timed.Data.Events[0].Seconds-2.68)<.001&&timed.Data.Events[1].Manual&&
            Math.Abs(Summary.Of(timed.Data.Buckets).Seconds-2.68)<.001,"Final timing or summary");
        Assert(timed.Data.Events[0].Note.SignalCount==3,"Lost concurrent signals");
        timed.Add(multi with {State=Response.Ready,At=start.AddSeconds(22)});
        timed.Add(multi with {State=Response.Ready,At=start.AddSeconds(23)});
        Assert(timed.Data.Events.Count==2,"Pressure alone invented a stall");
        Console.WriteLine("All 8 pressure combinations, final duration, summary and duplicate recovery passed.");
        var folder=Directory.CreateTempSubdirectory("LagTraceTests-").FullName;
        var file=Path.Combine(folder,"history.json");
        e.Data.Write(file);
        Assert(!File.ReadAllText(file).Contains("\"Window\""),"Window handle persisted");
        var restored=History.Read(file);
        Assert(restored.Label=="Late sample"&&restored.Events.Count==2,"History reload");
        var copy=restored.Snapshot();
        restored.Buckets[0].Count++;
        Assert(copy.Buckets[0].Count+1==restored.Buckets[0].Count,"Mutable history leaked into queued write");
        restored.Prune(start.AddDays(8));
        Assert(restored.Buckets.Count==0&&restored.Events.Count==0&&restored.Mark==null,"Pruning");
        File.WriteAllText(file,"{\"Events\":[null]}");
        try {History.Read(file);throw new Exception("Invalid file loaded");}catch(InvalidDataException){}
        File.Delete(file);
        Console.WriteLine("Engine, counters, diagnostics and storage passed.");
        var ui=new Thread(()=>Ui(file));
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();ui.Join();
        File.Delete(file);Directory.Delete(folder);
    }

    static void Ui(string file) {
        System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("en-US");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        static void Click(Button button) {
            Assert(button.IsEnabled,"Disabled "+button.Content);
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        static IEnumerable<T> Children<T>(DependencyObject parent) where T:DependencyObject {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                var child=VisualTreeHelper.GetChild(parent,i);
                if(child is T t)yield return t;
                foreach(var item in Children<T>(child))yield return item;
            }
        }
        var w=new MainWindow(file,true){ShowActivated=false,ShowInTaskbar=false,Opacity=0};
        w.Show();
        void Render(string name) {
            w.UpdateLayout();
            var root=(FrameworkElement)w.Content;
            var bmp=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory("artifacts");
            using var stream=File.Create("artifacts/"+name+".png");
            encoder.Save(stream);
        }
        Render("empty");
        Click(w.Game);Render("game-empty");
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Example"));Render("game");
        Assert(Children<GamePlot>(w.Other).Any(),"Missing game chart");
        Click(w.Home);
        Click(w.Why);Render("why-disk");
        Assert(w.Subtitle.Text.Contains("Simulated")&&Children<TextBlock>(w.Other).Any(t=>t.Text.Contains("Disk pressure"))&&
            !Children<Button>(w.Other).Any(b=>b.Content as string=="Export redacted report"),"Unlabeled example or export");
        Click(w.Home);Assert(!w.Save.IsEnabled,"Example affected real samples");
        var now=DateTimeOffset.UtcNow;
        var samples=new List<Frame>();
        for(int i=0;i<100;i++) {
            double cpu=17+8*Math.Sin(i*.66)+4*Math.Sin(i*1.8)+(i is 74 or 75 ? 70:0);
            var f=new Frame(now.AddSeconds(i-100),cpu,60+2*Math.Sin(i/10d),7+5*Math.Sin(i/3d)+((i%17==0)?25:0),
                "Editor",2,i is 74 or 75?Response.Timeout:Response.Ready,
                [new("Browser",cpu*.52,0.2),new("Editor",3,1.3),new("Explorer",1.4,1.1),new("Sync",1,12),new("Music",.3,.15)]);
            samples.Add(f);
            w.Accept(f);
        }
        Render("overview");
        Click(w.Why);Render("why");
        Assert(w.TitleText.Text.Contains("freeze")&&Children<Chart>(w.Other).Any(),"Why screen");
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Play"));
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Peak"));
        Click(w.Logs);w.UpdateLayout();
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Freeze Autopsy"));Render("freeze-desktop");
        Assert(Children<TextBlock>(w.Other).Any(t=>t.Text=="Freeze Autopsy")&&Children<TextBlock>(w.Other).Any(t=>t.Text=="App responded again"),"autopsy through incidents");
        Click(w.Logs);w.UpdateLayout();
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="App reliability  →"));
        Render("reliability");
        Click(w.Compare);w.UpdateLayout();
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Change detective  →"));
        Render("changes");Click(w.Home);w.UpdateLayout();
        var metric=(Button)w.Metrics.Children[1];
        Click(metric);Assert(w.Plot.Series==1,"Memory highlight failed");
        Render("highlight");Click(metric);Assert(w.Plot.Series==-1,"All series not restored");
        w.Plot.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),0,Key.Left){RoutedEvent=Keyboard.KeyDownEvent});
        Assert(w.TitleText.Text=="Moment replay"&&w.At.Text==samples[^2].At.ToLocalTime().ToString("HH:mm:ss"),"Timeline selection failed");
        Click(w.Live);
        Click(w.Jump);
        var peak=samples.Where(s=>s.State==Response.Timeout).MaxBy(s=>s.Cpu+s.Memory+s.Disk)!;
        Assert(w.Diagnosis.Text.Contains("CPU") && w.At.Text==peak.At.ToLocalTime().ToString("HH:mm:ss"),"Jump to stall failed");
        Assert(w.StateBadge.Visibility==Visibility.Collapsed,"Replay labeled live");
        Render("replay");Click(w.Live);
        Assert(w.StateBadge.IsVisible,"Live indicator missing");
        Click(w.ByIo);Click(w.Long);Click(w.Pause);
        Assert((string)w.Pause.Content=="Resume","Pause failed");
        Click(w.Pause);Click(w.Save);Assert(!w.Save.IsEnabled,"Duplicate saved");
        Click(w.Live);Click(w.Logs);Render("incidents");
        var inspect=Children<Button>(w.Other).Where(b=>b.Content as string=="Inspect  →").ToList();
        Assert(inspect.Count==2,"Missing items");
        Click(inspect[1]);
        Assert(w.Diagnosis.Text.Contains("CPU"),"Inspect wrong snapshot");
        Click(w.Live);Click(w.Compare);w.UpdateLayout();
        Children<TextBox>(w.Other).First().Text="Closed extra tabs";
        Click(Children<Button>(w.Other).First(b=>b.Content as string=="Set checkpoint"));
        w.Accept(samples[0] with {At=DateTimeOffset.UtcNow});
        Render("compare");
        w.Accept(samples[0] with {At=DateTimeOffset.UtcNow.AddMinutes(6)});
        Click(w.Logs);w.UpdateLayout();
        Click(Children<Button>(w.Other).Last(b=>b.Content as string=="Inspect  →"));
        Assert(!w.Plot.IsVisible&&w.Diagnosis.Text.Contains("CPU"),"Old incident incorrectly displayed");
        Render("snapshot");Click(w.Live);
        Click(w.Settings);Render("settings");w.ClearHistory();Click(w.Home);Assert(!w.Save.IsEnabled,"Clear failed");
        Click(w.Insights);Render("insights-empty");Click(w.Home);
        InsightChecks.Populate(f=>w.Accept(f));
        Click(w.Insights);Render("insights");
        void ByText(string label) {
            w.UpdateLayout();
            Click(Children<Button>(w.Other).First(b=>b.Content as string==label));
        }
        ByText("Explore patterns  →");Render("patterns");
        ByText("View group  →");Render("group");ByText("Why?");Render("fingerprint");
        ByText("I've applied a fix");Render("setup-fix");
        ByText("Start test");Render("fix");
        Click(w.Insights);ByText("View trends  →");Render("trends");
        Click(w.Insights);ByText("Inspect device  →");Render("device");
        Click(w.Insights);ByText("Ask about this PC  →");ByText("Which app freezes most?");Render("answer");
        ByText("Inspect evidence  →");Assert(w.TitleText.Text.Contains("freeze"),"Investigator evidence");
        void Tool(string name) {
            Click(w.Insights);ByText("All tools  →");ByText(name+"  →");
        }
        Click(w.Insights);ByText("All tools  →");Render("tools");
        Tool("A/B performance lab");ByText("Start run A");ByText("Pause run");ByText("Resume run");
        ByText("Finish A");ByText("Start run B");ByText("Finish B");Render("ab");
        Tool("Network");Render("network");
        Tool("Weekly health report");Render("weekly");
        Tool("Change timeline");Render("timeline");
        Tool("Startup detective");Render("boot");
        Tool("Memory & background");Render("resources");
        Tool("Hidden delays");Render("delays");
        Click(w.Home);
        var markAt=DateTimeOffset.UtcNow;
        foreach(var point in samples.TakeLast(60))w.Accept(point with {At=markAt+(point.At-samples[^1].At)});
        Click(w.Felt);Render("felt");
        Assert(w.TitleText.Text=="I felt lag","Manual lag review missing");
        Click(w.Settings);w.ClearHistory();Click(w.Home);
        w.Width=880;w.Height=610;w.Accept(samples[^1]);Render("small");
        Click(w.Game);Render("game-cleared");Assert(!Children<GamePlot>(w.Other).Any(),"Game data after clear");w.GameExample();Render("game-small");Click(w.Home);
        Click(w.Insights);Render("insights-small");Click(w.Home);
        Click(w.Why);Render("small-why");Click(w.Home);
        Click(w.Save);Render("small-replay");Click(w.Compare);Render("small-compare");w.Close();
        Console.WriteLine("UI navigation, pause, save, inspect, compare, clear and resize passed.");
        // Reserve Ctrl+Alt+F24 in this isolated test so it can coexist with the installed app.
        var live=new MainWindow(file){ShortcutKey=0x87,ShowActivated=false,ShowInTaskbar=false,Opacity=0};
        live.Show();
        var check=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3.4)};
        check.Tick+=(_,_)=>{
            check.Stop();
            Assert(live.Save.IsEnabled,"Live sampling failed");
            Click(live.Pause);Click(live.Save);
            live.PendingWrite.GetAwaiter().GetResult();
            var history=History.Read(file);
            Assert(history.Events.Count==1&&history.Buckets.Sum(x=>x.Count)>=2,"Live history missing");
            Click(live.Live);
            var beforeMinimize=live.At.Text;
            live.WindowState=WindowState.Minimized;
            live.Accept(samples[2]);
            Assert(live.At.Text==beforeMinimize,"Hidden dashboard updated");
            live.WindowState=WindowState.Normal;
            Assert(live.At.Text==samples[2].At.ToLocalTime().ToString("HH:mm:ss"),"Restore left a stale dashboard");
            Click(live.Tray);
            Assert(!live.IsVisible,"Hide failed");
            live.Restore();Assert(live.IsVisible,"Restore failed");
            Click(live.Pause);
            if(live.Registered) {
                live.Accept(samples[1] with {At=DateTimeOffset.UtcNow});
                SendMessageW(new System.Windows.Interop.WindowInteropHelper(live).Handle,0x312,0x4c54,0x870003);
                live.PendingWrite.GetAwaiter().GetResult();
                Assert(History.Read(file).Events.Last().Marked,"WM_HOTKEY mark not saved");
                Console.WriteLine("Registered isolated Ctrl+Alt+F24 and delivered hotkey message to the isolated WPF window.");
            } else Console.WriteLine("Shortcut unavailable. Tested manual button only.");
            Click(live.Pause);
            Assert(!live.Registered,"Paused shortcut retained");
            Click(live.Pause);
            var fake=samples[74] with {At=DateTimeOffset.UtcNow,App="LagTrace test",Memory=97,Cpu=98,Disk=95};
            live.Accept(fake,1.15);
            Assert(live.CurrentAlert==null,"Single miss alert");
            live.Accept(fake with {At=fake.At.AddSeconds(1)},2.16);
            var toast=live.CurrentAlert;
            Assert(toast!=null&&toast.IsVisible&&!toast.ShowActivated,"Missing non-activating alert");
            live.Accept(fake with {At=fake.At.AddSeconds(2)},3.1);
            Assert(ReferenceEquals(toast,live.CurrentAlert),"Duplicate alert");
            live.FinishStall(3.73);
            Assert(live.PendingWrite.Wait(2000),"Final write delayed");
            live.recorder!.Store.Pending.GetAwaiter().GetResult();
            Click(live.BlackBox);live.UpdateLayout();
            Click(Children<Button>(live.Other).First(b=>b.Content as string=="Incident Replay  →"));live.UpdateLayout();
            Assert(Children<TextBlock>(live.Other).Any(t=>t.Text=="Freeze Autopsy"),"Black Box to Incident Replay");
            var final=History.Read(file);
            Assert(final.Events.Last().Seconds==3.73&&final.Events.Last().Note.SignalCount==3,"Final disk state");
            Click(live.Settings);live.UpdateLayout();
            Click(Children<Button>(live.Other).First(b=>b.Content as string=="Alerts on"));
            Assert(live.CurrentAlert==null,"Alert not dismissed");
            live.Accept(fake with {At=fake.At.AddSeconds(3)},1);
            live.Accept(fake with {At=fake.At.AddSeconds(4)},2);
            live.FinishStall(2.61);
            live.PendingWrite.GetAwaiter().GetResult();
            Assert(live.CurrentAlert==null&&!History.Read(file).DesktopAlerts,"Notification setting failed");
            Console.WriteLine("Notification lifecycle, opt-out and immediate final JSON write passed.");
            live.ClearHistory();live.Close();app.Shutdown();
        };
        check.Start();app.Run();
        Assert(History.Read(file).Events.Count==0,"Clear did not persist");
        Console.WriteLine("Live sampling, persistence and tray passed.");
    }
}
