using LagTrace;
using Frame=LagTrace.Frame;

// Isolated WPF input and layout cost. Does not measure GPU presentation or disk I/O.
internal static class MonitorBench {
    public static void Run() {
        var ui=new Thread(Bench);
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();ui.Join();
    }
    static void Bench() {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var w=new MainWindow(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()),true){ShowActivated=false,ShowInTaskbar=false,Opacity=0};
        w.Show();
        var now=DateTimeOffset.UtcNow;
        Frame Sample(int i)=>new(now.AddSeconds(i-600),28+19*Math.Cos(i),45+i%5,3+i%40,"Editor",12,Response.Ready,
            [new("Code",i%20,1),new("Sync",11,2),new("Browser",7,3),new("Notes",2,1),new("Music",1,0)]);
        static void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Measure(string name,Action<int> action,int n) {
            var timings=new double[n];
            for(int i=-20;i<n;i++) {
                if(i==0)GC.Collect();
                long prior=GC.GetAllocatedBytesForCurrentThread();
                long start=Stopwatch.GetTimestamp();
                action(i);
                w.UpdateLayout();
                var elapsed=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if(i>=0){timings[i]=elapsed;bytes+=GC.GetAllocatedBytesForCurrentThread()-prior;}
            }
            Array.Sort(timings);
            Console.WriteLine($"{name} n={n}, median {timings[n/2]:F3} ms, p95 {timings[(int)(n*.95)]:F3} ms, allocated {bytes/n} B/op");
            bytes=0;
        }
        Click(w.Long);
        for(int i=0;i<301;i++)w.Accept(Sample(i));
        Measure("live",i=>w.Accept(Sample(i+321)),180);
        var source=PresentationSource.FromVisual(w);
        Measure("scrub",i=>w.Plot.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,((i+20)/150)%2==0?Key.Left:Key.Right){RoutedEvent=Keyboard.KeyDownEvent}),450);
        Click(w.Live);
        Measure("navigation",i=>Click(i%2==0?w.Logs:w.Home),80);
        Click(w.Home);
        for(int i=501;i<528;i++) {
            var f=Sample(i);
            if(i is 516 or 517)f=f with {State=Response.Timeout,Cpu=96,Memory=97,Disk=99};
            w.Accept(f);
        }
        Measure("why open",_=>Click(w.Why),80);
        var scope=FindChart(w.Other)??throw new Exception("Replay chart missing");
        Measure("incident scrub",i=>scope.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,0,((i+20)/12)%2==0?Key.Left:Key.Right){RoutedEvent=Keyboard.KeyDownEvent}),240);
        Measure("insights navigation",i=>Click(i%2==0?w.Insights:w.Home),80);
        w.Close();app.Shutdown();
    }
    static Chart? FindChart(DependencyObject parent) {
        if(parent is Chart chart)return chart;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            if(FindChart(VisualTreeHelper.GetChild(parent,i)) is Chart found)return found;
        return null;
    }
    static long bytes;
}
