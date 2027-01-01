using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Kernel;
using Microsoft.Diagnostics.Tracing.Session;
using System.ComponentModel;

namespace LagTrace;

internal sealed record DriverHit(string Module,string Kind,int Count,double PeakUs,double TotalUs,long PeakQpc) {
    public bool Framework=>Module.ToLowerInvariant() is "ntoskrnl.exe" or "hal.dll" or "wdf01000.sys" or "ndis.sys" or "dxgkrnl.sys" or "storport.sys" or "portcls.sys"
        or "fltmgr.sys" or "ntfs.sys" or "tcpip.sys" or "netio.sys" or "acpi.sys" or "usbxhci.sys" or "wdfldr.sys";
}
internal sealed record DriverReport(DriverHit[] Hits,int Unknown,int Lost,int Events,string? Error=null) {
    public DriverHit[] Windows {get;init;}=[];
    public IEnumerable<DriverHit> Peaks()=>Hits.Concat(Windows).OrderByDescending(h=>h.PeakUs);
    public static DriverReport Failed(string message)=>new([],0,0,0,message);
    public int? Second(DriverHit hit,long start,int length) {
        if(start<=0||hit.PeakQpc<start)return null;
        long second=(hit.PeakQpc-start)/Stopwatch.Frequency;
        return second<length?(int)second:null;
    }
}

// One fixed-size summary per distinct callback, never a list of individual interrupts.
// Windows may deliver the image rundown after the first callbacks.
internal sealed class DriverTotals {
    record Image(ulong Start,ulong Size,string Name);
    sealed class Stats {
        public int Count;
        public double Total,Peak;
        public long At;
        public void Add(int count,double total,double peak,long at) {
            Count+=count;Total+=total;
            if(peak>Peak){Peak=peak;At=at;}
        }
    }
    readonly HashSet<Image> modules=[];
    readonly Dictionary<(ulong Address,bool Isr),Stats> routines=[];
    // Preserve a short peak timeline so a larger, later callback doesn't hide a hitch.
    readonly Dictionary<long,(ulong Address,bool Isr,double Us,long At)> windows=[];
    int unknown,events;
    public void Loaded(ulong start,int size,string? path) {
        if(start==0||size<=0||string.IsNullOrEmpty(path)||modules.Count>=4096)return;
        var name=Path.GetFileName(path);
        if(name.Length is 0 or >128||name.Any(char.IsControl))return;
        if(!name.EndsWith(".sys",StringComparison.OrdinalIgnoreCase)&&
            !name.Equals("ntoskrnl.exe",StringComparison.OrdinalIgnoreCase)&&!name.Equals("hal.dll",StringComparison.OrdinalIgnoreCase))return;
        modules.Add(new(start,(ulong)size,name.ToLowerInvariant()));
    }
    public void Sample(ulong address,bool isr,double ms,long at) {
        if(ms is not (>0 and <=15000)||at<=0)return;
        events++;
        var key=(address,isr);
        if(!routines.TryGetValue(key,out var stat)) {
            if(address==0||routines.Count>=4096){unknown++;return;}
            routines[key]=stat=new();
        }
        stat.Add(1,ms*1000,ms*1000,at);
        long bin=at/Math.Max(1,Stopwatch.Frequency/4);
        if(windows.TryGetValue(bin,out var prev)?ms*1000>prev.Us:windows.Count<80)
            windows[bin]=(address,isr,ms*1000,at);
    }
    public DriverReport Finish(int lost) {
        var results=new Dictionary<(string Module,bool Isr),Stats>();
        var resolved=new Dictionary<ulong,string>();
        int unmapped=unknown;
        foreach(var (key,stats) in routines) {
            var found=modules.Where(m=>key.Address>=m.Start&&key.Address-m.Start<m.Size)
                .Select(m=>m.Name).Distinct().Take(2).ToArray();
            if(found.Length!=1){unmapped+=stats.Count;continue;}
            resolved[key.Address]=found[0];
            var id=(found[0],key.Isr);
            if(!results.TryGetValue(id,out var row))results[id]=row=new();
            row.Add(stats.Count,stats.Total,stats.Peak,stats.At);
        }
        return new(results.OrderByDescending(p=>p.Value.Peak).ThenByDescending(p=>p.Value.Total)
            .Take(64).Select(p=>new DriverHit(p.Key.Module,p.Key.Isr?"ISR":"DPC",p.Value.Count,
                Math.Round(p.Value.Peak,2),Math.Round(p.Value.Total,2),p.Value.At)).ToArray(),unmapped,lost,events) {
                Windows=windows.Values.Where(p=>resolved.ContainsKey(p.Address)).Select(p=>
                    new DriverHit(resolved[p.Address],p.Isr?"ISR":"DPC",1,Math.Round(p.Us,2),Math.Round(p.Us,2),p.At)).ToArray()
            };
    }
}

internal static class DriverTiming {
    public const int Seconds=15;
    // A private, temporary system logger. Never reuse, stop or modify another trace.
    public static DriverReport Measure(CancellationToken cancel) {
        using var log=new TraceEventSession("LagTrace-Drivers-"+Guid.NewGuid().ToString("N"),
            TraceEventSessionOptions.Create|TraceEventSessionOptions.NoRestartOnCreate);
        log.BufferSizeMB=8;
        try {
            var totals=new DriverTotals();
            log.EnableKernelProvider(KernelTraceEventParser.Keywords.ImageLoad|
                KernelTraceEventParser.Keywords.DeferedProcedureCalls|KernelTraceEventParser.Keywords.Interrupt);
            var source=log.Source;
            var kernel=source.Kernel;
            void Image(ImageLoadTraceData d)=>totals.Loaded(d.ImageBase,d.ImageSize,d.FileName);
            kernel.ImageLoad+=Image;
            kernel.ImageDCStart+=Image;
            kernel.ImageDCStop+=Image;
            // Match the same monotonic QPC clock used by GameData, not trace-relative time.
#pragma warning disable CS0618
            void Dpc(DPCTraceData d)=>totals.Sample(d.Routine,false,d.ElapsedTimeMSec,d.TimeStampQPC);
            kernel.PerfInfoDPC+=Dpc;
            kernel.PerfInfoTimerDPC+=Dpc;
            kernel.PerfInfoThreadedDPC+=Dpc;
            kernel.PerfInfoISR+=d=>totals.Sample(d.Routine,true,d.ElapsedTimeMSec,d.TimeStampQPC);
#pragma warning restore CS0618
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stop.CancelAfter(TimeSpan.FromSeconds(Seconds));
            int lost=0;
            using(var registration=stop.Token.Register(()=>{
                try {lost=log.EventsLost;}catch(Exception){lost=-1;}
                finally {log.Stop(true);}
            }))source.Process();
            cancel.ThrowIfCancellationRequested();
            if(!stop.IsCancellationRequested)return DriverReport.Failed("Trace ended early. Try again.");
            return totals.Finish(lost);
        }catch(Exception e) when(e is UnauthorizedAccessException or Win32Exception or NotSupportedException or ApplicationException or System.Runtime.InteropServices.COMException) {
            return DriverReport.Failed($"Windows could not start tracing ({e.HResult:X8}). Check permissions or other active traces.");
        }
    }
}
