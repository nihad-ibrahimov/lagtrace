using LibreHardwareMonitor.Hardware;

namespace LagTrace;

// The GPU-only backend uses AMD's display driver. It does not need the CPU
// helper, a PawnIO install or an elevated process.
internal sealed class RadeonThermals : IDisposable {
    readonly Computer computer=new(){IsGpuEnabled=true};
    IHardware? device;
    int failures;
    internal string? Name {get;private set;}

    internal static int Rank(string name) {
        if(name.Contains("Radeon RX ",StringComparison.OrdinalIgnoreCase))return 2;
        if(name.Contains("Radeon Pro ",StringComparison.OrdinalIgnoreCase))return 1;
        return 0;
    }
    internal static RadeonThermals? Open() {
        // Skip GPU enumeration on machines without the AMD display library.
        if(!File.Exists(Path.Combine(Environment.SystemDirectory,"atiadlxx.dll")))return null;
        var reader=new RadeonThermals();
        try {
            reader.computer.Open();
            reader.device=reader.computer.Hardware.Where(h=>h.HardwareType==HardwareType.GpuAmd)
                .OrderByDescending(h=>Rank(h.Name)).FirstOrDefault();
            if(reader.device!=null) {
                var name=reader.device.Name.Trim().ToLowerInvariant();
                reader.Name=name.Length is >0 and <=128?name:null;
                return reader;
            }
        } catch(Exception) { /* Missing or incompatible vendor components. */ }
        reader.Dispose();
        return null;
    }

    internal ThermalSample Read(ThermalSample sample) {
        if(device==null)return sample with {Radeon=true};
        try {
            device.Update();
            var result=Map(sample,device.Sensors.Select(s=>(s.SensorType,s.Name,(double?)s.Value)));
            failures=0;
            return result;
        } catch(Exception) {
            if(++failures>=3)Dispose();
            return sample with {Radeon=true};
        }
    }

    internal static ThermalSample Map(ThermalSample sample,IEnumerable<(SensorType Type,string Name,double? Value)> readings) {
        double? edge=null,hot=null,clock=null,load=null,fan=null,power=null,total=null,used=null;
        foreach(var (type,name,reading) in readings) {
            if(reading is not double v||!double.IsFinite(v)||v<0)continue;
            double n=Math.Round(v,1);
            switch(type,name) {
                case (SensorType.Temperature,"GPU Core") when n is >0 and <=150:edge=n;break;
                case (SensorType.Temperature,"GPU Hot Spot" or "GPU Junction") when n is >0 and <=150:hot=n;break;
                case (SensorType.Clock,"GPU Core") when n is >0 and <=20000:clock=n;break;
                case (SensorType.Load,"GPU Core") when n<=100:load=n;break;
                case (SensorType.Fan,"GPU Fan") when n<=60000:fan=n;break;
                case (SensorType.Power,"GPU Package") when n<=3000:power=n;break;
                case (SensorType.SmallData,"GPU Memory Used") when n<=1048576:used=n;break;
                case (SensorType.SmallData,"GPU Memory Total") when n is >0 and <=1048576:total=n;break;
            }
        }
        // Memory junction, VRM and SoC temperatures are not GPU hot spots.
        if(hot<edge)hot=null;
        if(used>total)used=null;
        return sample with {GpuC=edge,GpuHot=hot,NativeHot=hot!=null,Radeon=true,
            GpuMHz=clock,GpuLoad=load,GpuRpm=fan,GpuW=power,VramMiB=used,CapacityMiB=total};
    }

    public void Dispose() {
        device=null;
        try {computer.Close();} catch(Exception) { }
    }
}
