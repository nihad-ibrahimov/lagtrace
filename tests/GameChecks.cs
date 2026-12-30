using LagTrace;
internal static class GameChecks {
    static void Check(bool valid,string name){if(!valid)throw new Exception("Game & ping: "+name);}
    public static void Run() {
        var d=new GameData();
        for(int i=0;i<999;i++)d.Add("main",i/100,10);
        d.Add("second",1,400);
        Check(d.Report().Low01==null,"low confidence");
        d.Add("main",9.5,110);
        d.Add("main",600,100);
        d.Add("main",2,double.NaN);
        for(int i=0;i<10;i++)d.Ping(i,2,i==9?84:14);
        var r=d.Report();
        Check(r.Frames==1000&&r.Hitches==1&&r.Overlap==1&&r.Low1==50&&r.Low01==1000d/110,"percentiles and overlap");
        Check(Math.Abs(r.Fps!.Value-1000000d/10100)<.001,"mean FPS");
        Check(r.Export().Count()==11&&r.Export().Last().StartsWith("9,100,90.909,110,1,"),"anonymous export");
        Check(LinkStats.Measure([1,2,3,4]).Median==2.5,"even median");
        var stats=LinkStats.Measure([1,5,-1,100,102,null,-2]);
        Check(stats.Sent==5&&stats.Lost==1&&stats.Loss==20&&stats.Jitter==3&&stats.Errors==1,"network calculations");
        Check(!LinkStats.Measure([-1,-1,-1,-1,-1]).Spike(-1),"ICMP silence");
        Check(GameData.Example().Report().Overlap==1,"example");
        var session=new GameData(true);
        for(int i=0;i<=7200;i++)session.Add("match",i,i==6600?100:10);
        session.Ping(7100,1,50);session.SystemSample(7200,80);
        var hours=session.Report();
        Check(hours.Frames==7201&&hours.Points[6600].Hitches==1&&hours.Points[7100].Internet==50&&hours.Points[7200].Cpu==80,"long match");
        var csv=new PresentCsv();var live=new GameData();
        csv.Read("Application,ProcessID,SwapChainAddress,TimeInSeconds,msBetweenPresents,QPCTime",live,true);
        csv.Read($"game,4,0x1,0.3,16.2,{live.Started+3*Stopwatch.Frequency}",live,true);
        Check(live.Report().Points[3].Peak==16.2,"aligned QPC");
        string file=Path.GetTempFileName();
        try {
            File.WriteAllText(file,"CPUStartTime,FrameTime,SwapChainAddress\n100.12,16.7,0x1\n101.22,8.6,0x1\n101.24,NaN,0x1\n");
            var imported=PresentCsv.Import(file).Report();
            Check(imported.Frames==2&&imported.Points[1].Peak==8.6&&imported.Internet.Sent==0,"standalone CSV");
            File.WriteAllText(file,"fake,header\n1,1\n");
            try {PresentCsv.Import(file);throw new Exception("bad header accepted");}catch(InvalidDataException){}
        }finally{File.Delete(file);}
        Console.WriteLine("Frame times, lows, hitch correlation, ICMP accounting, QPC and CSV passed.");
    }
    public static async Task ActivityDevice() {
        var t=new GameActivity(Environment.ProcessId,Stopwatch.GetTimestamp());
        using var sampler=new Sampler{GameTracking=()=>t};
        var report=new GameData(true);
        using var token=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        for(int i=0;i<9;i++){
            await sampler.NextAsync(token.Token);
            for(int j=0;j<60;j++)report.Add("test",i,j==0?130:12);
        }
        var result=t.Attach(report.Report());
        Check(result.Background!=null&&result.Background.Covered.Length>0,"real process samples");
        using var baseline=new Sampler();
        var tracked=new List<double>();var normal=new List<double>();
        void Measure(Sampler target,List<double> log) {
            var start=Stopwatch.GetTimestamp();
            target.Sample();
            log.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        baseline.Sample();
        for(int i=0;i<12;i++) {
            await Task.Delay(1000);
            if(i%2==0){Measure(sampler,tracked);Measure(baseline,normal);}
            else {Measure(baseline,normal);Measure(sampler,tracked);}
        }
        static double Median(List<double> log)=>log.Order().Skip(5).Take(2).Average();
        Console.WriteLine($"Windows sampler 12 pairs at 1s intervals. Median normal {Median(normal):0.00} ms, tracking {Median(tracked):0.00} ms. Max {normal.Max():0.00}/{tracked.Max():0.00} ms.");
    }
    public static async Task Device() {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Check(await GameProbe.Echo(System.Net.IPAddress.Loopback,timeout.Token)>=0,"loopback");
        Check(GameCapture.Bundled,"PresentMon missing");
        var message=await GameCapture.Trace(Environment.ProcessId,new(),timeout.Token);
        Console.WriteLine("Trace probe: "+message);
        Check(message==""||message.StartsWith("Windows denied"),"trace start or permissions");
        var run=new GameRun(0,true);
        await Task.Delay(5500);
        run.Stop();await run.Finished.WaitAsync(TimeSpan.FromSeconds(4));
        var r=run.Data.Report();
        Console.WriteLine($"Network samples {r.Internet.Sent} errors {r.Internet.Errors}, gateway samples {r.Gateway.Sent}, internet median {r.Internet.Median}, jitter {r.Internet.Jitter}");
        Check(r.Internet.Sent+r.Internet.Errors>=4,"network capture");
    }
}
