using System.IO.MemoryMappedFiles;
using System.Text;

namespace LagTrace;

// Read-only sources. No driver installation, sensor writes or elevated helper.
internal sealed class ThermalSensors : IDisposable {
    nint query,perf,gpu,threads;
    string? gpuName;
    string[]? nvmeModels;
    internal string? Adapter=>gpuName;
    internal string? Driver {get;private set;}
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlSystemGetDriverVersion([Out] byte[] name,uint size);
    bool memoryApi=true;
    readonly DriveThermals drives=new();
    NvidiaThermals? nvidia;
    RadeonThermals? radeon;
    bool checkedRadeon;
    long retryShared;
    [StructLayout(LayoutKind.Sequential)] struct ThreadValue {public nint Name; public Value Counter;}
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterArrayW(nint counter,uint format,ref uint bytes,out uint count,nint data);
    [StructLayout(LayoutKind.Sequential)] struct MemoryInfo { public ulong Total,Free,Used; }
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetMemoryInfo(nint device,out MemoryInfo memory);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetName(nint device,[Out] byte[] name,uint size);
    // A wildcard reuses the existing query. Ignore _Total and never average away a busy thread.
    (int? Index,double? Load) Busiest() {
        uint bytes=0;
        if(threads==0)return default;
        PdhGetFormattedCounterArrayW(threads,0x200,ref bytes,out _,0);
        if(bytes is 0 or >1048576)return default;
        int stride=Marshal.SizeOf<ThreadValue>();
        var ptr=Marshal.AllocHGlobal((int)bytes);
        try {
            if(PdhGetFormattedCounterArrayW(threads,0x200,ref bytes,out uint n,ptr)!=0||n>bytes/stride)return default;
            int? index=null;double load=-1;
            for(int i=0;i<n;i++) {
                var item=Marshal.PtrToStructure<ThreadValue>(ptr+i*stride);
                if(item.Counter.Status>1||item.Counter.Number is not (>=0 and <=100)||item.Counter.Number<=load)continue;
                if(int.TryParse(Marshal.PtrToStringUni(item.Name),out int id)&&id>=0){index=id;load=item.Counter.Number;}
            }
            return index==null?default:(index,Math.Round(load,1));
        } finally {Marshal.FreeHGlobal(ptr);}
    }
    bool initialized;
    uint nominal;
    ulong supported;
    [StructLayout(LayoutKind.Sequential)] struct Value { public uint Status;public double Number; }
    [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu,Memory; }
    [DllImport("pdh")] static extern uint PdhOpenQueryW(nint source,nint user,out nint query);
    [DllImport("pdh",CharSet=CharSet.Unicode,ExactSpelling=true)] static extern uint PdhAddEnglishCounterW(nint q,string path,nint user,out nint counter);
    [DllImport("pdh")] static extern uint PdhCollectQueryData(nint q);
    [DllImport("pdh")] static extern uint PdhGetFormattedCounterValue(nint c,uint fmt,nint type,out Value val);
    [DllImport("pdh")] static extern uint PdhCloseQuery(nint q);
    [DllImport("powrprof")] static extern uint CallNtPowerInformation(int level,nint input,int size,[Out] uint[] output,int length);

    [StructLayout(LayoutKind.Sequential)] struct FanInfo {public uint Version,Index,Rpm;}
    bool fanApi=true;
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetFanSpeedRPM(nint device,ref FanInfo info);
    double? FanRpm() {
        if(!fanApi)return null;
        var fan=new FanInfo{Version=0x0100000c}; // NVML fan info v1, 12 bytes, first fan
        try {return nvmlDeviceGetFanSpeedRPM(gpu,ref fan)==0&&fan.Rpm<=60000?fan.Rpm:null;}
        catch(EntryPointNotFoundException){fanApi=false;return null;}
    }
    const string Dll="nvml.dll";
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlInit_v2();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlShutdown();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out nint device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetTemperature(nint device,uint sensor,out uint c);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetClockInfo(nint device,uint type,out uint mhz);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetFanSpeed(nint device,out uint percent);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetPowerUsage(nint device,out uint mw);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetUtilizationRates(nint device,out Util utilization);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetCurrentClocksEventReasons(nint device,out ulong flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetSupportedClocksEventReasons(nint device,out ulong flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(nint device,out ulong flags);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32),DllImport(Dll)] static extern int nvmlDeviceGetSupportedClocksThrottleReasons(nint device,out ulong flags);
    static bool Missing(Exception ex)=>ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
    public ThermalSensors() {
        // PROCESSOR_POWER_INFORMATION has six ULONG fields per logical CPU. MaxMhz is the nominal reference.
        var processors=new uint[6*1024];
        if(CallNtPowerInformation(11,0,0,processors,processors.Length*4)==0)nominal=processors[1];
        if(nominal>0&&PdhOpenQueryW(0,0,out query)==0&&
           PdhAddEnglishCounterW(query,@"\Processor Information(_Total)\% Processor Performance",0,out perf)==0) {
            PdhAddEnglishCounterW(query,@"\Processor(*)\% Processor Time",0,out threads);
            PdhCollectQueryData(query);
        }
        try {
            if(nvmlInit_v2()!=0)return;
            initialized=true;
            if(nvmlDeviceGetHandleByIndex_v2(0,out var handle)!=0)return;
            gpu=handle;
            var name=new byte[128];
            try {if(nvmlSystemGetDriverVersion(name,128)==0)Driver=Encoding.ASCII.GetString(name).TrimEnd('\0');}
            catch(EntryPointNotFoundException){}
            Array.Clear(name);
            try {if(nvmlDeviceGetName(gpu,name,(uint)name.Length)==0)gpuName=Encoding.ASCII.GetString(name).TrimEnd('\0').Trim().ToLowerInvariant();}
            catch(EntryPointNotFoundException){}
            try { if(nvmlDeviceGetSupportedClocksEventReasons(gpu,out supported)!=0)supported=0; }
            catch(EntryPointNotFoundException){if(nvmlDeviceGetSupportedClocksThrottleReasons(gpu,out supported)!=0)supported=0;}
        }catch(Exception e) when(Missing(e)){supported=0;}
    }
    // NVML SW/HW thermal slowdown only. Generic HW slowdown and power limits are ambiguous.
    internal static bool? ThermalFlag(ulong mask,ulong current)=>(mask&0x60)==0?null:(mask&current&0x60)!=0;
    ThermalSample ExtraGpu(ThermalSample s) {
        s=(nvidia??=new NvidiaThermals(gpuName)).Read(s);
        if(memoryApi)try {
            if(nvmlDeviceGetMemoryInfo(gpu,out var m)==0&&m.Total is >0 and <=1099511627776&&m.Used<=m.Total)
                s=s with {VramMiB=Math.Round(m.Used/1048576d,1),CapacityMiB=Math.Round(m.Total/1048576d,1)};
        }catch(EntryPointNotFoundException){memoryApi=false;}
        if(supported==0)return s;
        ulong flags;int result;
        try {result=nvmlDeviceGetCurrentClocksEventReasons(gpu,out flags);}
        catch(EntryPointNotFoundException){result=nvmlDeviceGetCurrentClocksThrottleReasons(gpu,out flags);}
        return result!=0?s:s with {GpuLimited=ThermalFlag(supported,flags),GpuPowerCap=(supported&4)==0?null:(flags&4)!=0};
    }
    public ThermalSample Read(int second,bool allowShared=true) {
        double? cpu=null;
        if(perf!=0&&PdhCollectQueryData(query)==0&&PdhGetFormattedCounterValue(perf,0x8200,0,out var p)==0&&p.Status<=1&&
           Math.Round(p.Number*nominal/100) is >0 and <=20000)cpu=Math.Round(p.Number*nominal/100);
        var (id,load)=Busiest();
        var power=Hardware.Supply();
        var s=new ThermalSample(second,CpuMHz:cpu,BusyCore:load,CoreIndex:id,Supply:power.Power,Saver:power.Saver);
        if(gpu!=0)try {
            s=s with {
                GpuC=nvmlDeviceGetTemperature(gpu,0,out var t)==0&&t is >0 and <=150?t:null,
                GpuMHz=nvmlDeviceGetClockInfo(gpu,0,out var f)==0&&f is >0 and <=20000?f:null,
                GpuW=nvmlDeviceGetPowerUsage(gpu,out var mw)==0&&mw<=3000000?Math.Round(mw/1000d,1):null,
                GpuRpm=FanRpm(),
                GpuFanPercent=nvmlDeviceGetFanSpeed(gpu,out var fan)==0&&fan<=200?fan:null,
                GpuLoad=nvmlDeviceGetUtilizationRates(gpu,out var u)==0&&u.Gpu<=100?u.Gpu:null
            };
            s=ExtraGpu(s);
        }catch(Exception e) when(Missing(e)){}
        if(gpu==0) {
            if(!checkedRadeon) {
                checkedRadeon=true;
                radeon=RadeonThermals.Open();
                if(radeon!=null)gpuName=radeon.Name;
            }
            if(radeon!=null)s=radeon.Read(s);
        }
        long now=Environment.TickCount64;
        if(drives.Read(now) is int temp)s=s with {SsdC=temp,DirectSsd=true};
        if(!allowShared||now<retryShared)return s;
        try {
            using var map=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            return Shared(view,s,gpu==0&&radeon==null,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),gpuName,nvmeModels??=NvmeModels());
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException){retryShared=now+10000;return s;}
    }
    public void Dispose() {
        radeon?.Dispose();radeon=null;
        nvidia?.Dispose();nvidia=null;
        if(query!=0){PdhCloseQuery(query);query=0;}
        if(initialized) {
            initialized=false;
            try{nvmlShutdown();}catch(Exception e) when(Missing(e)){}
        }
    }

    // SMART headings can include a model and drive letters. Never persist either.
    static string ModelKey(string model)=>new(model.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    static string[] NvmeModels() {
        var models=new HashSet<string>();
        try {
            using var root=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\SCSI");
            if(root==null)return [];
            foreach(var disk in root.GetSubKeyNames().Where(n=>n.StartsWith("Disk",StringComparison.OrdinalIgnoreCase))) {
                using var branch=root.OpenSubKey(disk);
                if(branch==null)continue;
                foreach(var key in branch.GetSubKeyNames()) {
                    using var instance=branch.OpenSubKey(key);
                    if(instance?.GetValue("FriendlyName") is string label&&label.StartsWith("NVMe ",StringComparison.OrdinalIgnoreCase)
                        &&ModelKey(label[5..]) is {Length:>=6} model)models.Add(model);
                }
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
        return models.ToArray();
    }
    internal static bool IsSsd(string group,string[]? models=null) {
        bool smart=group.StartsWith("s.m.a.r.t.")||group.StartsWith("smart:")||group.StartsWith("smart [");
        if(smart&&models is {Length:>0}&&group.Split(':',2) is [_,var title]) {
            var key=ModelKey(title.Split('(','[')[0]);
            if(models.Contains(key))return true;
        }
        return (smart||group.StartsWith("drive:")||group.StartsWith("drive [")||
            group.StartsWith("nvme")||group.StartsWith("ssd "))&&
            (group.Contains("nvme")||group.Contains("ssd")||group.Contains("nvm express"));
    }
    // HWiNFO SDK shared memory v2. Only original labels and current values, never historical maxima.
    internal static ThermalSample Shared(MemoryMappedViewAccessor v,ThermalSample source,bool includeGpu,long now,string? adapterName=null,string[]? models=null) {
        if(v.Capacity<44||v.ReadUInt32(0) is not (0x53695748 or 0x48576953)||v.ReadUInt32(4)!=2)return source;
        long stamp=v.ReadInt64(12);
        if(stamp<now-15||stamp>now+2)return source;
        long sensors=v.ReadUInt32(20),ss=v.ReadUInt32(24),n=v.ReadUInt32(28);
        long entries=v.ReadUInt32(32),rs=v.ReadUInt32(36),count=v.ReadUInt32(40);
        if(sensors<44||ss<136||n>1024||entries<sensors+n*ss||rs<292||count>16384||entries+count*rs>v.Capacity)return source;
        var buffer=new byte[128];
        string Label(long offset,int size=128) {
            v.ReadArray(offset,buffer,0,size);
            int end=Array.IndexOf(buffer,(byte)0,0,size);
            return Encoding.Latin1.GetString(buffer,0,end<0?size:end).Trim().ToLowerInvariant();
        }
        var groups=new string[n];
        for(int i=0;i<n;i++)groups[i]=Label(sensors+i*ss+8);
        // On hybrid laptops GPU #0 may be the iGPU. Require exactly one matching device.
        static string Normalize(string model) {
            var clean=model.Trim().ToLowerInvariant().Replace("nvidia ","").Replace("geforce ","")
                .Replace("amd ","").Replace("®","").Replace("™","").Replace(" (dch)","").Trim();
            return string.Join(" ",clean.Split(' ',StringSplitOptions.RemoveEmptyEntries));
        }
        var expected=Normalize(adapterName??"");
        bool Named(string g)=>expected.Length>0&&g.StartsWith("gpu [#")&&
            g.Split(':',2) is [_,var model]&&Normalize(model)==expected;
        string? matched=null;
        if(!includeGpu&&adapterName!=null) {
            var targets=groups.Where(Named).Select(g=>g.Split(']')[0]).Distinct().ToArray();
            if(targets.Length==1)matched=targets[0]+"]";
        }
        var result=source with {SharedLive=true};
        var disks=groups.Select(g=>IsSsd(g,models)).ToArray();
        double? pairedGpu=null;
        for(long i=0;i<count;i++) {
            long offset=entries+i*rs;
            uint type=v.ReadUInt32(offset),index=v.ReadUInt32(offset+4);
            if(index>=n||type is not (1 or 3 or 5 or 6 or 7 or 8))continue;
            string group=groups[index];
            bool cpu=group.StartsWith("cpu [#0]"),gpu=includeGpu&&group.StartsWith("gpu [#0]");
            bool matchingGroup=matched!=null&&group.StartsWith(matched);
            bool sameDevice=matchingGroup&&type==1;
            bool sameRadeon=matchingGroup&&source.Radeon;
            bool ssd=type==1&&disks[index];
            if(!cpu&&!gpu&&!sameDevice&&!sameRadeon&&!ssd&&type!=3)continue;
            string name=Label(offset+12),unit=Label(offset+268,16);
            double value=Math.Round(v.ReadDouble(offset+284),1);
            if(!double.IsFinite(value)||value<0)continue;
            if(type==3&&unit=="rpm"&&value<=60000) {
                if(name is "cpu" or "cpu fan" or "cpu fan1")result=result with {CpuRpm=value};
                if(((gpu||sameRadeon)&&name.StartsWith("gpu fan")||includeGpu&&name=="gpu fan")&&result.GpuRpm==null)result=result with {GpuRpm=value};
            }
            if(type==1&&unit.EndsWith('c')&&value is >0 and <=150) {
                if(sameDevice&&name=="gpu temperature")pairedGpu=value;
                if(ssd&&!source.DirectSsd&&name is "drive temperature" or "drive temperature 1" or "composite temperature" or "ssd temperature" or "nvme composite temperature")
                    result=result with {SsdC=Math.Max(value,result.SsdC??0)};
                if(cpu&&(name is "core max" or "cpu core max" or "core temperatures (max)"||
                    System.Text.RegularExpressions.Regex.IsMatch(name,@"^(?:[pe]-)?core [0-9]+(?: (?:\(.*\)|temperature))?$",System.Text.RegularExpressions.RegexOptions.CultureInvariant)))
                    result=result with {CoreMax=Math.Max(value,result.CoreMax??0)};
                if((gpu||sameDevice)&&name is "gpu hot spot temperature" or "gpu hotspot temperature" or "gpu junction temperature" or "gpu hot spot" or "gpu hotspot"&&source.GpuHot==null)
                    result=result with {GpuHot=value,SharedHot=true};
            }
            if(cpu) {
                if(type==8&&name.Contains("power limit exceeded")&&value is 0 or 1)
                    result=result with {CpuPowerCap=result.CpuPowerCap==true||value==1};
                if(type==1&&name is "cpu package" or "cpu (tctl/tdie)" or "cpu die (average)"&&value is >0 and <=150&&unit.EndsWith('c'))
                    result=result with {CpuC=Math.Max(value,result.CpuC??0)};
                if(type==5&&name is "cpu package power" or "cpu package power (smu)"&&unit=="w"&&value<=3000)result=result with {CpuW=value};
                if(type==8&&name.Contains("thermal throttling")&&value is 0 or 1)
                    result=result with {CpuLimited=result.CpuLimited==true||value==1};
            }
            if(gpu||sameRadeon) {
                if(type==8&&name=="performance limit - power"&&value is 0 or 1)result=result with {GpuPowerCap=value==1};
                if(gpu&&type==1&&name=="gpu temperature"&&unit.EndsWith('c')&&value is >0 and <=150)result=result with {GpuC=value};
                if(source.GpuMHz==null&&type==6&&name=="gpu clock"&&unit=="mhz"&&value is >0 and <=20000)result=result with {GpuMHz=value};
                if(source.GpuW==null&&type==5&&name is "gpu power" or "gpu total board power"&&unit=="w"&&value<=3000)result=result with {GpuW=value};
                if(source.GpuLoad==null&&type==7&&name=="gpu core load"&&unit=="%"&&value<=100)result=result with {GpuLoad=value};
                if(type==8&&name is "performance limit - thermal" or "gpu thermal throttling"&&value is 0 or 1)
                    result=result with {GpuLimited=result.GpuLimited==true||value==1};
            }
        }
        // Reject an inverted shared pair before it can overwrite a valid direct reading.
        if(result.SharedHot&&result.GpuHot<(includeGpu?result.GpuC:pairedGpu))
            result=result with {GpuHot=null,SharedHot=false};
        if(result.SharedHot&&pairedGpu!=null)result=result with {GpuC=pairedGpu};
        else if(result.SharedHot&&!includeGpu&&source.GpuC!=null)result=result with {GpuHot=null,SharedHot=false};
        else if(source.GpuC==null&&source.GpuHot==null&&pairedGpu!=null)result=result with {GpuC=pairedGpu};
        return v.ReadInt64(12)==stamp?result:source;
    }
}
