using LagTrace;
using System.Diagnostics;
using System.Text.Json;

internal static class DriverChecks {
    static void Check(bool value,string reason) {
        if(!value)throw new Exception("Driver scan: "+reason);
    }
    public static void Run() {
        var d=new DriverTotals();
        long t=Stopwatch.Frequency;
        d.Sample(0x1000,false,0.25,t);
        d.Sample(0x1001,false,0.75,2*t);
        d.Sample(0x1001,false,0.50,3*t);
        d.Sample(0x1001,true,0.95,4*t);
        d.Sample(0x2000,false,1.5,5*t);
        d.Sample(0x2001,false,0.3,6*t);
        d.Sample(0x3000,false,0.3,7*t);
        d.Sample(0,false,0.3,8*t);
        d.Sample(0x1001,false,double.NaN,t);
        d.Sample(0x1001,false,-1,t);
        d.Loaded(0x1000,2,@"C:\Example\Device.SYS");
        d.Loaded(0x1000,2,@"C:\Example\Device.SYS");
        d.Loaded(0x2000,1,"ndis.sys");
        d.Loaded(0x3000,10,"one.sys");
        d.Loaded(0x3000,10,"two.sys");
        d.Loaded(0x2001,1,"ignore.dll");
        var r=d.Finish(3);
        Check(r is {Lost:3,Events:8,Unknown:3,Hits.Length:3},"counts and ambiguous ranges");
        Check(r.Hits[0] is {Module:"ndis.sys",Framework:true,PeakUs:1500},"shared Windows host");
        Check(r.Hits[1] is {Kind:"ISR",Count:1,PeakUs:950},"separate ISR");
        Check(r.Hits[2] is {Module:"device.sys",Framework:false,Kind:"DPC",Count:3,TotalUs:1500,PeakUs:750},"aggregate callbacks");
        Check(r.Second(r.Hits[2],t,2)==1&&r.Second(r.Hits[2],t,1)==null&&r.Second(r.Hits[2],3*t,5)==null,"capture boundaries");
        string json=JsonSerializer.Serialize(r);
        Check(!json.Contains("Example")&&!json.Contains("Address"),"no paths or addresses");
        var copy=JsonSerializer.Deserialize<DriverReport>(json)!;
        Check(copy.Peaks().Any(h=>h.PeakQpc==t&&h.PeakUs==250)&&copy.Windows.Length==5,"early peak preserved");
        for(int i=1;i<200;i++)d.Sample(0x1000,false,1,i*t);
        Check(d.Finish(0).Windows.Length<=80,"bounded event timeline");
        Check(new DriverTotals().Finish(0).Hits.Length==0,"empty trace");
    }
}
