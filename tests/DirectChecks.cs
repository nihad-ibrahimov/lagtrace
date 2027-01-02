using LagTrace;
using System.Diagnostics;
using LibreHardwareMonitor.Hardware;

internal static class DirectChecks {
    static void Check(bool value,string message) {
        if(!value)throw new Exception("Direct sensors: "+message);
    }
    internal static ThermalSample RxSample(int second,double? edge=65,double? junction=82)=>
        RadeonThermals.Map(new(second,CpuMHz:3740),[
            (SensorType.Temperature,"GPU Core",edge),(SensorType.Temperature,"GPU Hot Spot",junction),
            (SensorType.Temperature,"GPU Memory",96),(SensorType.Temperature,"GPU VR SoC",105),
            (SensorType.Clock,"GPU Core",2460),(SensorType.Load,"GPU Core",91),
            (SensorType.Fan,"GPU Fan",1410),(SensorType.Power,"GPU Package",173.5),
            (SensorType.SmallData,"GPU Memory Total",12288),(SensorType.SmallData,"GPU Memory Used",6144)]);
    public static void Run() {
        Check(RadeonThermals.Rank("AMD Radeon RX 6700 XT")>RadeonThermals.Rank("AMD Radeon(TM) Graphics"),"prefer RX over APU");
        var rx=new CpuHeat(58,61).Apply(RxSample(0));
        Check(rx is {Radeon:true,NativeHot:true,GpuC:65,GpuHot:82,Spread:17,GpuLoad:91,GpuW:173.5,GpuRpm:1410,
            GpuMHz:2460,Vram:50,CpuC:58,GpuLimited:null}&&rx.Valid(1),"RX 6700 XT simulated sensor set");
        double?[] temperatures=[null,double.NaN,double.NegativeInfinity,-5,0,1,56.2,75,90,150,151,double.PositiveInfinity];
        foreach(var edge in temperatures)foreach(var hot in temperatures) {
            var mapped=RxSample(0,edge,hot);
            bool coreValid=edge is >0 and <=150;
            bool hotValid=hot is >0 and <=150&&(!coreValid||hot>=edge);
            Check(mapped.Valid(1)&&mapped.GpuC.HasValue==coreValid&&mapped.NativeHot==hotValid&&
                mapped.GpuHot.HasValue==hotValid&&mapped.Spread.HasValue==(coreValid&&hotValid),
                $"Radeon pair {edge}/{hot}");
        }
        Console.WriteLine("144 Radeon temperature combinations passed.");
        Check(RadeonThermals.Map(new(0),[(SensorType.Temperature,"GPU Memory",77),(SensorType.Temperature,"GPU Core",60)])
            is {GpuC:60,GpuHot:null,NativeHot:false,Spread:null},"VRAM is not a hotspot");
        Check(RadeonThermals.Map(new(0),[(SensorType.Temperature,"GPU Junction",84),(SensorType.Fan,"GPU Fan",0)])
            is {GpuC:null,GpuHot:84,Spread:null,GpuRpm:0},"junction only and idle fan");
        Check(RadeonThermals.Map(new(0),[(SensorType.Temperature,"GPU Core",70),(SensorType.Temperature,"GPU Hot Spot",25),
            (SensorType.Load,"GPU Core",200),(SensorType.Clock,"GPU Core",double.NaN),(SensorType.Power,"GPU Package",-1),
            (SensorType.SmallData,"GPU Memory Total",12288),(SensorType.SmallData,"GPU Memory Used",14000)])
            is {GpuHot:null,GpuLoad:null,GpuMHz:null,GpuW:null,Vram:null},"discard invalid Radeon sensors");
        Console.WriteLine("Radeon simulated RX 6700 XT, hybrid selection, missing junction and invalid readings passed.");
        var heat=CpuHeat.Select([("CPU Package",67),("P-Core #1",61),("E-Core #4",72),("Core Max",95),
            ("Core Average",85),("P-Core #1 Distance to TjMax",93),("Core #7",double.NaN)]);
        Check(heat is {Package:67,Hottest:72},"current cores only");
        Check(CpuHeat.Select([("Core Max",95),("Core #1",null)]).Hottest==null,"no stale max");
        Check(CpuHeat.Select([("Core (Tctl/Tdie)",73.2)]).Hottest==null,"package is not a core");
        Check(CpuHeat.Decode(heat.Encode())==heat&&!CpuHeat.Decode([255,255,255,255]).Any&&
            !CpuHeat.Decode([20,0]).Any,"bounded pipe readings");
        Check(heat.Apply(new(0,CpuC:90,CoreMax:93,SharedLive:true)) is
            {CpuC:67,CoreMax:72,DirectCore:true,DirectPackage:true},"direct CPU priority");
        Check(NvidiaThermals.Supported("nvidia geforce rtx 4060 laptop gpu")&&
            NvidiaThermals.Supported("GeForce RTX 3070 Ti")&&!NvidiaThermals.Supported("NVIDIA GeForce RTX 5090")&&
            !NvidiaThermals.Supported("other"),"known layouts only");
        Check(NvidiaThermals.Pair(54*256,62*256,54) is (54,62)&&NvidiaThermals.Pair(54*256,44*256,54)==null&&
            NvidiaThermals.Pair(54*256,255*256,54)==null&&NvidiaThermals.Pair(54*256,62*256,70)==null,"GPU ranges and identity");
        Check(DriveThermals.Solid(17,null)&&DriveThermals.Solid(11,false)&&
            !DriveThermals.Solid(11,true)&&!DriveThermals.Solid(7,false),"no spinning or USB disks");
        byte[] desc=new byte[56];desc[0]=40;desc[4]=56;desc[12]=2;desc[24]=1;desc[26]=90;desc[42]=41;
        Check(DriveThermals.Primary(desc)==41,"composite only");
        desc[42]=0;
        Check(DriveThermals.Primary(desc)==null&&DriveThermals.Primary(desc.AsSpan(0,39))==null,"invalid SSD");
        byte[] log=new byte[560];log[0]=48;log[4]=48;log[8]=3;log[12]=2;log[24]=40;log[29]=2;
        BitConverter.TryWriteBytes(log.AsSpan(49),(ushort)311);
        Check(DriveThermals.Smart(log)==38,"Kelvin to Celsius");
        log[27]=127;
        Check(DriveThermals.Smart(log)==null,"invalid log length");
        int polls=0;
        var cache=new DriveThermals();
        int? Read()=>++polls==1?38:null;
        Check(cache.Read(0,Read)==38&&cache.Read(9999,Read)==38&&polls==1&&
            cache.Read(10000,Read)==null&&cache.Read(39999,Read)==null&&polls==2,"bounded SSD polling and no stale fallback");
        Console.WriteLine("Direct CPU, GPU, SSD, missing sensors, cache and malformed data passed.");
    }
    public static async Task Bench() {
        using var sensor=new ThermalSensors();
        var warm=sensor.Read(0,false);
        using var p=Process.GetCurrentProcess();
        var cpu=p.TotalProcessorTime;var timer=Stopwatch.StartNew();
        int native=0,ssd=0;
        double worst=0;
        for(int i=1;i<=15;i++) {
            await Task.Delay(2000);
            var start=Stopwatch.GetTimestamp();
            var sample=sensor.Read(i*2,false);
            worst=Math.Max(worst,Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            if(sample.SharedLive)throw new Exception("Shared source active");
            if(sample.NativeHot)native++;
            if(sample.DirectSsd)ssd++;
        }
        p.Refresh();
        Console.WriteLine($"Direct only · GPU hot spot {native}/15 · SSD {ssd}/15 · CPU {(p.TotalProcessorTime-cpu).TotalSeconds*100/timer.Elapsed.TotalSeconds/Environment.ProcessorCount:0.000}% · worst read {worst:0.0} ms");
    }
}
