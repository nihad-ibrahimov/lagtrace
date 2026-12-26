namespace LagTrace;

public sealed class BenchRun {
    public string Name {get;set;}="";
    public double Cpu {get;set;}
    public double Memory {get;set;}
    public double DiskMs {get;set;}
    public int Timed {get;set;}
    public int Checks {get;set;}
    public int Stalls {get;set;}
    public Dictionary<string,int> Apps {get;set;}=new();
    public BenchRun Copy(){var v=(BenchRun)MemberwiseClone();v.Apps=new(Apps);return v;}
    public void Add(Frame f,bool onset) {
        if(f.State==Response.Unknown||f.App=="LagTrace"||f.App=="Unavailable")return;
        Checks++;Cpu+=f.Cpu;Memory+=f.Memory;
        if(onset)Stalls++;
        if(f.Delays?.DiskMs is double latency){Timed++;DiskMs+=latency;}
        if(Apps.Count<48||Apps.ContainsKey(f.App))Apps[f.App]=Apps.GetValueOrDefault(f.App)+1;
    }
    public double Mean(double value)=>value/Math.Max(1,Checks);
}
public sealed class Experiment {
    public DateTimeOffset Created {get;set;}
    public BenchRun A {get;set;}=new(){Name="A"};
    public BenchRun B {get;set;}=new(){Name="B"};
    public int Stage {get;set;} // 0 ready, 1 collecting A, 2 intermission, 3 collecting B, 4 complete
    public bool Paused {get;set;}
    public Experiment Copy()=>new(){A=A.Copy(),B=B.Copy(),Created=Created,Stage=Stage,Paused=Paused};
    public void Add(Frame frame,bool onset) {
        if(!Paused&&Stage is 1 or 3)(Stage==1?A:B).Add(frame,onset);
    }
    public double Overlap()=>A.Apps.Sum(x=>Math.Min(A.Mean(x.Value),B.Mean(B.Apps.GetValueOrDefault(x.Key))));
    public string Verdict() {
        if(Math.Min(A.Checks,B.Checks)<120)return "Collect at least two minutes in each run.";
        if(Overlap()<.7)return "Foreground workloads differ. Repeat using the same apps.";
        if(Math.Max(A.Checks,B.Checks)>Math.Min(A.Checks,B.Checks)*1.5)return "Unequal lengths. Aim for similar observation times.";
        var diff=B.Mean(B.Cpu)-A.Mean(A.Cpu);
        return Math.Abs(diff)<2?"Similar average CPU use in these runs.":$"Run B averaged {Math.Abs(diff):0.#} percentage points {(diff<0?"less":"more")} CPU.";
    }
}
public sealed class BootLog {
    public DateTimeOffset Boot {get;set;}
    public int First {get;set;}
    public int Last {get;set;}
    public int Calm {get;set;}
    public int? Ready {get;set;}
    public int Samples {get;set;}
    public Dictionary<string,double> Cost {get;set;}=new();
    public Dictionary<string,int> Seen {get;set;}=new();
    public BootLog Copy(){var c=(BootLog)MemberwiseClone();c.Cost=new(Cost);c.Seen=new(Seen);return c;}
}
public record WeekDigest(DateOnly End,int Days,int Stalls,int Checks,double Lost,double? Previous);
public partial class History {
    public List<BootLog> Boots {get;set;}=[];
    public Experiment? Lab {get;set;}
    public bool EarlyAlerts {get;set;}
    public WeekDigest? Weekly {get;set;}
    public void RecordBoot(Frame f,DateTimeOffset boot) {
        double age=(f.At-boot).TotalSeconds;
        if(age is <0 or >300)return;
        int n=(int)age;
        var row=Boots.LastOrDefault();
        if(row==null||Math.Abs((row.Boot-boot).TotalSeconds)>5){
            Boots.Add(row=new(){Boot=boot,First=n});
            if(Boots.Count>10)Boots.RemoveAt(0);
        }
        if(n-row.Last>2)row.Calm=0;
        row.Last=n;row.Samples++;
        row.Calm=f.Cpu<25&&f.Disk is <35&&f.State==Response.Ready?row.Calm+1:0;
        if(row.Calm>=20&&row.Ready==null)row.Ready=n;
        foreach(var p in f.Top) {
            if(p.Cpu<.2&&p.Io<1||!row.Cost.ContainsKey(p.Name)&&row.Cost.Count>=64)continue;
            row.Cost[p.Name]=row.Cost.GetValueOrDefault(p.Name)+p.Cpu;
            row.Seen.TryAdd(p.Name,n);
        }
    }
    public WeekDigest Digest(DateOnly end) {
        var now=Days.Where(d=>d.Date<=end&&d.Date>end.AddDays(-7)).ToList();
        var previous=Period.Of(Days.Where(d=>d.Date<=end.AddDays(-7)&&d.Date>end.AddDays(-14)));
        return new(end,now.Count,now.Sum(d=>d.Stalls),now.Sum(d=>d.Checks),now.Sum(d=>d.WaitSeconds),previous.Rate);
    }
    public void PruneTools(DateTimeOffset now) {
        Boots.RemoveAll(b=>b.Boot<now.AddDays(-7));
        if(Lab?.Created<now.AddDays(-7))Lab=null;
        var day=DateOnly.FromDateTime(now.LocalDateTime);
        var sunday=day.AddDays(-1-((int)day.DayOfWeek+6)%7);
        if(Weekly?.End!=sunday)Weekly=Digest(sunday);
    }
    public void ValidateTools() {
        if(Boots==null||Boots.Any(x=>x?.Cost==null||x.Seen==null)||
            Lab!=null&&(Lab.A?.Apps==null||Lab.B?.Apps==null||Lab.Stage is <0 or >4))throw new InvalidDataException();
        if(Lab?.Stage is 1 or 3)Lab.Paused=true;
    }
}
