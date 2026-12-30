namespace LagTrace;

public record Period(int Count,int Checks,int Stalls,int Light,double Memory,int Launches,double Launch) {
    public static Period Of(IEnumerable<Day> days) {
        var a=days.ToArray();
        return new(a.Length,a.Sum(d=>d.Checks),a.Sum(d=>d.Stalls),a.Sum(d=>d.Light),a.Sum(d=>d.Memory),
            a.Sum(d=>d.Launches),a.Sum(d=>d.LaunchTime));
    }
    public double? Rate=>Checks<900?null:Stalls*3600d/Checks;
    public double? Ram=>Light<60?null:Memory/Light;
    public double? Startup=>Launches<3?null:Launch/Launches;
}
public partial class MainWindow {
    void ShowTrends() {
        Lead(Section.Trends,"30-day trends","Compare two 15-day periods. Missing days are excluded. Different workloads can change the averages.");
        var today=DateOnly.FromDateTime(DateTime.Now);
        var days=engine.Data.Days.Where(x=>x.Date<=today&&x.Date>=today.AddDays(-29)).OrderBy(x=>x.Date).ToList();
        var first=Period.Of(days.Where(d=>d.Date<today.AddDays(-14)));
        var second=Period.Of(days.Where(d=>d.Date>=today.AddDays(-14)));
        var pnl=Card("Is this PC slowing down?",$"{first.Count} earlier days   ·   {second.Count} recent days   ·   A dash means too few checks.");
        string Format(double? x,string unit)=>x is double value?$"{value:0.##}{unit}":"—";
        void Row(string metric,double? a,double? b,string unit) {
            var label=Text(metric,15,Ink,true);label.Margin=new(0,11,0,0);pnl.Children.Add(label);
            var diff=b-a;
            Tiles(pnl,("Earlier",Format(a,unit),Ink),("Recent",Format(b,unit),Ink),
                ("Change",(diff>0?"+":"")+Format(diff,unit),diff>0?Chart.Colors[2]:diff<0?Accent:Slate));
        }
        Row("Foreground stalls",first.Rate,second.Rate," / h");
        Row("Memory with CPU below 10%",first.Ram,second.Ram,"%");
        Row("First response after launch",first.Startup,second.Startup," s");
        pnl.Children.Add(Text("Each period needs 15 minutes of checks for stall rates, 60 light-load samples for memory and three launches for first response. Memory changes are in percentage points.",13,Slate));
        var list=Card("Daily history","Only days with observations are listed. First response includes time until focus.");
        if(days.Count==0)list.Children.Add(Text("Waiting for the first foreground check."));
        foreach(var day in days.AsEnumerable().Reverse()) {
            var p=Period.Of([day]);
            Item(list,$"{day.Date:MMM d}    ·    {TimeLost(p.Checks)} observed",
                $"{p.Stalls} stalls   ·   Light-load memory {Format(p.Ram,"%")}   ·   First response {Format(p.Startup," s")}");
        }
    }
    int queryId;
    internal Task? DeviceTask {get;private set;}
    void ShowDevice() {
        Lead(Section.Device,"Power & recovery","Read local counters and selected Windows event IDs. No event messages or file paths are collected.");
        int id=++queryId;
        var frames=engine.Frames.ToArray();
        var current=frames.LastOrDefault();
        var power=Card("Thermal & power",current==null?"Waiting for samples.":$"Last check   {When(current.At)}   ·   {Signals.Power(current.Power)}"+(current.Saver?"   ·   Energy saver on":""));
        var gpu=Text("Checking GPU activity…",15,Accent,true);
        power.Children.Add(gpu);
        var hz=frames.Where(f=>f.Frequency.HasValue).ToList();
        if(hz.Count>0) {
            var max=hz.Max(f=>f.Frequency);
            Item(power,$"CPU frequency    {hz[^1].Frequency:0} MHz",$"Recent range   {hz.Min(f=>f.Frequency):0} – {max:0} MHz");
            if(hz.Count(f=>f.Cpu>=70&&f.Frequency<max*.7)>=3)
                power.Children.Add(Text("Clock dips under load. Check the power plan and cooling. A frequency dip alone cannot confirm overheating.",13,Chart.Colors[2]));
        } else power.Children.Add(Text("CPU frequency unavailable.",13,Slate));
        var plugged=engine.Data.Days.SelectMany(d=>d.Apps.Values).ToList();
        var ac=Exposure.Sum(plugged.Select(p=>p.Sources[1]));
        var battery=Exposure.Sum(plugged.Select(p=>p.Sources[2]));
        string PowerRate(Exposure p)=>p.Checks>=300?$"{p.Rate():0.#} stalls/h":$"{p.Checks} / 300 checks";
        Tiles(power,("AC power",PowerRate(ac),Ink),("Battery",PowerRate(battery),Ink));
        power.Children.Add(Text("Power rates cover all observed apps. Firmware limit events are shown below when available. Open Thermal for live sensor readings.",13,Slate));
        var box=Card("Black box","Last seven days   ·   Event times are when Windows logged them. Some errors appear only after restart.");
        var status=Text("Reading Windows events…",14,Slate);
        box.Children.Add(status);
        var prior=engine.Data.PreviousBoot;
        DeviceTask=LoadDevice(id,power,gpu,box,status,prior);
    }
    async Task LoadDevice(int id,StackPanel power,TextBlock gpu,StackPanel box,TextBlock status,Checkpoint? prior) {
        var empty=new DiagnosticsLog([],false);
        var log=preview?Task.FromResult(empty):Task.Run(Hardware.Events);
        var usage=preview?null:await Task.Run(Hardware.Gpu);
        var snapshot=await log;
        if(id!=queryId||closing||section!=Section.Device)return;
        gpu.Text=usage is double v?$"Busiest GPU engine    {v:0.#}%   ·   On demand":"GPU counter unavailable";
        if(snapshot.Items.Any(x=>x.Code is 37 or 86))
            power.Children.Add(Text("Windows logged a firmware limit or thermal shutdown. Review the times below.",13,Chart.Colors[2]));
        if(prior!=null) {
            string cpu=$"CPU {prior.Cpu:0}%   ·   RAM {prior.Memory:0}%"+(prior.Disk is double d?$"   ·   Disk {d:0}%":"");
            Item(box,"Last saved reading before a previous boot",$"{When(prior.At)}   ·   {cpu}");
            if(snapshot.Items.Any(x=>Hardware.Related(x,prior,Hardware.Boot)))
                box.Children.Add(Text("Windows also reported an unexpected restart near this boot. The last saved reading may predate the failure.",13,Chart.Colors[2]));
        } else box.Children.Add(Text("No reading from a previous boot is available yet.",13,Slate));
        status.Text=snapshot.Partial?"Partial results. A log was restricted or the scan limit was reached.":
            snapshot.Items.Length==0?"No matching events found.":$"{CountText(snapshot.Items.Length,"event")} found   ·   Showing up to 15";
        foreach(var ev in snapshot.Items.Take(15))Item(box,ev.Kind,$"{When(ev.At)}   ·   Event {ev.Code}",color:ev.Code is 41 or 86 or 6008?Alert:Ink);
    }
}
