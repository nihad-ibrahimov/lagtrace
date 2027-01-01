using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LagTrace;

internal sealed record MatchReport(string Label,GameReport Result,string Note,bool Limited,string GameName) {
    public Guid Id {get;init;}=Guid.NewGuid();
    public DateTimeOffset Started {get;init;}=DateTimeOffset.Now;
    public double? HitchRate=>Result.Frames>=30&&Result.Points.Length>0?Result.Hitches*60d/Result.Points.Length:null;
}

// Completed session data is immutable. Only the dispatcher changes the list.
// Disk snapshots run on one queue so clearing cannot race a late write.
internal sealed class GameHistory {
    const int Limit=20;
    readonly string directory;
    string Marker=>Path.Combine(directory,"keep");
    readonly List<MatchReport> entries=[];
    public IReadOnlyList<MatchReport> Entries=>entries;
    public MatchReport? Latest=>entries.FirstOrDefault();
    public bool Keep {get;private set;}
    volatile string writeWarning="";
    string readWarning="";
    public string Warning=>writeWarning.Length>0?writeWarning:readWarning;
    public Task Pending {get;private set;}=Task.CompletedTask;
    readonly HashSet<Guid> saved=[];
    static readonly JsonSerializerOptions Options=new(){
        IgnoreReadOnlyProperties=true,
        DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,
        NumberHandling=JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    public GameHistory(string parent) {directory=Path.Combine(parent,"game-sessions");}
    string Filename(Guid id)=>Path.Combine(directory,id.ToString("N")+".json.gz");
    IEnumerable<string> Files()=>Directory.EnumerateFiles(directory,"*.json.gz")
        .Where(p=>Guid.TryParseExact(Path.GetFileName(p)[..^8],"N",out _));
    static bool IOError(Exception e)=>e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or System.Security.SecurityException;

    // Each file is capped independently, including after decompression.
    static MatchReport Read(string path) {
        using var input=File.OpenRead(path);
        using var gzip=new GZipStream(input,CompressionMode.Decompress);
        using var bytes=new MemoryStream();
        byte[] chunk=new byte[32768];
        int count;
        while((count=gzip.Read(chunk))>0) {
            if(bytes.Length+count>24*1024*1024)throw new InvalidDataException();
            bytes.Write(chunk,0,count);
        }
        var entry=JsonSerializer.Deserialize<MatchReport>(bytes.GetBuffer().AsSpan(0,(int)bytes.Length),Options);
        if(entry is not {GameName.Length:>0 and <=128,Label.Length:>0 and <=256,Note.Length:<=4096,
            Result:{Points.Length:>0 and <=GameData.MatchLimit,Internet:not null,Gateway:not null,Summary:not null,Detail:not null}}||
           !Path.GetFileName(path).Equals(entry.Id.ToString("N")+".json.gz",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var r=entry.Result;
        static bool Valid(double? d)=>d==null||double.IsFinite(d.Value)&&Math.Abs(d.Value)<1e9;
        if(!Valid(r.Fps)||!Valid(r.Low1)||!Valid(r.Low01)||!Valid(r.Threshold)&&!double.IsPositiveInfinity(r.Threshold)||
           r.Points.Where((p,i)=>p==null||p.Second!=i||p.Count<0||p.Hitches<0||p.Hitches>100000||
               p.Dpc is not (null or >=0 and <=100)||p.Interrupt is not (null or >=0 and <=100)||p.Memory is not (null or >=0 and <=100)||p.Disk is not (null or >=0 and <=100)||
               !Valid(p.Peak)||!Valid(p.Cpu)||!Valid(p.Internet)||!Valid(p.Gateway)||!Valid(p.TotalMs)).Any())
            throw new InvalidDataException();
        if(r.Adapter?.Length>128||r.Driver?.Length>128||r.Thermals==null||r.Thermals.Length>r.Points.Length||r.Thermals.Where((s,i)=>s==null||!s.Valid(r.Points.Length)||i>0&&s.Second<=r.Thermals[i-1].Second).Any())throw new InvalidDataException();
        if(r.Background!=null&&!r.Background.Valid(r))throw new InvalidDataException();
        return entry;
    }
    public void Load() {
        if(!File.Exists(Marker))return;
        Keep=true;
        try {
            foreach(var path in Files().OrderByDescending(File.GetLastWriteTimeUtc).Take(Limit)) {
                try {
                    var entry=Read(path);
                    if(saved.Add(entry.Id))entries.Add(entry);
                }catch(Exception e) when(IOError(e)){readWarning="Some saved game sessions could not be read.";}
            }
            entries.Sort((a,b)=>b.Started.CompareTo(a.Started));
        }catch(Exception e) when(IOError(e)){readWarning="Could not load saved game sessions.";}
    }
    public MatchReport? Previous(MatchReport report)=>entries.Where(e=>e.Id!=report.Id&&
        e.Started<report.Started&&string.Equals(e.GameName,report.GameName,StringComparison.OrdinalIgnoreCase)).MaxBy(e=>e.Started);
    public void Add(MatchReport report) {
        entries.RemoveAll(e=>e.Id==report.Id);
        entries.Insert(0,report);
        entries.Sort((a,b)=>b.Started.CompareTo(a.Started));
        if(entries.Count>Limit)entries.RemoveAt(Limit);
        if(Keep)QueueSave();
    }
    public void Remove(Guid id) {
        entries.RemoveAll(e=>e.Id==id);
        if(Keep)QueueSave();
    }
    public void Clear() {
        Pending.GetAwaiter().GetResult();
        entries.Clear();
        DeleteFiles();
        readWarning=writeWarning="";
    }
    void DeleteFiles() {
        if(Directory.Exists(directory))foreach(var path in Files().ToArray())File.Delete(path);
        saved.Clear();
    }
    public void SetKeep(bool enabled) {
        if(enabled==Keep)return;
        Pending.GetAwaiter().GetResult();
        if(enabled) {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Marker,"1");
            Keep=true;QueueSave();
        }else {
            DeleteFiles();File.Delete(Marker);
            Keep=false;readWarning=writeWarning="";
        }
    }
    void QueueSave() {
        var snapshot=entries.ToArray();
        Pending=Pending.ContinueWith(_=>{
            try {
                foreach(var item in snapshot.Reverse()) {
                    if(saved.Contains(item.Id))continue;
                    var path=Filename(item.Id);
                    var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
                    try {
                        using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        using(var gzip=new GZipStream(file,CompressionLevel.Fastest))
                            JsonSerializer.Serialize(gzip,item,Options);
                        File.Move(temp,path,true);
                        saved.Add(item.Id);
                    }finally{File.Delete(temp);}
                }
                foreach(var id in saved.Where(id=>!snapshot.Any(e=>e.Id==id)).ToArray()) {
                    File.Delete(Filename(id));saved.Remove(id);
                }
                writeWarning="";
            }catch(Exception e) when(IOError(e)){writeWarning="Could not update saved sessions. Check access to the local folder.";}
        },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
    }
}
