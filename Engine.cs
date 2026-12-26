using System.Text.Json;
namespace LagTrace;

public record Insight(string Title, string Explanation, int SignalCount=0);
public record Incident(Frame Snapshot, double Seconds, Insight Note, bool Manual) {
    public Trace? Replay {get;init;}
    public Signature? Key {get;init;}
    public bool Marked {get;init;}
}
public record Launch(DateTimeOffset At, string App, double Seconds);
public class Bucket {
    public Bucket Copy()=>(Bucket)MemberwiseClone();
    public DateTimeOffset At {get;set;}
    public int Count {get;set;}
    public int Checked {get;set;}
    public double Cpu {get;set;}
    public double Memory {get;set;}
    public double Wait {get;set;}
    public int Stalls {get;set;}
}
public record Summary(int Samples,int Checked,int Stalls,double Seconds,double Cpu,double Memory) {
    public static Summary Of(IEnumerable<Bucket> data) {
        var b=data.ToList();
        int n=b.Sum(x=>x.Count);
        return new(n,b.Sum(x=>x.Checked),b.Sum(x=>x.Stalls),b.Sum(x=>x.Wait),
            b.Sum(x=>x.Cpu)/Math.Max(1,n), b.Sum(x=>x.Memory)/Math.Max(1,n));
    }
}
public partial class History {
    public bool DesktopAlerts {get;set;}=true;
    public List<Bucket> Buckets {get;set;}=[];
    public List<Launch> Launches {get;set;}=[];
    public List<Incident> Events {get;set;}=[];
    public DateTimeOffset? Mark {get;set;}
    public string Label {get;set;}="";
    public void Prune(DateTimeOffset now) {
        var start=now.AddDays(-7);
        Buckets.RemoveAll(x=>x.At<start);
        Launches.RemoveAll(x=>x.At<start);
        Events.RemoveAll(x=>x.Snapshot.At<start);
        if(Mark<start){Mark=null;Label="";}
        if(Events.Count>300)Events.RemoveRange(0,Events.Count-300);
        if(Launches.Count>3000)Launches.RemoveRange(0,Launches.Count-3000);
        PruneDetails(start);
        PruneLearning(now);
        PruneTools(now);
    }
    public static History Read(string file) {
        if(!File.Exists(file))return new();
        var data=JsonSerializer.Deserialize<History>(File.ReadAllText(file));
        if(data?.Buckets==null || data.Events==null || data.Launches==null ||
            data.Buckets.Any(b=>b==null) || data.Launches.Any(l=>l?.App==null) ||
            data.Events.Any(e=>e?.Snapshot?.Top==null || e.Note==null || e.Snapshot.Top.Any(a=>a?.Name==null)))throw new InvalidDataException();
        data.ValidateDetails();
        data.ValidateLearning();
        data.ValidateTools();
        data.Prune(DateTimeOffset.UtcNow);
        return data;
    }
    // Event and launch records are immutable after capture. Aggregates are still evolving.
    internal History Snapshot()=>new() {
        Buckets=Buckets.ConvertAll(b=>b.Copy()),Events=[..Events],Launches=[..Launches],Mark=Mark,Label=Label,DesktopAlerts=DesktopAlerts,
        Hours=Hours.ConvertAll(h=>h.Copy()),Inventory=Inventory,Changes=[..Changes],TrackChanges=TrackChanges,
        Days=Days.ConvertAll(d=>d.Copy()),Fix=Fix?.Copy(),LastSeen=LastSeen,PreviousBoot=PreviousBoot,Shortcut=Shortcut,
        Lab=Lab?.Copy(),Boots=Boots.Select(b=>b.Copy()).ToList(),EarlyAlerts=EarlyAlerts,Weekly=Weekly
    };
    public void Write(string file) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using(var stream=File.Create(file+".tmp"))JsonSerializer.Serialize(stream,this);
        File.Move(file+".tmp",file,true);
    }
}

// Robust rolling baselines are fitted only on earlier samples. A spike is evidence of overlap, never proof of cause.
public static class Diagnostics {
    public static bool Spike(IEnumerable<double> values,double current,double floor) {
        var x=values.Order().ToArray();
        if(x.Length<20) return false;
        double median=x[x.Length/2];
        var dev=x.Select(v=>Math.Abs(v-median)).Order().ToArray();
        return current-median>Math.Max(floor,4*1.4826*dev[dev.Length/2]);
    }
    public static Insight Explain(Frame f,IEnumerable<Frame> past) {
        var baseline=past.Where(x=>x.At<f.At && x.At>f.At.AddMinutes(-5) && x.State!=Response.Timeout).ToArray();
        var cpu=f.Top.MaxBy(x=>x.Cpu);
        var io=f.Top.MaxBy(x=>x.Io);
        bool stalled=f.State==Response.Timeout;
        bool highCpu=f.Cpu>=88 || f.Cpu>=35 && Spike(baseline.Select(x=>x.Cpu),f.Cpu,22);
        bool highMemory=f.Memory>=93;
        bool highDisk=f.Disk>=90 || f.Disk>=42 && Spike(baseline.Where(x=>x.Disk!=null).Select(x=>x.Disk!.Value),f.Disk.Value,30);
        int signals=(highCpu?1:0)+(highMemory?1:0)+(highDisk?1:0);
        string title,reason;
        if(signals>1) {
            var names=new List<string>();
            var levels=new List<string>();
            if(highCpu){names.Add("CPU");levels.Add($"CPU {f.Cpu:0.#}%");}
            if(highMemory){names.Add("memory");levels.Add($"Memory {f.Memory:0.#}%");}
            if(highDisk){names.Add("disk");levels.Add($"Disk {f.Disk:0.#}%");}
            title="High "+string.Join(" + ",names)+" usage";
            reason=string.Join("   ·   ",levels)+". "+(highCpu&&cpu?.Cpu>3
                ?$"{cpu.Name} used {cpu.Cpu:0.#}% CPU. Check whether the spikes repeat together."
                :"Check memory use and running file transfers in Task Manager.");
        } else if(highMemory) {
            title="Memory is nearly full";
            reason=$"{f.Memory:0}% of physical memory is in use. Check memory use in Task Manager before opening another large app.";
        } else if(highDisk){
            title="Disk activity is high";
            reason=$"The disk counter reached {f.Disk:0}% busy time. "+(io?.Io>1?$"{io.Name} also moved {io.Io:0.#} MiB/s. Process I/O can include network traffic.":"Check for a running update or file transfer.");
        } else if(highCpu) {
            title="CPU usage jumped";
            reason=$"CPU usage reached {f.Cpu:0}%. "+(cpu?.Cpu>=3?$"{cpu.Name} used {cpu.Cpu:0.#}% of the machine. Check whether the spike repeats.":"No clear process stands out.");
        } else if(stalled) {
            title="The window stopped responding";
            reason=$"{f.App} missed the response check. The counters show no clear bottleneck. This could be local to the app.";
        } else if(f.State==Response.Unknown) {
            title="Limited visibility";
            reason="Windows did not confirm a response for the active window. This sample is excluded from stall estimates.";
        } else {
            title=baseline.Length<20?"Learning your usual activity":"No clear slowdown";
            reason=baseline.Length<20?"The first 20 samples build a local baseline. You can save a moment at any time.":"The active window responded. No unusual CPU, memory or disk pressure stands out in this sample.";
        }
        if(stalled&&!title.StartsWith("The window"))reason="The window timed out at the same time. "+reason;
        return new(title,reason,signals);
    }
}

public sealed partial class Engine(History history)
{
    public History Data {get;}=history;
    public List<Frame> Frames {get;}=[];
    int misses;
    Frame? last,peak;
    Insight? peakNote;
    double duration;
    Bucket? bucket,waitBucket;
    Incident? active;
    public bool Stalled=>misses>=2;
    void ResetStall(){misses=0;peak=null;peakNote=null;duration=0;active=null;waitBucket=null;}
    public void Break(){ResetStall();last=null;bucket=null;pending.Clear();sessionStart=null;ResetSessionTools();}
    public bool EndStall(double seconds) {
        bool confirmed=active!=null;
        if(active!=null&&waitBucket!=null) {
            double final=Math.Max(duration,seconds);
            waitBucket.Wait+=final-duration;
            if(today!=null)today.WaitSeconds+=final-duration;
            if(waitApp!=null)waitApp.Wait+=final-duration;
            int position=Data.Events.LastIndexOf(active);
            if(position>=0) {
                var ended=active with {Seconds=final};
                ended=ended with {Key=Signature.From(ended)};
                Data.Events[position]=ended;
                if(ended.Replay!=null)pending.Add(ended);
            }
        }
        ResetStall();
        return confirmed;
    }
    public void Clear(){
        Break();Frames.Clear();Data.Events.Clear();Data.Buckets.Clear();Data.Launches.Clear();
        Data.Mark=null;Data.Label="";
        Data.Hours.Clear();Data.Inventory=null;Data.Changes.Clear();
        Data.Days.Clear();Data.Fix=null;Data.LastSeen=Data.PreviousBoot=null;
        today=null;familiar.Clear();running.Clear();
        ClearTools();
    }
    public void Mark(DateTimeOffset time,string name) {
        Data.Mark=time;Data.Label=name.Trim();bucket=null;
    }
    public void Bookmark(Frame f,IEnumerable<Frame>? past=null) {
        Data.Events.Add(new(f,0,Diagnostics.Explain(f,past??Frames),true));
        Data.Prune(Frames.Count>0?Frames[^1].At:f.At);
    }
    public bool Add(Frame f,double? measuredSeconds=null) {
        ReplayCompleted=false;
        var gap=last==null?0:(f.At-last.At).TotalSeconds;
        if(gap>2.5 || gap<0) Break();
        sessionStart??=f.At;
        bool continues=f.State==Response.Timeout && last!=null && f.Pid==last.Pid && f.Window==last.Window && f.App==last.App;
        if(!continues&&Stalled)EndStall(duration);
        LearnContext(f,continues&&misses==1);
        var observed=f;
        if(f.Running!=null||f.Footprints!=null)f=f with {Running=null,Footprints=null};
        AppendRecovery(f);
        // A sample may have started just before a checkpoint and completed just after it.
        if(bucket==null || (f.At-bucket.At).TotalMinutes>=5 || (bucket.At<Data.Mark && f.At>=Data.Mark)) {
            Data.Prune(f.At);
            bucket=new Bucket{At=f.At};Data.Buckets.Add(bucket);
        }
        Frames.RemoveAll(p=>p.At<f.At.AddMinutes(-5) || p.At>f.At);
        Frames.Add(f);
        ObserveTools(observed,continues&&misses==1);
        bucket.Count++;bucket.Cpu+=f.Cpu;bucket.Memory+=f.Memory;
        if(f.State!=Response.Unknown)bucket.Checked++;
        var app=Observe(f);
        if(f.Startup is double age)Data.Launches.Add(new(f.At,f.App,age));
        if(!continues) {
            ResetStall();
        }
        last=f;
        if(f.State!=Response.Timeout)return false;
        misses++;
        if(misses==1)firstMiss=f.At;
        static double Stress(Frame x)=>x.Cpu+(x.Disk??0)+x.Memory;
        var note=Diagnostics.Explain(f,Frames);
        if(peak==null || note.SignalCount>peakNote!.SignalCount ||
            note.SignalCount==peakNote.SignalCount && Stress(f)>Stress(peak)) {
            peak=f;peakNote=note;
        }
        if(misses<2)return false;
        // Recorded frames without independent probe timings use the sample-count estimate.
        double increment=Math.Max(0,(measuredSeconds??misses)-duration);
        duration+=increment;
        waitBucket=bucket;
        bucket.Wait+=increment;
        if(today!=null)today.WaitSeconds+=increment;
        if(misses==2)bucket.Stalls++;
        waitApp=app;
        if(app!=null){app.Wait+=increment;if(misses==2)app.Stalls++;}
        int index=active==null?-1:Data.Events.LastIndexOf(active);
        active=new Incident(peak,duration,peakNote!,false){Replay=Capture(f,active?.Replay)};
        if(index<0)Data.Events.Add(active);
        else Data.Events[index]=active;
        Data.Prune(f.At);return misses==2;
    }
}
