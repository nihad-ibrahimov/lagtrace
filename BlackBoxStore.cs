using System.Text.Json;
namespace LagTrace;

// Only the compact readings below reach disk. Never serialize Frame, GameRun or window handles here.
internal sealed record BoxPoint(DateTimeOffset At,double Cpu,double Ram,double? Disk,double? DiskMs,
    double? Peak=null,bool Thermal=false,string? Game=null,double? CpuC=null,double? GpuC=null,double? Lan=null,double? Wan=null,double? CoreMax=null,double? GpuHot=null,double? SsdC=null);
internal readonly record struct BoxGame(double? Peak,bool Thermal,double? CpuC=null,double? GpuC=null,double? Lan=null,double? Wan=null,double? CoreMax=null,double? GpuHot=null,double? SsdC=null);
internal enum BoxKind { Rolling, Stall, Gap, Exit, Interrupted, Restart, UnexpectedRestart }
internal sealed record BoxTrace(Guid Id,BoxKind Kind,DateTimeOffset At,BoxPoint[] Samples,
    string? App=null,DateTimeOffset? Recovered=null,int? ExitCode=null,int? EventCode=null) {
    // Allowlist numeric readings for sharing. Never include names, dates or identifiers.
    public IEnumerable<string> Export() {
        static string Number(double? v)=>v?.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)??"";
        static string Ping(double? v)=>v switch {-1=>"timeout",-2=>"error",_=>Number(v)};
        yield return "SecondsFromEvent,CpuPercent,RamPercent,DiskPercent,DiskMs,PeakFrameMs,CpuC,GpuC,GatewayMs,InternetMs,ThermalFlagObserved,HottestCoreC,GpuHotspotC,HottestSsdC";
        foreach(var p in Samples)
            yield return string.Join(",",Number((p.At-At).TotalSeconds),Number(p.Cpu),Number(p.Ram),Number(p.Disk),Number(p.DiskMs),
                Number(p.Peak),Number(p.CpuC),Number(p.GpuC),Ping(p.Lan),Ping(p.Wan),p.Thermal?"1":"0",Number(p.CoreMax),Number(p.GpuHot),Number(p.SsdC));
    }
}

internal sealed class BlackBoxStore {
    readonly string folder,live,backup,disabled;
    readonly DateTimeOffset boot;
    readonly Func<SystemSignal[]> signals;
    public volatile BoxTrace[] Reports=[];
    public volatile bool Fault,Incomplete;
    public BoxTrace? Restored {get;private set;}
    public bool Enabled {get;private set;}
    public Task Pending {get;private set;}=Task.CompletedTask;
    public event Action? Changed;
    public BlackBoxStore(string root,DateTimeOffset boot,Func<SystemSignal[]>? signals=null) {
        folder=Path.Combine(root,"black-box");
        live=Path.Combine(folder,"rolling.json");backup=live+".bak";disabled=Path.Combine(root,"black-box.off");
        this.boot=boot;this.signals=signals??(()=>Hardware.ReadEvents(true).Items);
        Enabled=!File.Exists(disabled);
        if(Directory.Exists(folder))Queue(Load);
    }
    // One writer in submission order. No dispatcher waits during capture or startup.
    void Queue(Action job) {
        var previous=Pending;
        Pending=Task.Run(async ()=>{
            await previous.ConfigureAwait(false);
            try {job();}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException or JsonException or ArgumentException) {
                Fault=true;Changed?.Invoke();
            }
        });
    }
    string FileFor(Guid id)=>Path.Combine(folder,id.ToString("N")+".json");
    static bool IsReport(string file)=>Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"N",out _);
    BoxTrace? Read(string path) {
        if(!File.Exists(path))return null;
        try {
            using var file=File.OpenRead(path);
            if(file.Length<=512*1024 && JsonSerializer.Deserialize<BoxTrace>(file) is {Samples.Length:>0 and <=240} t &&
               t.Id!=Guid.Empty&&Enum.IsDefined(t.Kind)&&t.App?.Length is not >260&&
               t.Samples.All(p=>p!=null&&p.Game?.Length is not >260&&p.Cpu is >=0 and <=100&&p.Ram is >=0 and <=100)&&
               t.Samples.Zip(t.Samples.Skip(1)).All(x=>x.First.At<=x.Second.At)&&
               t.At<=DateTimeOffset.UtcNow.AddMinutes(5)&&
               (IsReport(path)?t.Kind!=BoxKind.Rolling&&Path.GetFileName(path)==Path.GetFileName(FileFor(t.Id)):t.Kind==BoxKind.Rolling))return t;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException) {}
        Incomplete=true;return null;
    }
    void Save(string path,BoxTrace trace) {
        Directory.CreateDirectory(folder);
        string temp=path+".tmp";
        using(var stream=new FileStream(temp,FileMode.Create,FileAccess.Write,FileShare.None)) {
            JsonSerializer.Serialize(stream,trace);
            stream.Flush(true);
        }
        if(path==live&&File.Exists(path))File.Replace(temp,path,backup);
        else File.Move(temp,path,true);
    }
    void Load() {
        var now=DateTimeOffset.UtcNow;
        var found=new List<BoxTrace>();
        foreach(string path in Directory.GetFiles(folder,"*.json").Where(IsReport)) {
            if(Read(path) is {} item)found.Add(item);
            else if(File.GetLastWriteTimeUtc(path)<now.UtcDateTime.AddDays(-7))File.Delete(path);
        }
        Trim(found,now);
        if(Enabled&&(Read(live)??Read(backup)) is {} previous && previous.At>=now.AddDays(-7)) {
            // A missing clean close alone is not evidence of a machine crash.
            bool reboot=boot>previous.At.AddSeconds(2);
            int? code=null;
            if(reboot) {
                var checkpoint=new Checkpoint(previous.At,default,0,0,null,0,null);
                code=signals().FirstOrDefault(s=>Hardware.Related(s,checkpoint,boot))?.Code;
            }
            var recovered=previous with {Kind=code!=null?BoxKind.UnexpectedRestart:reboot?BoxKind.Restart:BoxKind.Interrupted,EventCode=code};
            Archive(recovered);
            Restored=recovered;
        }
        RemoveRolling();
        Changed?.Invoke();
    }
    void Trim(IEnumerable<BoxTrace> all,DateTimeOffset now) {
        var ordered=all.OrderByDescending(t=>t.At).ToArray();
        Reports=ordered.Where(t=>t.At>=now.AddDays(-7)).Take(12).ToArray();
        foreach(var old in ordered.Except(Reports))File.Delete(FileFor(old.Id));
    }
    void Archive(BoxTrace trace) {
        Save(FileFor(trace.Id),trace);
        Trim(Reports.Where(t=>t.Id!=trace.Id).Prepend(trace),DateTimeOffset.UtcNow);
        Changed?.Invoke();
    }
    public void Write(BoxTrace trace)=>Queue(()=>{
        if(trace.Kind==BoxKind.Rolling) {
            Save(live,trace);
            if(Reports.Length>0&&Reports[^1].At<DateTimeOffset.UtcNow.AddDays(-7)){Trim(Reports,DateTimeOffset.UtcNow);Changed?.Invoke();}
        } else Archive(trace);
    });
    void RemoveRolling() {
        if(!Directory.Exists(folder))return;
        File.Delete(live);File.Delete(backup);File.Delete(live+".tmp");
        foreach(var tmp in Directory.GetFiles(folder,"*.json.tmp").Where(f=>IsReport(Path.ChangeExtension(f,null)!)))File.Delete(tmp);
        if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
    }
    public void Stop()=>Queue(RemoveRolling);
    public void SetEnabled(bool on) {
        Pending.GetAwaiter().GetResult();
        if(on)File.Delete(disabled);
        else {Directory.CreateDirectory(Path.GetDirectoryName(disabled)!);File.WriteAllText(disabled,"off");}
        Enabled=on;
    }
    public void Clear() {
        Pending.GetAwaiter().GetResult();
        if(Directory.Exists(folder))
            foreach(var path in Directory.GetFiles(folder,"*.json").Where(IsReport))File.Delete(path);
        RemoveRolling();
        Reports=[];Restored=null;Fault=Incomplete=false;
    }
}
