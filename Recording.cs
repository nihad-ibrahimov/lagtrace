namespace LagTrace;

// Retain only the two most relevant processes per second. The peak frame keeps its full list.
public record Trace(DateTimeOffset First,DateTimeOffset Last,Frame[] Samples,Profile Normal) {
    // A long recording can omit the peak from its middle. Keep analysis, export
    // and playback consistent by including the independently retained snapshot.
    public Frame[] WithPeak(Frame peak)=>Samples.Any(f=>f.At==peak.At)?Samples:
        Samples.Append(peak).OrderBy(f=>f.At).ToArray();
}
public record Profile(int Count,double? Cpu,double? Memory,double? Disk) {
    public static Profile Empty=>new(0,null,null,null);
}
public sealed class Usage {
    public int Checks {get;set;}
    public int Stalls {get;set;}
    public double Wait {get;set;}
    public double? Rate=>Checks>=60?3600d*Stalls/Checks:null;
    public Usage Copy()=>(Usage)MemberwiseClone();
}
public sealed class Hour {
    public DateTimeOffset Start {get;set;}
    public Dictionary<string,Usage> Apps {get;set;}=new();
    // 21 bins per counter. Each foreground check contributes at most one count.
    public int[] Counts {get;set;}=new int[63];
    public Hour Copy()=>new(){Start=Start,Counts=(int[])Counts.Clone(),
        Apps=Apps.ToDictionary(p=>p.Key,p=>p.Value.Copy())};
    public void Learn(Frame f) {
        int Index(double v)=>Math.Clamp((int)Math.Round(v/5),0,20);
        Counts[Index(f.Cpu)]++; Counts[21+Index(f.Memory)]++;
        if(f.Disk is double disk)Counts[42+Index(disk)]++;
    }
}

public partial class History {
    public List<Hour> Hours {get;set;}=[];
    public Inventory? Inventory {get;set;}
    public bool TrackChanges {get;set;}=true;
    public List<SoftwareChange> Changes {get;set;}=[];

    void ValidateDetails() {
        if(Hours==null||Changes==null||Hours.Any(h=>h?.Counts?.Length!=63||h.Apps==null||
           h.Apps.Any(p=>p.Value==null)||h.Counts.Any(v=>v<0||v>10000))||
           Changes.Any(c=>c?.Product==null)||Inventory!=null&&Inventory.Versions==null||
           Events.Any(e=>e.Replay is Trace t&&(t.Normal==null||t.Samples==null||
               t.Samples.Any(f=>f?.App==null||f.Top==null||f.Top.Any(a=>a?.Name==null)))))
            throw new InvalidDataException();
    }
    void PruneDetails(DateTimeOffset start) {
        Hours.RemoveAll(h=>h.Start.AddHours(1)<=start);
        Changes.RemoveAll(c=>c.Detected<start);
        if(Inventory?.At<start)Inventory=null;
        if(Changes.Count>100)Changes.RemoveRange(0,Changes.Count-100);
        int traces=0,marks=0;
        for(int i=Events.Count-1;i>=0;i--)
            if(Events[i].Replay!=null&&(Events[i].Marked?++marks>12:++traces>50))
                Events[i]=Events[i] with {Replay=null};
    }
    public Profile Fingerprint() {
        Span<int> histogram=stackalloc int[63];
        histogram.Clear();
        foreach(var hour in Hours)
            for(int i=0;i<histogram.Length;i++)histogram[i]+=hour.Counts[i];
        static (int n,double? p90) Limit(ReadOnlySpan<int> bins) {
            int total=0,sum=0;
            foreach(int x in bins)total+=x;
            if(total<60)return (total,null);
            for(int i=0;i<21;i++) {
                sum+=bins[i];
                if(sum>=total*.9)return(total,i*5);
            }
            return(total,null);
        }
        var cpu=Limit(histogram[..21]);
        return new(cpu.n,cpu.p90,Limit(histogram[21..42]).p90,Limit(histogram[42..]).p90);
    }
    public Dictionary<string,Usage> Reliability() {
        var result=new Dictionary<string,Usage>(StringComparer.OrdinalIgnoreCase);
        foreach(var hour in Hours)foreach(var (name,usage) in hour.Apps) {
            if(!result.TryGetValue(name,out var total))result[name]=total=new();
            total.Checks+=usage.Checks;total.Wait+=usage.Wait;total.Stalls+=usage.Stalls;
        }
        return result;
    }
    public double Lost(DateTimeOffset now,bool today) {
        var local=now.ToLocalTime();
        return Buckets.Where(b=>b.At<=now && b.At>=now.AddDays(-7)&&
            (!today||b.At.ToLocalTime().Date==local.Date)).Sum(b=>b.Wait);
    }
}

public sealed partial class Engine {
    Usage? waitApp;
    DateTimeOffset firstMiss;
    DateTimeOffset? sessionStart;
    readonly List<Incident> pending=[];
    public bool ReplayCompleted {get;private set;}

    Usage? Observe(Frame f) {
        if(f.State==Response.Unknown)return null;
        var hour=Data.Hours.LastOrDefault();
        if(hour==null||f.At<hour.Start||f.At>=hour.Start.AddHours(1)) {
            hour=new(){Start=new DateTimeOffset(f.At.UtcTicks/TimeSpan.TicksPerHour*TimeSpan.TicksPerHour,TimeSpan.Zero)};
            Data.Hours.Add(hour);
        }
        if(f.State==Response.Ready)hour.Learn(f);
        if(f.App=="Unavailable"||string.IsNullOrWhiteSpace(f.App))return null;
        if(!hour.Apps.TryGetValue(f.App,out var app))hour.Apps[f.App]=app=new();
        app.Checks++;return app;
    }

    static Frame Compact(Frame f) {
        var cpu=f.Top.MaxBy(a=>a.Cpu);
        var io=f.Top.MaxBy(a=>a.Io);
        return f with {Pid=0,Window=0,Startup=null,Top=cpu==null?[]:io==null||cpu==io?[cpu]:[cpu,io]};
    }
    Trace Capture(Frame f,Trace? old) {
        if(old==null) {
            var samples=Frames.Where(s=>s.At>=sessionStart&&s.At>=firstMiss.AddSeconds(-15.1)).Select(Compact).ToArray();
            return new(firstMiss,f.At,samples,Data.Fingerprint());
        }
        // Bound very long stalls. Keep the onset and tail and leave the gap visible.
        Frame[] points=old.Samples;
        if(points.Length>=46)points=[..points.Take(25),..points.TakeLast(19)];
        return old with {Last=f.At,Samples=[..points,Compact(f)]};
    }
    void AppendRecovery(Frame f) {
        for(int j=pending.Count-1;j>=0;j--) {
            var entry=pending[j];
            int index=Data.Events.LastIndexOf(entry);
            var trace=entry.Replay!;
            if(index<0){pending.RemoveAt(j);continue;}
            if(f.At<=trace.Last)continue;
            int count=trace.Samples.Count(x=>x.At>trace.Last);
            if((f.At-trace.Last).TotalSeconds<=11.5 && count<10) {
                trace=trace with {Samples=[..trace.Samples,Compact(f)]};
                pending[j]=Data.Events[index]=entry with {Replay=trace};
                count++;
            }
            if(count>=10||(f.At-trace.Last).TotalSeconds>11.5) {
                ReplayCompleted=true;pending.RemoveAt(j);
            }
        }
    }
}
