using LagTrace;
using System.Diagnostics;

internal static class DirectChecks {
    static void Check(bool value,string message) {
        if(!value)throw new Exception("Direct sensors: "+message);
    }
    public static void Run() {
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
