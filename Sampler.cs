using System.Text;
namespace LagTrace;

public enum Response { Unknown, Ready, Timeout }
public record Activity(string Name, double Cpu, double Io);
public record Frame(DateTimeOffset At, double Cpu, double Memory, double? Disk,
    string App, int Pid, Response State, Activity[] Top, double? Startup = null) {
    // A single process may own several independent windows. Never persist window handles.
    [System.Text.Json.Serialization.JsonIgnore]
    public nint Window { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal long SampleMidpoint { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string[]? Running {get;init;}
    public int Power {get;init;}
    public bool Saver {get;init;}
    public double? Frequency {get;init;}
    public Latency? Delays {get;init;}
    [System.Text.Json.Serialization.JsonIgnore]
    public Foot[]? Footprints {get;init;}
}

public sealed class Sampler : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct MemoryStatus {
        public uint size, load;
        public ulong total, available, page, freePage, virtualSize, freeVirtual, ext;
    }
    [StructLayout(LayoutKind.Sequential)] struct IO {
        public ulong reads,writes,other,readBytes,writeBytes,otherBytes;
    }
    [StructLayout(LayoutKind.Sequential)] struct CounterValue { public uint status; public double value; }
    [DllImport("kernel32")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref MemoryStatus value);
    [DllImport("kernel32")] static extern bool K32EnumProcesses([Out] int[] ids, int bytes, out int count);
    [DllImport("kernel32")] static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32")] static extern bool GetProcessTimes(nint h,out long start,out long end,out long kernel,out long user);
    [DllImport("kernel32")] static extern bool GetProcessIoCounters(nint h,out IO counts);
    [DllImport("kernel32")] static extern bool K32GetProcessMemoryInfo(nint h,[Out] ulong[] counts,uint size);
    readonly ulong[] processBytes=new ulong[10];
    readonly Dictionary<string,Foot> sizes=new(StringComparer.OrdinalIgnoreCase);
    readonly nint[] delays=new nint[5];
    long nextMemory;
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint h,int flags,StringBuilder text,ref int length);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32", SetLastError=true)] static extern nint SendMessageTimeoutW(nint h,uint msg,nint w,nint l,uint flags,uint timeout,out nint result);
    [DllImport("pdh")] static extern uint PdhOpenQueryW(nint source,nint user,out nint query);
    [DllImport("pdh",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint PdhAddEnglishCounterW(nint q,string path,nint user,out nint counter);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterValue(nint c,uint fmt,nint type,out CounterValue val);
    [DllImport("pdh")] static extern uint PdhCloseQuery(nint q);

    readonly nint query, idleCounter, frequencyCounter;
    readonly int[] pids = new int[16384];
    readonly StringBuilder path = new(1024);
    readonly long started = DateTime.UtcNow.ToFileTimeUtc();
    long previousIdle, previousTicks;
    long lastStamp;
    readonly record struct Raw(string Name,long Start,long Ticks,ulong? Bytes,bool SeenForeground);
    Dictionary<int,Raw> prev=new(),current=new();
    readonly Dictionary<string,(double cpu,double io)> groups=new(StringComparer.OrdinalIgnoreCase);

    internal Func<GameActivity?>? GameTracking {get;init;}
    public Sampler()
    {
        if(PdhOpenQueryW(0,0,out query)==0) {
            PdhAddEnglishCounterW(query,@"\PhysicalDisk(_Total)\% Idle Time",0,out idleCounter);
            PdhAddEnglishCounterW(query,@"\Processor Information(_Total)\Processor Frequency",0,out frequencyCounter);
            string[] paths=[@"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer",@"\Processor(_Total)\% DPC Time",
                @"\Processor(_Total)\% Interrupt Time",@"\System\Processor Queue Length",@"\Memory\Page Reads/sec"];
            for(int i=0;i<paths.Length;i++)PdhAddEnglishCounterW(query,paths[i],0,out delays[i]);
            PdhCollectQueryData(query);
        }
        GetSystemTimes(out previousIdle,out var k,out var u);
        previousTicks=k+u;
        lastStamp=Stopwatch.GetTimestamp();
    }

    public static Response Probe(nint h)
    {
        if(h==0) return Response.Unknown;
        // WM_NULL has no payload. Access-denied, vanished windows and other failures are not hangs.
        if(SendMessageTimeoutW(h,0,0,0,0x21,240,out _)!=0) return Response.Ready;
        return Marshal.GetLastWin32Error()==1460 ? Response.Timeout : Response.Unknown;
    }

    // Full process scans stay at 1 Hz. Small WM_NULL probes bracket a stall between
    // scans. Stopwatch time avoids counting wall-clock changes as freezes.
    readonly Stopwatch clock=Stopwatch.StartNew();
    TimeSpan nextSample;
    nint observedWindow;
    int observedPid;
    double previousEnd,startedMissing;
    Response previousResponse;
    internal double? MissSeconds {get;private set;}
    internal event Action<double,bool>? MissEnded;

    Response Check(nint h,int pid,bool requireFocus) {
        double begin=clock.Elapsed.TotalSeconds;
        var state=Probe(h);
        double end=clock.Elapsed.TotalSeconds;
        if(requireFocus&&(h!=GetForegroundWindow()||pid==0))state=Response.Unknown;
        bool continuous=h==observedWindow && pid==observedPid && begin-previousEnd<.8 && end-begin<.8;
        if(!continuous||state!=Response.Timeout) {
            if(MissSeconds is double elapsed) {
                // When a blocked send succeeds, its return closely tracks recovery.
                double recovered=end-begin>.015?end:(previousEnd+begin)/2;
                MissEnded?.Invoke(continuous&&state==Response.Ready?recovered-startedMissing:elapsed,continuous&&state==Response.Ready);
            }
            MissSeconds=null;
        }
        if(state==Response.Timeout && end-begin<.8) {
            if(MissSeconds==null)
                startedMissing=continuous&&previousResponse==Response.Ready?(previousEnd+begin)/2:begin;
            MissSeconds=end-startedMissing;
        }
        previousResponse=state;observedWindow=h;observedPid=pid;previousEnd=end;
        return state;
    }

    internal async Task<Frame> NextAsync(CancellationToken token,nint? testWindow=null) {
        while(true) {
            token.ThrowIfCancellationRequested();
            var remaining=nextSample-clock.Elapsed;
            if(remaining<=TimeSpan.Zero)break;
            var delay=TimeSpan.FromMilliseconds(MissSeconds==null?100:25);
            if(remaining<=delay+TimeSpan.FromMilliseconds(40)) {
                await Task.Delay(remaining,token).ConfigureAwait(false);
                break;
            }
            await Task.Delay(delay,token).ConfigureAwait(false);
            var h=testWindow??GetForegroundWindow();
            GetWindowThreadProcessId(h,out int id);
            Check(h,id,testWindow==null);
        }
        token.ThrowIfCancellationRequested();
        if(clock.Elapsed-nextSample>TimeSpan.FromMilliseconds(500))nextSample=clock.Elapsed;
        nextSample+=TimeSpan.FromSeconds(1);
        return Sample(testWindow);
    }

    public Frame Sample(nint? testWindow=null)
    {
        var now=DateTimeOffset.UtcNow;
        long stamp=Stopwatch.GetTimestamp();
        long midpoint=lastStamp+(stamp-lastStamp)/2;
        var tracking=GameTracking?.Invoke();
        tracking?.Begin();
        int interval=tracking?.Bin(lastStamp,stamp)??-1;
        double elapsed=Math.Max(.01,Stopwatch.GetElapsedTime(lastStamp,stamp).TotalSeconds);
        lastStamp=stamp;
        var h=testWindow??GetForegroundWindow();
        GetWindowThreadProcessId(h,out int pid);
        var mem=new MemoryStatus{size=(uint)Marshal.SizeOf<MemoryStatus>()};
        if(!GetSystemTimes(out long idle,out long k,out long u) || !GlobalMemoryStatusEx(ref mem))
            throw new InvalidOperationException("Windows counters unavailable");
        long delta=k+u-previousTicks;
        double cpu=delta<=0?0:Math.Clamp(100.0*(delta-(idle-previousIdle))/delta,0,100);
        previousTicks=k+u; previousIdle=idle;
        double? disk=null,frequency=null;
        Latency? latency=null;
        if(query!=0&&PdhCollectQueryData(query)==0) {
            double? Value(int i)=>delays[i]!=0&&PdhGetFormattedCounterValue(delays[i],0x200,0,out var c)==0
                &&c.status<=1&&double.IsFinite(c.value)&&c.value>=0?c.value:null;
            latency=new(Value(0)*1000,Value(1),Value(2),Value(3),Value(4));
            if(idleCounter!=0&&PdhGetFormattedCounterValue(idleCounter,0x200,0,out var v)==0&&v.status<=1&&double.IsFinite(v.value))
                disk=Math.Clamp(100-v.value,0,100);
            if(frequencyCounter!=0&&PdhGetFormattedCounterValue(frequencyCounter,0x200,0,out var hz)==0&&hz.status<=1&&hz.value is >0 and <20000)
                frequency=hz.value;
        }
        var supply=Hardware.Supply();

        current.Clear();
        bool captureMemory=stamp>=nextMemory;
        if(captureMemory){nextMemory=stamp+Stopwatch.Frequency*30;sizes.Clear();}
        groups.Clear();
        string app="Unavailable";
        if(K32EnumProcesses(pids,pids.Length*sizeof(int),out int used))
        for(int i=0;i<used/sizeof(int);i++) {
            int id=pids[i];
            if(id==0) continue;
            var handle=OpenProcess(0x1000,false,id);
            if(handle==0) continue;
            try {
                if(!GetProcessTimes(handle,out long created,out _,out long pk,out long pu)) continue;
                bool known=prev.TryGetValue(id,out var old)&&old.Start==created;
                string name;
                if(!known) {
                    int len=path.Capacity;
                    path.Clear();
                    if(!QueryFullProcessImageName(handle,0,path,ref len)) continue;
                    name=Path.GetFileNameWithoutExtension(path.ToString());
                } else name=old.Name;
                if(pid==id) app=name;
                bool hasMemory=(captureMemory||tracking!=null)&&K32GetProcessMemoryInfo(handle,processBytes,80);
                if(captureMemory&&hasMemory) {
                    var mb=processBytes[9]/1048576d;
                    // Order-independent identity changes even if a child process is replaced.
                    long identity=HashCode.Combine(id,created);
                    if(sizes.TryGetValue(name,out var oldSize))
                        sizes[name]=new(name,oldSize.MiB+mb,oldSize.Start^identity,oldSize.Count+1);
                    else sizes[name]=new(name,mb,identity,1);
                }
                ulong? bytes=GetProcessIoCounters(handle,out var io)?io.readBytes+io.writeBytes:null;
                current[id]=new(name,created,pk+pu,bytes,known&&old.SeenForeground);
                if(!known) continue;
                groups.TryGetValue(name,out var g);
                double procCpu=delta>0?100.0*Math.Max(0,pk+pu-old.Ticks)/delta:0;
                double rate=bytes>=old.Bytes?(bytes.Value-old.Bytes!.Value)/elapsed/1048576:0;
                groups[name]=(g.cpu+procCpu,g.io+rate);
                tracking?.Add(id,created,name,procCpu,bytes>=old.Bytes?rate:null,hasMemory?processBytes[2]/1048576d:null);
            } finally { CloseHandle(handle); }
        }
        tracking?.End(interval,app,mem.load,disk);
        var state=Check(h,pid,testWindow==null);
        double? startup=null;
        if(state==Response.Ready && current.TryGetValue(pid,out var fg) && !fg.SeenForeground) {
            double age=(now.UtcDateTime.ToFileTimeUtc()-fg.Start)/1e7;
            if(fg.Start>=started && age is >=0 and <=30) startup=age;
            current[pid]=fg with {SeenForeground=true};
        }
        (prev,current)=(current,prev);
        var top=TopActivities(groups);
        return new Frame(now,Math.Round(cpu,1),mem.load,disk==null?null:Math.Round(disk.Value,1),app,pid,state,top,startup) {
            SampleMidpoint=midpoint,Window=h,Running=groups.Count>0?groups.Keys.ToArray():null,Power=supply.Power,Saver=supply.Saver,Frequency=frequency,
            Delays=latency,Footprints=captureMemory?sizes.Values.ToArray():null
        };
    }
    // Keep stable ties and deduplicate the CPU and I/O leaders without sorting the entire process list.
    internal static Activity[] TopActivities(Dictionary<string,(double cpu,double io)> totals) {
        Span<int> cpuLeaders=stackalloc int[6],ioLeaders=stackalloc int[4];
        Span<double> cpuValues=stackalloc double[6],ioValues=stackalloc double[4];
        int index=0;
        foreach(var pair in totals.Values) {
            Insert(cpuLeaders,cpuValues,index,Math.Round(Math.Min(100,pair.cpu),2));
            Insert(ioLeaders,ioValues,index,Math.Round(pair.io,2));
            index++;
        }
        var leaders=cpuLeaders[..Math.Min(6,index)];
        Span<int> combined=stackalloc int[10];
        leaders.CopyTo(combined);
        int count=leaders.Length;
        foreach(int pos in ioLeaders[..Math.Min(4,index)])
            if(!leaders.Contains(pos))combined[count++]=pos;
        var result=new Activity[count];
        index=0;
        foreach(var pair in totals) {
            int dest=combined[..count].IndexOf(index++);
            if(dest>=0)result[dest]=new(pair.Key,Math.Round(Math.Min(100,pair.Value.cpu),2),Math.Round(pair.Value.io,2));
        }
        return result;

        static void Insert(Span<int> indices,Span<double> values,int i,double score) {
            int k=Math.Min(i,indices.Length);
            if(k==indices.Length&&score<=values[k-1])return;
            while(k>0&&score>values[k-1]) {
                if(k<indices.Length){indices[k]=indices[k-1];values[k]=values[k-1];}
                --k;
            }
            indices[k]=i;values[k]=score;
        }
    }
    public void Dispose() {if(query!=0) PdhCloseQuery(query);}
}
