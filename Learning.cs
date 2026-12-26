namespace LagTrace;

// Counts are conditional on observable foreground checks. A multi-second stall
// contributes just one onset. Five-minute blocks guard against a single short burst.
public sealed class Exposure {
    public int Checks {get;set;}
    public int Stalls {get;set;}
    public int Blocks {get;set;}
    public int AffectedBlocks {get;set;}
    public long LastBlock {get;set;}=-1;
    public long LastAffected {get;set;}=-1;
    public void Add(DateTimeOffset at,bool onset) {
        long slot=at.UtcTicks/(TimeSpan.TicksPerMinute*5);
        Checks++;
        if(slot!=LastBlock){Blocks++;LastBlock=slot;}
        if(onset){Stalls++;if(slot!=LastAffected){AffectedBlocks++;LastAffected=slot;}}
    }
    public double Rate()=>Stalls*3600d/Math.Max(1,Checks);
    public Exposure Copy()=>(Exposure)MemberwiseClone();
    public static Exposure Sum(IEnumerable<Exposure> rows) {
        var e=new Exposure();
        foreach(var a in rows){e.Checks+=a.Checks;e.Stalls+=a.Stalls;e.Blocks+=a.Blocks;e.AffectedBlocks+=a.AffectedBlocks;}
        return e;
    }
}
public sealed class Pair {
    public Exposure With {get;set;}=new();
    public Exposure Without {get;set;}=new();
    public Pair Copy()=>new(){With=With.Copy(),Without=Without.Copy()};
}
public sealed class Context {
    public Exposure[] Sources {get;set;}=[new(),new(),new()];
    public Dictionary<string,Pair> Peers {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,int> Busy {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string,int> AtStall {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public int Responsive {get;set;}
    public int Starts {get;set;}
    public Context Copy()=>new(){Sources=Sources.Select(v=>v.Copy()).ToArray(),
        Peers=Peers.ToDictionary(p=>p.Key,p=>p.Value.Copy()),Busy=new(Busy),AtStall=new(AtStall),Responsive=Responsive,Starts=Starts};
}
public sealed class Day {
    public DateOnly Date {get;set;}
    public int Checks {get;set;}
    public int Stalls {get;set;}
    public int Light {get;set;}
    public double Memory {get;set;}
    public double LaunchTime {get;set;}
    public int Launches {get;set;}
    public double WaitSeconds {get;set;}
    public Dictionary<string,Context> Apps {get;set;}=new(StringComparer.OrdinalIgnoreCase);
    public Day Copy(){var d=(Day)MemberwiseClone();d.Apps=Apps.ToDictionary(p=>p.Key,p=>p.Value.Copy());return d;}
}
public record FixStudy(string App,int Power,DateTimeOffset Start,string Change,Exposure Before,Exposure After) {
    public FixStudy Copy()=>this with {Before=Before.Copy(),After=After.Copy()};
    public string Result() {
        if(Before.Checks<900||Before.Blocks<3)return "Insufficient baseline. Collect 15 minutes before starting a new test.";
        if(After.Checks<900||After.Blocks<3)return "Collecting follow-up checks";
        if(Before.Stalls+After.Stalls<5)return "Too few stalls for a reliable comparison";
        double old=Before.Rate(),current=After.Rate();
        bool lower=current<old;
        var busier=lower?Before:After;
        if(busier.AffectedBlocks<2||!Signals.Separated(Before,After))return "No clear difference yet";
        if(old==0)return "Stalls appeared after the change";
        return $"Stall rate appears {Math.Abs(current/old-1):P0} {(lower?"lower":"higher")}";
    }
}
public record Link(string App,string Other,int Incidents,int Total,double Usual);
public record Conflict(string App,string Other,Exposure With,Exposure Without);
public record Signature(string App,string Load,string Length,string Shape) {
    public static Signature From(Incident i) {
        var f=i.Snapshot;
        var names=new List<string>();
        if(f.Cpu>=80)names.Add("CPU");
        if(f.Memory>=90)names.Add("memory");
        if(f.Disk>=85)names.Add("disk");
        if(names.Count==0&&i.Replay!=null) {
            var likely=Explanation.For(i).Ranked.FirstOrDefault(x=>x.Confidence!="Limited");
            if(likely!=null)names.Add(likely.Resource=="CPU"?"CPU":likely.Resource.ToLowerInvariant());
        }
        string shape=i.Replay==null?"snapshot":"limited context";
        if(i.Replay is {} trace&&names.Count!=0) {
            bool Busy(Frame x)=>names.Contains("CPU")&&x.Cpu>=Math.Max(35,f.Cpu-20)||
                names.Contains("memory")&&x.Memory>=Math.Max(85,f.Memory-5)||
                names.Contains("disk")&&x.Disk>=Math.Max(40,(f.Disk??100)-25);
            var prior=trace.Samples.Where(x=>x.At<trace.First&&x.State==Response.Ready).TakeLast(8).ToList();
            var during=trace.Samples.Where(x=>x.At>=trace.First&&x.At<=trace.Last).ToList();
            if(prior.Count>=4&&during.Count>=2)shape=prior.Count(Busy)*2>=prior.Count?"already high":
                during.Count(Busy)*2>during.Count?"sustained rise":"brief spike";
        }
        return new(f.App,names.Count>0?string.Join(" + ",names):f.Disk==null?"disk unknown":"no clear pressure",
            i.Seconds<5?"under 5 s":i.Seconds<15?"5–15 s":"15 s or longer",shape);
    }
}
public static class Signals {
    // Conditional on total onsets and the ratio of observation times.
    // This is an evidence filter, not proof of independence or causation.
    public static bool Separated(Exposure a,Exposure b) {
        if(a.Checks<=0||b.Checks<=0)return false;
        double fraction=a.Checks/(double)(a.Checks+b.Checks),n=a.Stalls+b.Stalls;
        if(n<=120) {
            // For sparse records use both binomial tails rather than a normal approximation.
            double lower=0,upper=0,choose=1;
            for(int i=0;i<=n;i++) {
                double mass=choose*Math.Pow(fraction,i)*Math.Pow(1-fraction,n-i);
                if(i<=a.Stalls)lower+=mass;
                if(i>=a.Stalls)upper+=mass;
                choose*=(n-i)/(i+1);
            }
            return Math.Min(lower,upper)<.025;
        }
        return Math.Abs(a.Stalls-n*fraction)>1.96*Math.Sqrt(n*fraction*(1-fraction));
    }
    public static string Power(int n)=>n==1?"AC power":n==2?"Battery":"Power unknown";
}
public partial class History {
    public List<Day> Days {get;set;}=[];
    public FixStudy? Fix {get;set;}
    public bool Shortcut {get;set;}=true;
    public Checkpoint? LastSeen {get;set;}
    public Checkpoint? PreviousBoot {get;set;}
    public IEnumerable<IGrouping<Signature,Incident>> Families()=>Events
        .Where(i=>!i.Manual&&i.Snapshot.App!="Unavailable").OrderByDescending(i=>i.Snapshot.At)
        .GroupBy(i=>i.Key??Signature.From(i)).Where(g=>g.Count()>1).OrderByDescending(g=>g.Count());
    IEnumerable<IGrouping<string,Context>> Groups()=>Days.SelectMany(d=>d.Apps)
        .GroupBy(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase);
    public IEnumerable<Link> Patterns() {
        foreach(var app in Groups()) {
            int starts=app.Sum(x=>x.Starts),normal=app.Sum(x=>x.Responsive);
            if(starts<3||normal<120)continue;
            foreach(var other in app.SelectMany(x=>x.AtStall.Keys).Distinct(StringComparer.OrdinalIgnoreCase)) {
                int hits=app.Sum(x=>x.AtStall.GetValueOrDefault(other));
                double usual=app.Sum(x=>x.Busy.GetValueOrDefault(other))/(double)normal;
                if(hits>=3&&hits/(double)starts>=Math.Max(.5,usual+.25)&&hits/(double)starts>=2*usual)
                    yield return new(app.Key,other,hits,starts,usual);
            }
        }
    }
    public IEnumerable<Conflict> Conflicts() {
        foreach(var app in Groups())
        foreach(var other in app.SelectMany(x=>x.Peers).GroupBy(p=>p.Key,p=>p.Value,StringComparer.OrdinalIgnoreCase)) {
            var with=Exposure.Sum(other.Select(o=>o.With));
            var without=Exposure.Sum(other.Select(o=>o.Without));
            if(Math.Min(with.Checks,without.Checks)>=300&&with.Stalls>=4&&with.AffectedBlocks>=2&&
                with.Rate()>=2*without.Rate()&&Signals.Separated(with,without))
                yield return new(app.Key,other.Key,with,without);
        }
    }
    public Exposure Baseline(string app,int source)=>Exposure.Sum(Days.Where(d=>d.Apps.ContainsKey(app)).Select(d=>d.Apps[app].Sources[source]));
    public void PruneLearning(DateTimeOffset now) {
        var day=DateOnly.FromDateTime(now.LocalDateTime);
        Days.RemoveAll(d=>d.Date<day.AddDays(-29));
        foreach(var d in Days)if(d.Date<day.AddDays(-6))d.Apps.Clear();
        if(Fix?.Start<now.AddDays(-7))Fix=null;
        if(LastSeen?.At<now.AddDays(-7))LastSeen=null;
        if(PreviousBoot?.At<now.AddDays(-7))PreviousBoot=null;
    }
    public void ValidateLearning() {
        if(Days==null||Days.Any(d=>d?.Apps==null||d.Apps.Values.Any(a=>a?.Sources?.Length!=3||a.Sources.Any(v=>v==null)||
            a.Busy==null||a.AtStall==null||a.Peers==null||a.Peers.Values.Any(p=>p?.With==null||p.Without==null)))||
            Fix is {} study&&(study.Before==null||study.After==null||study.App==null||study.Power is <0 or >2)||
            Events.Any(i=>i.Snapshot.App==null||i.Snapshot.Power is <0 or >2||i.Replay?.Samples.Length==0))throw new InvalidDataException();
    }
}

public sealed partial class Engine {
    readonly HashSet<string> familiar=new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> running=new(StringComparer.OrdinalIgnoreCase);
    Day? today;
    void LearnContext(Frame f,bool onset) {
        if(f.State==Response.Unknown)return;
        var date=DateOnly.FromDateTime(f.At.LocalDateTime);
        if(today?.Date!=date) {
            Data.PruneLearning(f.At);
            today=Data.Days.FirstOrDefault(d=>d.Date==date);
            if(today==null)Data.Days.Add(today=new(){Date=date});
            familiar.Clear();
            foreach(var day in Data.Days.AsEnumerable().Reverse())
                foreach(var name in day.Apps.Keys)if(familiar.Count<32)familiar.Add(name);
        }
        today.Checks++;
        if(onset)today.Stalls++;
        if(f.State==Response.Ready&&f.Cpu<10){today.Memory+=f.Memory;today.Light++;}
        if(f.Startup is double time){today.Launches++;today.LaunchTime+=time;}
        if(string.IsNullOrWhiteSpace(f.App)||f.App=="Unavailable")return;
        if(!today.Apps.TryGetValue(f.App,out var a)) {
            if(today.Apps.Count>=128)return;
            today.Apps[f.App]=a=new();
        }
        if(familiar.Count<32)familiar.Add(f.App);
        a.Sources[f.Power].Add(f.At,onset);
        if(Data.Fix is {} fix&&f.At>=fix.Start&&f.At<fix.Start.AddDays(7)&&fix.Power==f.Power&&
            string.Equals(f.App,fix.App,StringComparison.OrdinalIgnoreCase))fix.After.Add(f.At,onset);
        if(onset||f.State==Response.Ready) {
            var table=onset?a.AtStall:a.Busy;
            if(onset)a.Starts++;else a.Responsive++;
            foreach(var p in f.Top) {
                if(p.Cpu<2&&p.Io<1||string.Equals(p.Name,f.App,StringComparison.OrdinalIgnoreCase))continue;
                if(table.Count<64||table.ContainsKey(p.Name))table[p.Name]=table.GetValueOrDefault(p.Name)+1;
            }
        }
        if(f.Running==null)return;
        running.Clear();
        foreach(var name in f.Running)if(familiar.Contains(name))running.Add(name);
        foreach(var name in familiar) {
            if(string.Equals(name,f.App,StringComparison.OrdinalIgnoreCase))continue;
            bool present=running.Contains(name);
            if(!a.Peers.TryGetValue(name,out var pair)) {
                if(!present||a.Peers.Count>=24)continue;
                a.Peers[name]=pair=new();
            }
            (present?pair.With:pair.Without).Add(f.At,onset);
        }
    }
}
