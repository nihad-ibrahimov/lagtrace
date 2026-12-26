namespace LagTrace;

// DPC and interrupt counters measure CPU time, not per-driver ISR latency.
public record Latency(double? DiskMs,double? Dpc,double? Interrupt,double? Queue,double? Reads);
public record Foot(string App,double MiB,long Start,int Count);
public record Growth(string App,double First,double Last,double Minutes,int Steps,bool Suspicious);
public record Waste(string App,double Cpu,int Checks);
public record Warning(string App,string Signal,int Repeats,int Eligible,DateTimeOffset At);
public static class Detector {
    public static IEnumerable<Finding> Hidden(Frame[] before,Frame[] during,Frame[] after) {
        var definitions=new (string Name,Func<Latency,double?> Read,double Limit,string Unit,string Action)[]{
            ("Disk latency",d=>d.DiskMs,35," ms","Check for backups, heavy transfers or disk retry events."),
            ("DPC activity",d=>d.Dpc,6,"%","Check recent device or driver changes. This counter cannot identify a driver."),
            ("Interrupt activity",d=>d.Interrupt,5,"%","Review device events and compare with nonessential peripherals disconnected."),
            ("CPU queue",d=>d.Queue,Math.Max(4,Environment.ProcessorCount), " queued","Check for competing CPU jobs or a busy single core."),
            ("Paging reads",d=>d.Reads,80,"/s","Compare with fewer apps open. File-backed reads can also cause this activity.")
        };
        foreach(var (name,read,limit,unit,action) in definitions) {
            double[] Values(Frame[] set)=>set.Where(f=>f.Delays!=null).Select(f=>read(f.Delays!)).OfType<double>().ToArray();
            var values=Values(during);
            if(values.Length==0||values.Max()<limit)continue;
            var old=Values(before).Order().ToArray();
            var recent=Values(after).Take(5).ToArray();
            double? prior=old.Length>=4?old[old.Length/2]:null;
            double? recovery=recent.Length>=2?recent.Average():null;
            int hits=values.Count(n=>n>=limit);
            bool sustained=hits>=2&&hits*2>=values.Length;
            bool elevated=prior.HasValue&&prior<limit*.7&&values.Max()>=prior*2;
            bool resolved=recovery<limit*.75;
            int score=!sustained||!elevated?1:resolved?6:4;
            string evidence=$"{name} peaked at {values.Max():0.#}{unit}. {hits} of {values.Length} checks were high.";
            if(prior.HasValue)evidence+=$" Median before {prior:0.#}{unit}.";
            if(recovery.HasValue)evidence+=$" Mean after {recovery:0.#}{unit}.";
            if(prior>=limit*.7)evidence+=" Already elevated before the stall.";
            yield return new(name,score==6?"Strong":score==4?"Moderate":"Limited",evidence,"",action,score,null,values.Max(),null,evidence);
        }
    }
    public static Warning? Predict(History data,IReadOnlyList<Frame> frames) {
        if(frames.Count<5)return null;
        var live=frames[^1];
        if(live.State!=Response.Ready||live.App=="Unavailable"||(live.At-frames[^5].At).TotalSeconds>6)return null;
        bool Risk(Frame f,int k)=>k switch {
            0=>f.Cpu>=70,1=>f.Memory>=88,2=>f.Disk>=75,3=>f.Delays?.DiskMs>=30,_=>f.Delays?.Dpc>=5
        };
        for(int k=0;k<5;k++) {
            if(!Risk(live,k)||frames.TakeLast(5).Count(f=>f.App==live.App&&f.State==Response.Ready&&Risk(f,k))<4)continue;
            int eligible=0,hits=0,controls=0,common=0;
            foreach(var i in data.Events) {
                if(i.Manual||i.Replay is not {} t||i.Snapshot.App!=live.App)continue;
                var pre=t.Samples.Where(f=>f.App==live.App&&f.State==Response.Ready&&f.At<t.First).ToArray();
                if(pre.Length<10||(t.First-pre[^5].At).TotalSeconds>6.5)continue;
                eligible++;
                if(pre.TakeLast(5).Count(f=>Risk(f,k))>=4)hits++;
                controls+=pre.Length-5;common+=pre.SkipLast(5).Count(f=>Risk(f,k));
            }
            if(hits<3||hits<eligible*.7||common>controls*.25)continue;
            var control=frames.Where(f=>f.App==live.App&&f.State==Response.Ready&&(live.At-f.At).TotalSeconds>10).ToList();
            if(control.Count<30||control.Count(f=>Risk(f,k))>control.Count*.25)continue;
            return new(live.App,new[]{"CPU load","Memory use","Disk activity","Disk latency","DPC activity"}[k],hits,eligible,live.At);
        }
        return null;
    }
}

internal sealed class FootSeries {
    public long Start;
    public int Count;
    public readonly Queue<(DateTimeOffset At,double Value)> Samples=new();
    public void Observe(DateTimeOffset at,Foot info) {
        if(Start!=info.Start||Count!=info.Count||Samples.Count>0&&(at-Samples.Last().At).TotalSeconds is >80 or <=0)Samples.Clear();
        Start=info.Start;Count=info.Count;
        Samples.Enqueue((at,info.MiB));
        while(Samples.Count>361)Samples.Dequeue();
    }
    public Growth? Analyze(string app) {
        if(Samples.Count<2)return null;
        var points=Samples.ToArray();
        int n=points.Length;
        double minutes=(points[^1].At-points[0].At).TotalMinutes;
        int block=Math.Clamp(n/6,1,10);
        double Median(int start)=>points.Skip(start).Take(block).Select(x=>x.Value).Order().ElementAt(block/2);
        double first=Median(0),last=Median(n-block);
        var levels=Enumerable.Range(0,n/block).Select(i=>Median(i*block)).ToArray();
        int rising=0;double release=0;
        for(int i=1;i<levels.Length;i++){
            if(levels[i]>levels[i-1]+.5)rising++;
            release=Math.Max(release,levels[i-1]-levels[i]);
        }
        bool suspect=minutes>=15&&n>=30&&last-first>=Math.Max(100,first*.25)&&
            rising>=(levels.Length-1)*.75&&release<(last-first)*.15;
        return new(app,first,last,minutes,rising,suspect);
    }
}
internal sealed class BackgroundUse {
    public int Checks;
    public double Sum;
    public DateTimeOffset At;
}
public sealed partial class Engine {
    readonly Dictionary<string,FootSeries> series=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,BackgroundUse> work=new(StringComparer.OrdinalIgnoreCase);
    DateTimeOffset nextForecast,lastAlert,lastObservation;
    public Warning? Risk {get;private set;}
    public bool NotifyRisk {get;private set;}
    public IEnumerable<Growth> GrowthList()=>series.Select(p=>p.Value.Analyze(p.Key)).OfType<Growth>()
        .OrderByDescending(g=>g.Suspicious).ThenByDescending(g=>g.Last-g.First);
    public (string App,double MiB)? LargestMemory()=>series.Count==0?null:
        series.Select(x=>(App:x.Key,MiB:x.Value.Samples.Last().Value)).MaxBy(x=>x.MiB);
    public IEnumerable<Waste> WasteList()=>work.Where(p=>p.Value.Checks>=600&&p.Value.Sum/p.Value.Checks>=3)
        .Select(p=>new Waste(p.Key,p.Value.Sum/p.Value.Checks,p.Value.Checks)).OrderByDescending(x=>x.Cpu);
    void ClearTools() {
        Data.Boots.Clear();Data.Lab=null;Data.Weekly=null;
        ResetSessionTools();lastAlert=default;
    }
    void ResetSessionTools() {
        series.Clear();work.Clear();lastObservation=nextForecast=default;Risk=null;NotifyRisk=false;
    }
    void ObserveTools(Frame f,bool onset) {
        if((f.At-lastObservation).TotalSeconds is >2.5 or <0)ResetSessionTools();
        lastObservation=f.At;
        if(f.Footprints is {} sizes) {
            foreach(var s in sizes) {
                if(s.MiB<20||s.App=="LagTrace")continue;
                if(!series.TryGetValue(s.App,out var row)){
                    if(series.Count>=160)continue;
                    series[s.App]=row=new();
                }
                row.Observe(f.At,s);
            }
            foreach(var key in series.Where(x=>x.Value.Samples.Last().At!=f.At).Select(x=>x.Key).ToList())series.Remove(key);
        }
        if(f.State!=Response.Unknown) {
            work.Remove(f.App);
            foreach(var p in f.Top) {
                if(p.Cpu<.1||p.Name==f.App||p.Name=="LagTrace")continue;
                if(!work.TryGetValue(p.Name,out var x)){
                    if(work.Count>=64)continue;
                    work[p.Name]=x=new();
                }
                if((f.At-x.At).TotalSeconds>65){x.Checks=0;x.Sum=0;}
                x.At=f.At;x.Sum+=p.Cpu;
            }
            foreach(var entry in work.Values)entry.Checks++;
            if(f.At.Second%30==0)
                foreach(var key in work.Where(x=>(f.At-x.Value.At).TotalSeconds>65).Select(x=>x.Key).ToArray())work.Remove(key);
        }
        Data.RecordBoot(f,Hardware.Boot);
        Data.Lab?.Add(f,onset);
        NotifyRisk=false;
        if(f.At>=nextForecast) {
            nextForecast=f.At.AddSeconds(5);
            Risk=Detector.Predict(Data,Frames);
            if(Risk!=null&&Data.EarlyAlerts&&(f.At-lastAlert).TotalMinutes>=30) {
                lastAlert=f.At;NotifyRisk=true;
            }
        }
    }
}
