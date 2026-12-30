namespace LagTrace;

internal enum AppMetric { Cpu, Io, Memory }
internal sealed record AppSurge(int Second,string App,AppMetric Metric,double Before,double Value);
internal sealed record HostLoad(int Second,double Memory,double? Disk);
internal sealed record HitchActivity(int HitchSeconds,int MatchedSeconds,int[] Covered,AppSurge[] Signals) {
    internal const int DetailLimit=120;
    public HostLoad[] Context {get;init;}=[];
    internal bool Valid(GameReport r) {
        if(Covered==null||Signals==null||Covered.Length>r.Points.Length||
           Signals.Length>DetailLimit*3||MatchedSeconds<0||MatchedSeconds>Covered.Length||
           HitchSeconds!=r.Points.Count(p=>p.Hitches>0))return false;
        var covered=new HashSet<int>();
        foreach(int at in Covered)if(at<0||at>=r.Points.Length||r.Points[at].Hitches==0||!covered.Add(at))return false;
        if(Context==null||Context.Length>DetailLimit||Context.Any(h=>h==null||!covered.Contains(h.Second)||
            !(h.Memory is >=0 and <=100)||!(h.Disk is null or >=0 and <=100)))return false;
        return Signals.All(s=>s is {App.Length:>0 and <=80,Before:>=0 and <1e9,Value:>=0 and <1e9}&&
            s.Value>s.Before&&Enum.IsDefined(s.Metric)&&covered.Contains(s.Second));
    }
}

// The sampler writes one aggregate per executable name per interval.
// A different set of contributing processes resets that app's baseline.
internal sealed class GameActivity(int gamePid,long start) {
    const int Window=5;
    readonly record struct Usage(long Identity,int Count,double Cpu,double? Io,double? Ram);
    readonly Dictionary<string,Usage> apps=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,Trail> history=new(StringComparer.OrdinalIgnoreCase);
    readonly List<string> expired=[];
    readonly List<AppSurge> candidates=[];
    readonly HashSet<int> measured=[];
    readonly Dictionary<int,HostLoad> host=[];
    readonly Dictionary<int,AppSurge[]> spikes=[];
    readonly object gate=new();
    string? gameName;
    int last=-1;
    sealed class Trail {
        readonly Usage[] recent=new Usage[Window];
        int size,index;
        public void Add(int second,string name,Usage now,List<AppSurge> found) {
            var prior=recent[(index+Window-1)%Window];
            if(size!=0&&(prior.Identity!=now.Identity||prior.Count!=now.Count))size=index=0;
            if(size==Window) {
                double cpu=0;
                double? io=0;
                foreach(var sample in recent){cpu+=sample.Cpu;io+=sample.Io;}
                cpu/=Window;io/=Window;
                void Emit(AppMetric m,double before,double current) {
                    found.Add(new(second,name.Length>80?name[..79]+"…":name,m,Math.Round(before,2),Math.Round(current,2)));
                }
                if(now.Cpu>=cpu+5&&now.Cpu>=cpu*1.5)Emit(AppMetric.Cpu,cpu,now.Cpu);
                if(io is double rate&&now.Io is double flow&&flow>=rate+10&&flow>=rate*2)Emit(AppMetric.Io,rate,flow);
                if(prior.Ram is double old&&now.Ram is double mb&&mb>=old+64)Emit(AppMetric.Memory,old,mb);
            }
            recent[index]=now;index=(index+1)%Window;size=Math.Min(size+1,Window);
        }
        public bool Ready=>size==Window;
    }

    public void Begin()=>apps.Clear();
    public void Add(int pid,long created,string name,double cpu,double? io,double? workingSet) {
        if(pid==gamePid)gameName=name;
        if(string.IsNullOrWhiteSpace(name)||name.StartsWith("LagTrace",StringComparison.OrdinalIgnoreCase)||
           name.Equals("PresentMon",StringComparison.OrdinalIgnoreCase)||name.Equals("System",StringComparison.OrdinalIgnoreCase))return;
        var id=HashCode.Combine(pid,created);
        if(!apps.TryGetValue(name,out var prior))apps[name]=new(id,1,cpu,io,workingSet);
        else apps[name]=new(prior.Identity^id,prior.Count+1,Math.Min(100,prior.Cpu+cpu),prior.Io+io,prior.Ram+workingSet);
    }
    public int Bin(long from,long to) {
        if(from<start||to<=from)return -1;
        double seconds=(to-from)/(double)Stopwatch.Frequency;
        return seconds is <.5 or >1.5 ? -1 : (int)((from-start+(to-from)/2)/Stopwatch.Frequency);
    }
    public void End(int second,string foreground,double? memory=null,double? disk=null) {
        if(second<0||second>=GameData.MatchLimit||gameName==null){history.Clear();return;}
        if(second==last)return;
        if(second!=last+1)history.Clear();
        last=second;
        apps.Remove(gameName);
        apps.Remove(foreground);
        expired.Clear();
        foreach(string name in history.Keys)if(!apps.ContainsKey(name))expired.Add(name);
        foreach(string name in expired)history.Remove(name);
        candidates.Clear();
        bool ready=false;
        foreach(var (name,sample) in apps) {
            if(!history.TryGetValue(name,out var trail))history[name]=trail=new();
            bool hadBaseline=trail.Ready;
            trail.Add(second,name,sample,candidates);
            ready|=hadBaseline&&trail.Ready;
        }
        if(!ready)return;
        lock(gate) {
            measured.Add(second);
            // Keep the largest increase per metric, avoiding an unbounded process log.
            if(candidates.Count>0) {
                spikes[second]=candidates.GroupBy(s=>s.Metric).Select(g=>g.MaxBy(s=>s.Value-s.Before)!).ToArray();
                if(memory.HasValue)host[second]=new(second,memory.Value,disk);
            }
        }
    }
    public GameReport Attach(GameReport report) {
        if(report.Hitches==0)return report;
        lock(gate) {
            var hitches=report.Points.Where(p=>p.Hitches>0).ToArray();
            var covered=hitches.Where(p=>measured.Contains(p.Second)).Select(p=>p.Second).ToArray();
            var matches=hitches.Where(p=>spikes.ContainsKey(p.Second)).OrderByDescending(p=>p.Peak).ToArray();
            var signals=matches.Take(HitchActivity.DetailLimit).SelectMany(p=>spikes[p.Second]).ToArray();
            var loads=matches.Take(HitchActivity.DetailLimit).Where(p=>host.ContainsKey(p.Second)).Select(p=>host[p.Second]).ToArray();
            return report with {Background=new(hitches.Length,matches.Length,covered,signals){Context=loads}};
        }
    }
}
