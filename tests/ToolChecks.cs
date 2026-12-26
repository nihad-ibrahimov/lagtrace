using LagTrace;
using Frame=LagTrace.Frame;
internal static class ToolChecks {
    static void Check(bool b,string reason){if(!b)throw new Exception(reason);}
    public static void Run() {
        var origin=DateTimeOffset.UtcNow.AddMinutes(-34);
        Frame Point(int i,bool miss=false)=>new(origin.AddSeconds(i),11,55,8,"Editor",312,miss?Response.Timeout:Response.Ready,[new("Sync",6,0)]){
            Delays=new(2,.2,.1,0,0),Power=1
        };
        var steady=new Latency(2,.3,.1,1,2);
        var signals=new[]{(steady with {DiskMs=55},"Disk latency"),(steady with {Dpc=10},"DPC activity"),
            (steady with {Interrupt=7},"Interrupt activity"),(steady with {Queue=200},"CPU queue"),(steady with {Reads=150},"Paging reads")};
        foreach(var (c,name) in signals) {
            var e=new Engine(new());
            for(int i=0;i<30;i++)e.Add(i is >=15 and <19?Point(i,true) with {Delays=c}:Point(i));
            var inc=e.Data.Events.Single();
            var why=Explanation.For(inc);
            Check(why.Ranked.Single().Confidence=="Strong"&&why.Ranked.Single().Resource==name,"Missing "+name);
            Check(!Explanation.Report(inc).Contains("Editor"),"Hidden report leak");
            Frame[] high=[..Enumerable.Range(0,5).Select(i=>Point(i) with {Delays=c})];
            Check(Detector.Hidden(high,high,high).Single().Confidence=="Limited","High baseline "+name);
            Check(Detector.Hidden(high[..0],high[..1],high).Single().Confidence=="Limited","Brief "+name);
        }
        var engine=new Engine(new());
        void Grow(int i,Func<int,double> size,long start=1,int count=1) {
            var f=Point(i);engine.Add(i%30==0?f with {Footprints=[new("Browser",size(i),start,count)]}:f);
        }
        for(int i=0;i<=1200;i++)Grow(i,n=>200+n*.25);
        Check(engine.GrowthList().Single().Suspicious,"Steady rise missed");
        Check(Investigator.Ask(engine,"Which app uses the most RAM?",DateTimeOffset.Now).Title=="Browser","Highest memory answer");
        Check(engine.WasteList().Single().App=="Sync","Background CPU missed");
        engine.Add(Point(1201) with {App="Sync"});Check(!engine.WasteList().Any(),"Foreground reset");
        for(int i=1202;i<=1230;i++)Grow(i,n=>300,2);
        Check(!engine.GrowthList().Any(),"Restart merged");
        engine.Clear();
        for(int i=0;i<=1200;i++)Grow(i,n=>n<500?200:500);
        Check(!engine.GrowthList().Single().Suspicious,"Single allocation treated as leak");
        engine.Clear();
        for(int i=0;i<=1200;i++)Grow(i,n=>200+n%240,1,i/300+1);
        Check(!engine.GrowthList().Any(g=>g.Suspicious),"Changing process group");
        engine.Clear();
        for(int i=0;i<=1200;i++)Grow(i,n=>200+n%240);
        Check(!engine.GrowthList().Single().Suspicious,"Sawtooth false positive");
        engine.Clear();
        for(int i=0;i<=1200;i++)Grow(i,n=>500+n*.03);
        Check(!engine.GrowthList().Single().Suspicious,"Small growth false positive");
        engine.Clear();
        for(int i=0;i<3600*4;i++)Grow(i,n=>350+n/24d);
        var longWindow=engine.GrowthList().Single();
        Check(longWindow.Suspicious&&longWindow.Minutes==180&&engine.Frames.Count<=301,"Four-hour window cap");
        Check(engine.Data.Events.Count==0,"Growth inferred a stall");
        engine.Clear();
        for(int i=0;i<1800;i++)Grow(i,n=>n%100==0?900:300);
        Check(!engine.GrowthList().Single().Suspicious,"Intermittent spikes");
        engine.Break();Check(!engine.GrowthList().Any(),"Pause leak");
        var forecast=new Engine(new(){EarlyAlerts=true});
        int alerts=0;
        for(int i=0;i<250;i++){
            var p=i%60;
            forecast.Add(Point(i,p is 48 or 49) with {Cpu=p is >=41 and <=49?91:10});
            if(forecast.NotifyRisk)alerts++;
            if(i<180)Check(!forecast.NotifyRisk,"Early forecast");
        }
        var recent=Enumerable.Range(0,60).Select(i=>Point(i) with {Cpu=i>54?95:10}).ToArray();
        Check(Detector.Predict(forecast.Data,recent)?.Repeats==4,"Missed precursor");
        Check(Detector.Predict(forecast.Data,recent.Select(f=>f with {Cpu=95}).ToArray())==null,"Common warning");
        Check(Detector.Predict(forecast.Data,recent.Select(f=>f with {App="Other"}).ToArray())==null,"Different app forecast");
        var cold=recent.Select(f=>f with {Cpu=18}).ToArray();
        Check(Detector.Predict(forecast.Data,cold)==null,"No current precursor");
        var weak=forecast.Data.Snapshot();
        weak.Events.RemoveRange(2,weak.Events.Count-2);
        Check(Detector.Predict(weak,recent)==null,"Two events cannot establish a warning");
        Check(alerts==1,"Missing or repeated warning");
        var boot=new History();
        for(int i=0;i<50;i++)boot.RecordBoot(Point(i) with {Cpu=i<10?90:12},origin);
        boot.RecordBoot(Point(900),origin);
        Check(boot.Boots.Single() is {Ready:29,Samples:50},"Startup steady interval");
        Check(Connectivity.Explain(new(0,null,50)).Contains("blocked")&&Connectivity.Explain(new(5,230,30)).Contains("High")&&
            Connectivity.Explain(new(4,20,20)).Contains("unanswered")&&Connectivity.Explain(new(5,4,null)).Contains("failed"),"Network scenarios");
        Check(Hardware.Kind("Microsoft-Windows-WindowsUpdateClient",19)!=null&&Hardware.Kind("Unrelated",19)==null,"Timeline provider");
        var lab=new Experiment{Stage=1,Created=origin};
        for(int i=0;i<180;i++)lab.Add(Point(i),false);
        lab.Paused=true;lab.Add(Point(185),true);lab.Paused=false;lab.Stage=2;lab.Add(Point(186),true);
        lab.Stage=3;
        for(int i=0;i<180;i++)lab.Add(Point(i) with {Cpu=20},false);
        Check(lab.A.Checks==180&&lab.A.Stalls==0&&lab.Verdict().Contains("more"),"A/B rates");
        lab.B.Apps.Clear();lab.B.Apps["Other"]=180;Check(lab.Verdict().Contains("differ"),"A/B overlap");
        var h=forecast.Data;h.Lab=lab;
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            h.Snapshot().Write(file);
            var reloaded=History.Read(file);
            Check(reloaded.Lab?.Paused==true&&reloaded.Events.First().Snapshot.Delays!=null,"Pause restored lab and counters");
        } finally{File.Delete(file);}
        var d=DateOnly.FromDateTime(DateTime.Today);
        var week=new History{Days=Enumerable.Range(0,14).Select(i=>new Day{Date=d.AddDays(-i),Checks=3600,Stalls=i<7?2:1,WaitSeconds=3}).ToList()}.Digest(d);
        Check(week is {Days:7,Stalls:14,Lost:21,Previous:1},"Week boundaries");
        var calendar=new History{Days=[new(){Date=new DateOnly(2026,12,20),Stalls=3,Checks=1800},
            new(){Date=new DateOnly(2026,12,21),Stalls=2,Checks=600}]};
        calendar.PruneTools(new DateTimeOffset(new DateTime(2026,12,21,12,0,0,DateTimeKind.Local)));
        Check(calendar.Weekly is {Days:1,Stalls:3},"First Monday report");
        calendar.PruneTools(new DateTimeOffset(new DateTime(2026,12,28,12,0,0,DateTimeKind.Local)));
        Check(calendar.Weekly is {Days:1,Stalls:2},"Report refresh");
        int failures=0;
        var prompts=new (string,int)[]{("Why did my PC freeze?",0),("why was my PC slow yesterday evening?",0),("What made the laptop stutter?",0),
            ("Explain the last stall",0),("Which app freezes most?",1),("which app causes the most freezes?",1),
            ("is my ram enough for my workload?",2),("Do I need more RAM?",2),("Any memory leaks?",3),("which program keeps growing?",3),
            ("did the latest Windows update affect performance?",4),("Did my fix work?",5),("how much time did I lose?",6),
            ("how many freezes today?",6),("what is using CPU in the background?",7),("common patterns?",8),
            ("any similar freezes?",8),("what about disk latency?",9),("which apps conflict?",10),("how long to boot?",11),
            ("is it getting slower?",12),("Will my pc freeze soon?",13),("tell me a joke",-1),("write some code",-1),
            ("delete everything",-1),("What is today's weather?",-1)};
        foreach(var (prompt,expected) in prompts) {
            int actual=Investigator.Intent(prompt.ToLowerInvariant());
            if(actual!=expected){Console.WriteLine($"Intent {prompt} got {actual}, expected {expected}");failures++;}
        }
        Check(failures==0,"Intent routing");
        Check(Investigator.Ask(forecast,"Why did my PC freeze?",DateTimeOffset.Now).Evidence!=null,"Missing local evidence");
        Check(Investigator.Ask(forecast,"Why was it slow yesterday evening?",DateTimeOffset.Now.AddDays(2)).Evidence==null,"Invented event");
        Console.WriteLine("Latency, growth, forecasts, startup, background, network, timeline, lab, weekly, 26 local intent checks and date filters passed.");
    }
    public static void Real() {
        using var sampler=new Sampler();
        var initial=sampler.Sample();Thread.Sleep(1050);var next=sampler.Sample();
        var local=Connectivity.Local();
        var route=Connectivity.Online(true).GetAwaiter().GetResult();
        Console.WriteLine($"Loopback replies {route.Success}, local lookup {route.Dns!=null}");
        Check(route.Success==5&&route.Dns!=null,"Local network probe failed");
        Console.WriteLine($"Memory groups {initial.Footprints?.Length}, delays {next.Delays}, local adapter {local.Connected}, TCP owner groups {local.Owners.Count}, Wi-Fi available {local.Wifi.HasValue}");
    }
}
