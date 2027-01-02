namespace LagTrace;

// Null means the device didn't report this channel. Never infer a hardware flag from a temperature.
internal sealed record ThermalSample(int Second,double? CpuC=null,double? CpuMHz=null,double? CpuW=null,
    double? CpuRpm=null,bool? CpuLimited=null,double? GpuC=null,double? GpuMHz=null,double? GpuW=null,
    double? GpuRpm=null,double? GpuFanPercent=null,bool? GpuLimited=null,double? GpuLoad=null,
    double? CoreMax=null,double? GpuHot=null,double? BusyCore=null,int? CoreIndex=null,
    double? VramMiB=null,double? CapacityMiB=null,bool? GpuPowerCap=null,bool? CpuPowerCap=null,
    int Supply=0,bool? Saver=null,double? SsdC=null,bool SharedLive=false,bool SharedHot=false,
    bool DirectPackage=false,bool DirectCore=false,bool NativeHot=false,bool DirectSsd=false,bool Radeon=false) {
    public double? Spread=>GpuHot>=GpuC?Math.Round(GpuHot.Value-GpuC.Value,1):null;
    public double? Vram=>CapacityMiB>0&&VramMiB<=CapacityMiB?100*VramMiB/CapacityMiB:null;
    public bool Valid(int length)=>Second>=0&&Second<length&&CpuC is null or >0 and <=150&&GpuC is null or >0 and <=150&&
        SsdC is null or >0 and <=150&&CoreMax is null or >0 and <=150&&GpuHot is null or >0 and <=150&&
        BusyCore is null or >=0 and <=100&&CoreIndex is null or >=0 and <65536&&Supply is >=0 and <=2&&
        VramMiB is null or >=0 and <=1048576&&CapacityMiB is null or >0 and <=1048576&&!(VramMiB>CapacityMiB)&&
        CpuMHz is null or >0 and <=20000&&GpuMHz is null or >0 and <=20000&&
        CpuW is null or >=0 and <=3000&&GpuW is null or >=0 and <=3000&&
        CpuRpm is null or >=0 and <=60000&&GpuRpm is null or >=0 and <=60000&&
        GpuFanPercent is null or >=0 and <=200&&GpuLoad is null or >=0 and <=100;
    public const string Columns=",CpuTempC,CpuMHz,CpuWatts,CpuFanRPM,CpuThermalLimit,GpuTempC,GpuMHz,GpuWatts,GpuFanRPM,GpuFanPercent,GpuThermalLimit,GpuLoadPercent,HottestCoreC,GpuHotspotC,GpuDeltaC,BusiestThreadPercent,LogicalCpu,UsedMiB,TotalMiB,GpuPowerCap,CpuPowerCap,PowerSource,Saver,HottestSsdC";
    public static readonly string Blanks=new(',',Columns.Count(c=>c==','));
    public string Csv(Func<double?,string> cell)=>string.Join(",",cell(CpuC),cell(CpuMHz),cell(CpuW),cell(CpuRpm),
        CpuLimited,cell(GpuC),cell(GpuMHz),cell(GpuW),cell(GpuRpm),cell(GpuFanPercent),GpuLimited,cell(GpuLoad),cell(CoreMax),
        cell(GpuHot),cell(Spread),cell(BusyCore),CoreIndex,cell(VramMiB),cell(CapacityMiB),GpuPowerCap,CpuPowerCap,
        Supply==0?"":Signals.Power(Supply),Saver,cell(SsdC));
}
internal sealed record ClockDrop(int Second,double Before,double After) {
    internal double Loss=>100*(1-After/Before);
}
internal sealed record PerformanceChange(double First,double Last) {
    internal double Percent=>100*(Last/First-1);
}
internal static class ThermalDetective {
    static double Median(double[] values) {
        Array.Sort(values);
        return (values[(values.Length-1)/2]+values[values.Length/2])/2;
    }
    // Require a stable recent baseline and three consecutive reduced clocks at comparable load.
    // A change can be power management, even if it coincides with a slow frame.
    public static ClockDrop? Drop(GameReport report,bool gpu) {
        ClockDrop? worst=null;
        var readings=report.Thermals;
        var clocks=new double[8];var loads=new double[8];
        int count=0,last=-10;
        for(int i=0;i<readings.Length;i++) {
            var s=readings[i];
            var clock=gpu?s.GpuMHz:s.CpuMHz;
            var load=gpu?s.GpuLoad:report.Points[s.Second].Cpu;
            if(s.Second-last>4||clock==null||load is null or <20)count=0;
            last=s.Second;
            if(clock==null||load is null or <20)continue;
            if(count==8) {
                Array.Copy(clocks,1,clocks,0,7);Array.Copy(loads,1,loads,0,7);count--;
            }
            clocks[count]=clock.Value;loads[count++]=load.Value;
            if(count<8||loads.Max()-loads.Min()>15)continue;
            var baseline=Median(clocks[..5]);
            if(clocks.Take(5).Any(c=>Math.Abs(c-baseline)>.1*baseline)||clocks.Skip(5).Any(c=>c>.85*baseline))continue;
            var change=new ClockDrop(readings[i-2].Second,baseline,Median(clocks[5..]));
            if(worst==null||change.Loss>worst.Loss)worst=change;
        }
        return worst;
    }

    public static PerformanceChange? Compare(GameReport report) {
        var points=report.Points;
        const int window=300;
        if(points.Length<2*window)return null;
        var first=points.Take(window).Select(p=>p.Fps).OfType<double>().Where(f=>f>0).ToArray();
        var last=points.TakeLast(window).Select(p=>p.Fps).OfType<double>().Where(f=>f>0).ToArray();
        if(first.Length<window*.8||last.Length<window*.8)return null;
        return new(Median(first),Median(last));
    }
}
