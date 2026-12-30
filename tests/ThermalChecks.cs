using System.IO.MemoryMappedFiles;
using System.Text;
using LagTrace;

internal static class ThermalChecks {
    static void Check(bool pass,string message) {
        if(!pass)throw new Exception("Thermal Detective: "+message);
    }
    public static void Run() {
        Check(ThermalSensors.ThermalFlag(0x1ff,0x8c)==false&&ThermalSensors.ThermalFlag(0x1ff,0x01)==false,"power and idle are not heat");
        Check(ThermalSensors.ThermalFlag(0x1ff,0x24)==true&&ThermalSensors.ThermalFlag(0x1ff,0x40)==true,"both hardware and software thermal limits");
        Check(ThermalSensors.ThermalFlag(4,0)==null,"unsupported flag stays unknown");
        using var map=MemoryMappedFile.CreateNew(null,8192);
        using var v=map.CreateViewAccessor();
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        v.Write(0,0x53695748);v.Write(4,2);v.Write(12,now);
        v.Write(20,64);v.Write(24,264);v.Write(28,3);
        v.Write(32,856);v.Write(36,316);v.Write(40,11);
        void Name(int start,string text) {
            byte[] bytes=Encoding.Latin1.GetBytes(text+"\0");v.WriteArray(start,bytes,0,bytes.Length);
        }
        Name(72,"CPU [#0]: Intel: DTS");Name(336,"GPU [#0]: AMD");Name(600,"Mainboard");
        void Reading(int i,int device,int type,string label,string unit,double value) {
            int at=856+316*i;v.Write(at,type);v.Write(at+4,device);
            Name(at+12,label);Name(at+268,unit);v.Write(at+284,value);
        }
        Reading(0,0,1,"CPU Package","°C",88.2);
        Reading(1,0,8,"Core 1 Thermal Throttling","Yes/No",1);
        Reading(2,0,8,"Core 2 Thermal Throttling","Yes/No",0);
        Reading(3,2,3,"CPU Fan","RPM",3450);
        Reading(4,0,5,"CPU Package Power","W",57);
        Reading(5,1,1,"GPU Temperature","°C",74);
        Reading(6,1,3,"GPU Fan","RPM",1400);
        Reading(7,1,6,"GPU Clock","MHz",1900);
        Reading(8,1,7,"GPU Core Load","%",80);
        Reading(9,1,5,"GPU Power","W",120);
        Reading(10,1,8,"Performance Limit - Thermal","Yes/No",0);
        var empty=new ThermalSample(0,CpuMHz:3650);
        var result=ThermalSensors.Shared(v,empty,true,now);
        Check(result is {CpuC:88.2,CpuLimited:true,CpuRpm:3450,CpuW:57,GpuRpm:1400,GpuC:74,GpuLimited:false,GpuLoad:80,GpuMHz:1900,GpuW:120},"read shared sensors");
        Check(ThermalSensors.Shared(v,empty,false,now).GpuC==null,"keep device identities separate");
        Check(ThermalSensors.Shared(v,empty,true,now+30)==empty,"stale map");
        v.Write(40,uint.MaxValue);
        Check(ThermalSensors.Shared(v,empty,true,now)==empty,"invalid map bounds");
        var data=new GameData(true);
        for(int i=0;i<600;i++){
            data.Add("test",i,i<300?10:12.5);data.SystemSample(i,50);
            if(i%2==0)data.AddThermal(result with {Second=i,CpuMHz=i<10?3500:2600,GpuMHz=i<10?2200:1500,GpuLoad=i<10?96:42});
        }
        data.AddThermal(new(599,CpuC:double.NaN));data.AddThermal(new(222,CpuC:83));
        var report=data.Report();
        Check(report.Thermals.Length==300&&report.Thermals.All(t=>t.Valid(600)),"reject invalid or out of order samples");
        Check(ThermalDetective.Drop(report,false) is {Second:10,Loss:>25},"sustained drop");
        Check(ThermalDetective.Drop(report,true)==null,"falling utilization");
        Check(ThermalDetective.Drop(report with {Thermals=report.Thermals.Take(7).ToArray()},false)==null,"brief dip");
        Check(ThermalDetective.Drop(report with {Thermals=report.Thermals.Where(t=>t.Second<10||t.Second>=30).ToArray()},false)==null,"gap in telemetry");
        Check(ThermalDetective.Compare(report) is {First:100,Last:80,Percent:<-19},"20% decline");
        Check(ThermalDetective.Compare(report with {Points=report.Points[..599]})==null,"short session");
        var missing=new GameData(true);missing.SystemSample(650,50);
        Check(ThermalDetective.Compare(missing.Report())==null,"no FPS");
        var csv=report.Export().ToArray();
        Check(csv.All(line=>line.Split(',').Length==24)&&csv[1].Contains(",88.2,3500,57,3450,True,74,")&&csv[2].EndsWith(new string(',',12)),"CSV alignment");
        Console.WriteLine("Thermal Detective: flags, shared sensors, stale data, clocks, load changes, FPS windows and CSV passed.");
    }
}
