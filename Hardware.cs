using System.Diagnostics.Eventing.Reader;
using System.Security;
namespace LagTrace;

public record Checkpoint(DateTimeOffset At,DateTimeOffset Boot,double Cpu,double Memory,double? Disk,int Source,double? Mhz);
public record SystemSignal(DateTimeOffset At,int Code,string Kind);
public record DiagnosticsLog(SystemSignal[] Items,bool Partial);
public static class Hardware {
    [StructLayout(LayoutKind.Sequential)] struct PowerInfo {
        public byte Line,Flags,Percent,Saver;
        public uint Life,Full;
    }
    [DllImport("kernel32")] static extern bool GetSystemPowerStatus(out PowerInfo power);
    internal static (bool Battery,int? Percent) BatteryStatus()=>GetSystemPowerStatus(out var p)&&p.Line==0&&p.Flags!=128?(true,p.Percent<=100?p.Percent:null):(false,null);
    public static (int Power,bool Saver) Supply()=>GetSystemPowerStatus(out var p)?
        (p.Line==1?1:p.Line==0?2:0,p.Saver==1):(0,false);

    [StructLayout(LayoutKind.Sequential)] struct CounterItem {public nint Name; public uint State; public double Value;}
    [DllImport("pdh")] static extern uint PdhOpenQueryW(nint source,nint user,out nint query);
    [DllImport("pdh",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint PdhAddEnglishCounterW(nint q,string path,nint user,out nint counter);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterArrayW(nint counter,uint format,ref uint bytes,out uint count,nint data);
    [DllImport("pdh")] static extern uint PdhCloseQuery(nint q);

    // Open the wildcard only on explicit inspection. Aggregate processes sharing an
    // engine before selecting the busiest one. No GPU polling in the sampler.
    public static double? Gpu() {
        if(PdhOpenQueryW(0,0,out var q)!=0)return null;
        try {
            if(PdhAddEnglishCounterW(q,@"\GPU Engine(*)\Utilization Percentage",0,out var id)!=0||
                PdhCollectQueryData(q)!=0)return null;
            Thread.Sleep(800);
            if(PdhCollectQueryData(q)!=0)return null;
            uint bytes=0;
            PdhGetFormattedCounterArrayW(id,0x200,ref bytes,out _,0);
            if(bytes==0||bytes>8388608)return null;
            int size=Marshal.SizeOf<CounterItem>();
            nint buffer=Marshal.AllocHGlobal((int)bytes);
            try {
                if(PdhGetFormattedCounterArrayW(id,0x200,ref bytes,out var count,buffer)!=0||count>bytes/size)return null;
                var engines=new Dictionary<string,double>();
                for(int i=0;i<count;i++) {
                    var item=Marshal.PtrToStructure<CounterItem>(buffer+i*size);
                    if(item.State>1||item.Name==0||!double.IsFinite(item.Value))continue;
                    string? name=Marshal.PtrToStringUni(item.Name);
                    int start=name?.IndexOf("luid_",StringComparison.OrdinalIgnoreCase)??-1;
                    if(start<0)continue;
                    var engine=name![start..];
                    engines[engine]=engines.GetValueOrDefault(engine)+item.Value;
                }
                return engines.Count==0?null:Math.Clamp(engines.Values.Max(),0,100);
            } finally {Marshal.FreeHGlobal(buffer);}
        } finally {PdhCloseQuery(q);}
    }

    internal static string? Kind(string? source,int code)=>(source?.ToLowerInvariant(),code) switch {
        ("microsoft-windows-kernel-power",41)=>"Restart without a clean shutdown",
        ("eventlog",6008)=>"Unexpected shutdown reported",
        ("microsoft-windows-wer-systemerrorreporting",1001)=>"Windows bug check",
        ("microsoft-windows-kernel-processor-power",37)=>"CPU speed limited by firmware",
        ("microsoft-windows-kernel-power",86)=>"Critical thermal shutdown",
        ("microsoft-windows-whea-logger",17 or 18 or 19 or 20 or 46 or 47)=>"Hardware error reported",
        ("display",4101)=>"Display driver recovered",
        ("disk",7 or 51 or 153)=>"Disk error or retry",
        ("storahci" or "stornvme",129)=>"Storage reset",
        ("application error",1000)=>"Application crash",
        ("application hang",1002)=>"Application stopped responding",
        ("microsoft-windows-windowsupdateclient",19)=>"Windows update installed",
        ("microsoft-windows-kernel-general",12)=>"Windows started",
        ("microsoft-windows-userpnp",20001)=>"Driver installation event",
        _=>null
    };
    public static DiagnosticsLog Events()=>ReadEvents(false);
    internal static DiagnosticsLog ReadEvents(bool restartsOnly) {
        List<SystemSignal> items=[];
        bool partial=false;
        foreach(string channel in restartsOnly?new[]{"System"}:new[]{"System","Application"}) {
            string codes=restartsOnly?"41 6008 1001 86":channel=="System"?"41 6008 1001 37 86 17 18 19 20 46 47 4101 7 51 153 129 20001":"1000 1002";
            string filter=string.Join(" or ",codes.Split(' ').Select(code=>"EventID="+code));
            if(!restartsOnly&&channel=="System")filter+=" or (EventID=12 and Provider[@Name='Microsoft-Windows-Kernel-General'])";
            try {
                var query=new EventLogQuery(channel,PathType.LogName,
                    $"*[System[TimeCreated[timediff(@SystemTime) <= 604800000] and ({filter})]]"){ReverseDirection=true};
                using var reader=new EventLogReader(query);
                for(int i=0;i<256;i++) {
                    using var entry=reader.ReadEvent(TimeSpan.FromSeconds(2));
                    if(entry==null)break;
                    if(entry.TimeCreated is DateTime t&&Kind(entry.ProviderName,entry.Id) is string kind)
                        items.Add(new(t,entry.Id,kind));
                    if(i==255)partial=true;
                }
            } catch(Exception e) when(e is EventLogException or UnauthorizedAccessException or SecurityException or IOException) {partial=true;}
        }
        return new(items.OrderByDescending(i=>i.At).ToArray(),partial);
    }
    public static readonly DateTimeOffset Boot=DateTimeOffset.UtcNow.AddMilliseconds(-Environment.TickCount64);
    public static void SavePoint(History h,Frame f,DateTimeOffset boot) {
        if(h.LastSeen is {} old&&old.At<boot.AddSeconds(-5)&&old.Boot<boot.AddMinutes(-1))h.PreviousBoot=old;
        h.LastSeen=new(f.At,boot,f.Cpu,f.Memory,f.Disk,f.Power,f.Frequency);
    }
    public static bool Related(SystemSignal e,Checkpoint prior,DateTimeOffset boot)=>
        e.Code is 41 or 6008 or 1001 or 86&&Math.Abs((e.At-boot).TotalMinutes)<10&&
        prior.At<=boot&&(boot-prior.At).TotalHours<=24;
}
