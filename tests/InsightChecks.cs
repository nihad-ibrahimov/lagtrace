using LagTrace;
using Frame=LagTrace.Frame;

internal static class InsightChecks {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static readonly DateTimeOffset origin=DateTimeOffset.UtcNow.AddMinutes(-42);
    public static Frame Sample(int n,bool busy=false,bool ubiquitous=false,int source=1) {
        bool stall=busy&&n%100 is 50 or 51;
        return new(origin.AddSeconds(n),stall?95:8,57,8,"Editor",12,stall?Response.Timeout:Response.Ready,
            [new("Backup",ubiquitous||stall?24:0,0),new("Always",5,0)]) {
            Running=busy?["Backup","Always"]:["Always"],Power=source,Frequency=2300
        };
    }
    public static void Populate(Action<Frame> add,bool ubiquitous=false) {
        add(Sample(-1) with {App="Backup"});
        for(int n=0;n<1200;n++)add(Sample(n,n<600,ubiquitous));
    }
    public static void Run() {
        var e=new Engine(new());
        Populate(f=>e.Add(f));
        var h=e.Data;
        Check(h.Events.Count==6&&h.Families().Single().Count()==6,"Fingerprint grouping");
        var match=h.Families().Single().First();
        Check(match.Key?.Shape=="sustained rise","Load shape");
        var trace=match.Replay!;
        var steady=trace.Samples.Select(x=>x.At<trace.First?x with {Cpu=93}:x).ToArray();
        Check(Signature.From(match with {Replay=trace with {Samples=steady}}).Shape=="already high","Sustained baseline merged with spike");
        Check(Signature.From(match)!=Signature.From(match with {Seconds=17}),"Duration ranges");
        Check(Signature.From(match)!=Signature.From(match with {Snapshot=match.Snapshot with {App="Other"}}),"App mixed");
        Check(Signature.From(match)!=Signature.From(match with {Snapshot=match.Snapshot with {Cpu=8,Disk=99}}),"Resource mixed");
        var lead=h.Patterns().Single();
        Check(lead is {Other:"Backup",Incidents:6,Total:6,Usual:0},"Did not reject always-on process");
        var pair=h.Conflicts().Single();
        Check(pair.With is {Checks:600,Stalls:6}&&pair.Without is {Checks:600,Stalls:0},"Pair exposure wrong");
        var same=new Engine(new());Populate(f=>same.Add(f),true);
        Check(!same.Data.Patterns().Any(),"Always-active false positive");
        var equal=new Engine(new());
        Populate(f=>equal.Add(f with {Running=["Backup"]}));
        Check(!equal.Data.Conflicts().Any(),"No control exposure");
        var before=h.Baseline("Editor",1);
        Check(!Signals.Separated(new(){Checks=900,Stalls=5},new(){Checks=900}),"Weak small-count evidence");
        for(int ratio=1;ratio<=8;ratio++)for(int count=1;count<=30;count++) {
            var a=new Exposure{Checks=900,Stalls=count};
            var b=new Exposure{Checks=900*ratio,Stalls=count*ratio};
            Check(!Signals.Separated(a,b),"Equal rates at unequal times");
            b.Stalls=0;
            Check(Signals.Separated(a,b)==Signals.Separated(b,a),"Ordering bias");
        }
        Console.WriteLine("240 exposure ratios and counts checked for equal rates and ordering.");
        Check(before.Stalls==6&&before.Checks==1200,"Baseline exposure");
        h.Fix=new("Editor",1,origin.AddSeconds(1200),"SECRET FIX",before,new());
        for(int i=1200;i<1300;i++)e.Add(Sample(i,false,false,2));
        e.Add(Sample(1300) with {State=Response.Unknown});
        e.Add(Sample(1301) with {App="Other"});
        Check(h.Fix.After.Checks==0,"Mismatched power, app or unknown check included");
        for(int i=1302;i<2502;i++)e.Add(Sample(i));
        var study=h.Fix;
        Check(study.After.Checks==1200&&study.Result().Contains("lower"),"Improvement missed");
        Check((study with {Before=study.After,After=study.Before}).Result().Contains("appeared"),"Regression missed");
        Check((study with {After=study.Before}).Result().Contains("No clear"),"Flat result wrong");
        var shortTest=study with {After=new(){Checks=450,Blocks=2}};
        Check(shortTest.Result().Contains("Collecting"),"Claim from short observation");
        var burst=study.Before.Copy();burst.AffectedBlocks=1;
        Check((study with {Before=burst}).Result().Contains("No clear"),"One burst blamed");
        var saved=e.MarkLag(origin.AddSeconds(2501))!;
        Check(saved is {Manual:true,Marked:true}&&saved.Replay!.Samples.Length==60&&
            h.Families().Single().Count()==6&&h.Buckets.Sum(b=>b.Stalls)==6,"Lag mark pollutes count");
        Check(e.MarkLag(origin.AddSeconds(2501))==null,"Duplicate mark");
        Check(!Explanation.Report(saved).Contains("Editor")&&!Explanation.Report(saved).Contains("SECRET"),"Marked report leaked names");
        e.Break();Check(e.MarkLag(origin.AddSeconds(2502))==null,"Stale mark");
        e.Add(Sample(2502));Check(e.MarkLag(origin.AddSeconds(2502))!.Replay!.Samples.Length==1,"Captured across pause");
        for(int i=0;i<18;i++){e.Add(Sample(2503+i));e.MarkLag(origin.AddSeconds(2503+i));}
        Check(h.Events.Count(x=>x.Marked&&x.Replay!=null)==12,"Lag replay retention");
        var copy=h.Snapshot();
        var latest=h.Days.Last().Apps["Editor"];
        int frozen=copy.Days.Last().Apps["Editor"].Sources[1].Checks;
        latest.Sources[1].Checks++;
        Check(copy.Days.Last().Apps["Editor"].Sources[1].Checks==frozen,"Shared learning state");
        var temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            copy.Write(temp);
            var reload=History.Read(temp);
            Check(reload.Fix?.Result().Contains("lower")==true&&reload.Families().Count()==1&&
                reload.Patterns().Count()==1&&reload.Conflicts().Count()==1,"Insights reload");
            Check(!File.ReadAllText(temp).Contains("\"Running\""),"Raw process roster saved");
        } finally {File.Delete(temp);}
        var trend=new Engine(new());
        for(int day=35;day>=0;day--)trend.Add(Sample(0) with {At=origin.AddDays(-day),Startup=1});
        Check(trend.Data.Days.Count==30&&trend.Data.Days.Count(d=>d.Apps.Count>0)==7,"Rolling retention");
        var period=Period.Of(trend.Data.Days);
        Check(period.Startup==1&&period.Ram==null&&period.Rate==null,"Sparse trend guard");
        var dense=Period.Of([new Day{Checks=3600,Stalls=2,Memory=3000,Light=60,Launches=4,LaunchTime=8}]);
        Check(dense.Rate==2&&dense.Ram==50&&dense.Startup==2,"Trend aggregates");
        var month=Enumerable.Range(1,30).Select(n=>new Day{Checks=3600,Stalls=n<=15?2:4,Memory=n<=15?3000:3600,Light=60,
            Launches=4,LaunchTime=n<=15?8:10}).ToArray();
        var early=Period.Of(month.Take(15));var late=Period.Of(month.Skip(15));
        Check(late.Rate==2*early.Rate&&late.Ram-early.Ram==10&&late.Startup-early.Startup==.5,"Paired trend windows");
        var boot=origin.AddMinutes(1);
        Hardware.SavePoint(h,Sample(0),origin.AddDays(-1));
        Hardware.SavePoint(h,Sample(75),boot);
        Check(h.PreviousBoot?.At==origin&&Hardware.Related(new(boot,41,""),h.PreviousBoot,boot)&&
            !Hardware.Related(new(boot.AddHours(-1),41,""),h.PreviousBoot,boot),"Boot correlation");
        Check(Hardware.Kind("Microsoft-Windows-Kernel-Processor-Power",37)!=null&&Hardware.Kind("Other",37)==null&&
            Hardware.Kind("Display",4101)!=null&&Hardware.Kind("Disk",153)!=null,"Provider mismatch");
        h.Prune(origin.AddDays(10));Check(h.Fix==null&&h.LastSeen==null&&h.PreviousBoot==null,"Retention");
        e.Clear();Check(h.Days.Count==0,"Learning reset");
        Console.WriteLine("Fingerprints, competing signals, overlap controls, matched fixes, lag marks, trends, reboot and retention passed.");
    }
    public static void Device() {
        using var s=new Sampler();
        var frame=s.Sample();
        var gpu=Hardware.Gpu();
        var log=Hardware.Events();
        Console.WriteLine($"Power {frame.Power} CPU MHz {frame.Frequency} GPU {gpu}%, events {log.Items.Length}, partial {log.Partial}");
        Check(gpu==null||gpu is >=0 and <=100,"GPU range");
    }
}
