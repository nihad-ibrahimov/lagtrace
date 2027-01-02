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
        v.Write(40,18);
        Reading(11,0,1,"P-core 1","°C",87);
        Reading(12,0,1,"Core Max","°C",93);
        Reading(13,0,1,"Core 0 Distance to TjMAX","°C",112);
        Reading(14,1,1,"GPU Hot Spot Temperature","°C",91);
        Reading(15,1,1,"GPU Memory Junction Temperature","°C",104);
        Reading(16,0,8,"Core Power Limit Exceeded","Yes/No",1);
        Reading(17,1,8,"Performance Limit - Power","Yes/No",1);
        var hot=ThermalSensors.Shared(v,empty,true,now);
        Check(hot is {CoreMax:93,GpuHot:91,Spread:17,CpuPowerCap:true,GpuPowerCap:true},"hot readings and exclusions");
        var nv=empty with {GpuC=61};
        Name(336,"GPU [#1]: AMD Radeon RX 6700 XT");
        var rx=nv with {Radeon=true};
        Check(ThermalSensors.Shared(v,rx,false,now,"amd radeon rx 6700 xt") is {GpuC:74,GpuHot:91,SharedHot:true,Spread:17},"same Radeon fallback pair");
        Check(ThermalSensors.Shared(v,rx,false,now,"amd radeon rx 6750 xt") is {GpuC:61,GpuHot:null},"wrong Radeon");
        var nativeRx=rx with {GpuHot=79,NativeHot=true,GpuLoad=94};
        Check(ThermalSensors.Shared(v,nativeRx,false,now,"amd radeon rx 6700 xt") is {GpuC:61,GpuHot:79,SharedHot:false,GpuLoad:94,GpuMHz:1900},"direct Radeon priority");
        Reading(5,1,1,"GPU Temperature","°C",0);
        Check(ThermalSensors.Shared(v,rx,false,now,"amd radeon rx 6700 xt") is {GpuC:61,GpuHot:null,SharedHot:false},"no mixing timestamps");
        Reading(5,1,1,"GPU Temperature","°C",74);
        Reading(14,1,1,"GPU Hot Spot Temperature","°C",68);
        Check(ThermalSensors.Shared(v,rx,false,now,"amd radeon rx 6700 xt") is
            {GpuC:61,GpuHot:null,SharedHot:false,Spread:null},"reject inverted pair without overwriting direct Radeon");
        Reading(14,1,1,"GPU Hot Spot Temperature","°C",91);
        Name(600,"GPU [#0]: AMD Radeon RX 6700 XT");
        Check(ThermalSensors.Shared(v,rx,false,now,"amd radeon rx 6700 xt") is
            {GpuC:61,GpuHot:null,GpuMHz:null,GpuW:null,GpuLoad:null},"ambiguous Radeon adapters");
        Name(600,"Mainboard");
        Name(336,"GPU [#1]: NVIDIA GeForce RTX 4060 Laptop GPU");
        Check(ThermalSensors.Shared(v,nv,false,now,"nvidia geforce rtx 4060 laptop gpu") is {GpuC:74,GpuHot:91,Spread:17},"same NVIDIA adapter");
        Check(ThermalSensors.Shared(v,nv,false,now,"other").GpuHot==null,"hybrid laptop guard");
        Name(600,"GPU [#0]: NVIDIA GeForce RTX 4060 Laptop GPU");
        Check(ThermalSensors.Shared(v,nv,false,now,"nvidia geforce rtx 4060 laptop gpu").GpuHot==null,"two identical GPUs");
        Check(ThermalSensors.Shared(v,nv,true,now+16)==nv,"no stale hotspot");
        Name(600,"S.M.A.R.T.: Example NVMe SSD");v.Write(40,21);
        Reading(18,2,1,"Drive Temperature","°C",51);
        Reading(19,2,1,"Drive Temperature 2","°C",79);
        Reading(20,2,1,"Drive Temperature","°F",90);
        var merged=ThermalSensors.Shared(v,nv,false,now,"nvidia geforce rtx 4060 laptop gpu");
        Check(merged is {SharedLive:true,SharedHot:true,SsdC:51,CoreMax:93,GpuHot:91},"live SSD and both hot readings");
        var direct=nv with {GpuHot=74,NativeHot=true,SsdC=39,DirectSsd=true};
        Check(ThermalSensors.Shared(v,direct,false,now,"nvidia geforce rtx 4060 laptop gpu") is
            {GpuC:61,GpuHot:74,SharedHot:false,SsdC:39},"direct sensors before fallback");
        Name(600,"S.M.A.R.T.: Example_123 (C:)");
        Check(ThermalSensors.Shared(v,nv,false,now).SsdC==null,"unknown HDD ignored");
        Check(ThermalSensors.Shared(v,nv,false,now,null,["example123"]).SsdC==51,"recognized NVMe model");
        Check(ThermalSensors.Shared(v,nv,false,now,null,["example1234"]).SsdC==null,"no partial matching");
        Name(600,"Drive: SSD");Reading(18,2,1,"Drive Temperature","°C",double.NaN);
        Check(ThermalSensors.Shared(v,nv,false,now).SsdC==null,"invalid controller and unit");
        v.Write(40,11);
        Check(ThermalSensors.Shared(v,nv,false,now) is {CoreMax:null,GpuHot:null,CpuC:88.2},"package is not hotspot");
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
        Check(csv.All(line=>line.Split(',').Length==38)&&csv[1].Contains(",88.2,3500,57,3450,True,74,")&&csv[2].EndsWith(ThermalSample.Blanks),"CSV alignment");
        Console.WriteLine("Thermal Detective: flags, shared sensors, stale data, clocks, load changes, FPS windows and CSV passed.");
    }
}
