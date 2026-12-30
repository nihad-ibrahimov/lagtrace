using System.IO.MemoryMappedFiles;
using System.Text;

namespace LagTrace;

// Read-only sources. No driver installation, sensor writes or elevated helper.
internal sealed class ThermalSensors : IDisposable {
    nint query,perf,gpu;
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
           PdhAddEnglishCounterW(query,@"\Processor Information(_Total)\% Processor Performance",0,out perf)==0)
            PdhCollectQueryData(query);
        try {
            if(nvmlInit_v2()!=0)return;
            initialized=true;
            if(nvmlDeviceGetHandleByIndex_v2(0,out var handle)!=0)return;
            gpu=handle;
            try { if(nvmlDeviceGetSupportedClocksEventReasons(gpu,out supported)!=0)supported=0; }
            catch(EntryPointNotFoundException){if(nvmlDeviceGetSupportedClocksThrottleReasons(gpu,out supported)!=0)supported=0;}
        }catch(Exception e) when(Missing(e)){supported=0;}
    }
    // NVML SW/HW thermal slowdown only. Generic HW slowdown and power limits are ambiguous.
    internal static bool? ThermalFlag(ulong mask,ulong current)=>(mask&0x60)==0?null:(mask&current&0x60)!=0;
    bool? Flag() {
        if((supported&0x60)==0)return null;
        try {return nvmlDeviceGetCurrentClocksEventReasons(gpu,out var flags)==0?ThermalFlag(supported,flags):null;}
        catch(EntryPointNotFoundException){return nvmlDeviceGetCurrentClocksThrottleReasons(gpu,out var flags)==0?ThermalFlag(supported,flags):null;}
    }
    public ThermalSample Read(int second) {
        double? cpu=null;
        if(perf!=0&&PdhCollectQueryData(query)==0&&PdhGetFormattedCounterValue(perf,0x8200,0,out var p)==0&&p.Status<=1&&
           Math.Round(p.Number*nominal/100) is >0 and <=20000)cpu=Math.Round(p.Number*nominal/100);
        var s=new ThermalSample(second,CpuMHz:cpu);
        if(gpu!=0)try {
            s=s with {
                GpuC=nvmlDeviceGetTemperature(gpu,0,out var t)==0&&t is >0 and <=150?t:null,
                GpuMHz=nvmlDeviceGetClockInfo(gpu,0,out var f)==0&&f is >0 and <=20000?f:null,
                GpuW=nvmlDeviceGetPowerUsage(gpu,out var mw)==0&&mw<=3000000?Math.Round(mw/1000d,1):null,
                GpuRpm=FanRpm(),
                GpuFanPercent=nvmlDeviceGetFanSpeed(gpu,out var fan)==0&&fan<=200?fan:null,
                GpuLoad=nvmlDeviceGetUtilizationRates(gpu,out var u)==0&&u.Gpu<=100?u.Gpu:null
            };
            s=s with {GpuLimited=Flag()};
        }catch(Exception e) when(Missing(e)){}
        try {
            using var map=MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2",MemoryMappedFileRights.Read);
            using var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
            return Shared(view,s,gpu==0,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException){return s;}
    }
    public void Dispose() {
        if(query!=0){PdhCloseQuery(query);query=0;}
        if(initialized) {
            initialized=false;
            try{nvmlShutdown();}catch(Exception e) when(Missing(e)){}
        }
    }

    // HWiNFO SDK shared memory v2. Only original labels and current values, never historical maxima.
    internal static ThermalSample Shared(MemoryMappedViewAccessor v,ThermalSample source,bool includeGpu,long now) {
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
        var result=source;
        for(long i=0;i<count;i++) {
            long offset=entries+i*rs;
            uint type=v.ReadUInt32(offset),index=v.ReadUInt32(offset+4);
            if(index>=n||type is not (1 or 3 or 5 or 6 or 7 or 8))continue;
            string group=groups[index];
            bool cpu=group.StartsWith("cpu [#0]"),gpu=includeGpu&&group.StartsWith("gpu [#0]");
            if(!cpu&&!gpu&&type!=3)continue;
            string name=Label(offset+12),unit=Label(offset+268,16);
            double value=Math.Round(v.ReadDouble(offset+284),1);
            if(!double.IsFinite(value)||value<0)continue;
            if(type==3&&unit=="rpm"&&value<=60000) {
                if(name is "cpu" or "cpu fan" or "cpu fan1")result=result with {CpuRpm=value};
                if((gpu&&name.StartsWith("gpu fan")||includeGpu&&name=="gpu fan")&&result.GpuRpm==null)result=result with {GpuRpm=value};
            }
            if(cpu) {
                if(type==1&&name is "cpu package" or "cpu (tctl/tdie)" or "cpu die (average)"&&value is >0 and <=150&&unit.EndsWith('c'))
                    result=result with {CpuC=Math.Max(value,result.CpuC??0)};
                if(type==5&&name is "cpu package power" or "cpu package power (smu)"&&unit=="w"&&value<=3000)result=result with {CpuW=value};
                if(type==8&&name.Contains("thermal throttling")&&value is 0 or 1)
                    result=result with {CpuLimited=result.CpuLimited==true||value==1};
            }
            if(gpu) {
                if(type==1&&name=="gpu temperature"&&unit.EndsWith('c')&&value is >0 and <=150)result=result with {GpuC=value};
                if(type==6&&name=="gpu clock"&&unit=="mhz"&&value is >0 and <=20000)result=result with {GpuMHz=value};
                if(type==5&&name is "gpu power" or "gpu total board power"&&unit=="w"&&value<=3000)result=result with {GpuW=value};
                if(type==7&&name=="gpu core load"&&unit=="%"&&value<=100)result=result with {GpuLoad=value};
                if(type==8&&name is "performance limit - thermal" or "gpu thermal throttling"&&value is 0 or 1)
                    result=result with {GpuLimited=result.GpuLimited==true||value==1};
            }
        }
        return v.ReadInt64(12)==stamp?result:source;
    }
}
