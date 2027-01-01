using System.ComponentModel;
using System.Text.Json;
namespace LagTrace;

public partial class MainWindow {
    CancellationTokenSource? driverCancel;
    DriverReport? lastScan;
    StackPanel? driverCard;
    DateTimeOffset driverStarted;
    long driverClock;
    bool expandDrivers;
    string scanState="";
    internal Func<CancellationToken,Action,Task<DriverReport>>? DriverProbe {get;init;}
    DateTimeOffset AtDriverPeak(DriverHit hit)=>driverStarted.AddSeconds((hit.PeakQpc-driverClock)/(double)Stopwatch.Frequency);

    void DriverControls(Panel parent) {
        driverCard=ReportCard(parent,new(16,11,16,11));
        DrawDrivers();
    }
    void DrawDrivers() {
        if(driverCard is not {} body||closing)return;
        body.Children.Clear();
        var header=new DockPanel();
        var start=ActionButton(driverCancel!=null?"Cancel scan":"Scan drivers · 15 s",()=>{
            if(driverCancel!=null)driverCancel.Cancel();
            else RunDriverScan();
        });
        start.IsEnabled=Active&&!installing;
        RightSide(header,start);
        header.Children.Add(IconLine(PulseGlyph,"Driver latency",pingBlue,16));
        body.Children.Add(header);
        if(scanState!=""||lastScan==null) {
            body.Children.Add(Text(scanState!=""?scanState:"Reproduce a stutter during the scan. Windows approval required.",13,Slate));
            return;
        }
        var scan=lastScan;
        if(scan.Error!=null){body.Children.Add(Text(scan.Error,13,gatewayGold));return;}
        if(scan.Hits.Length==0) {
            body.Children.Add(Text(scan.Events==0?"No callbacks recorded.":"No driver could be mapped.",13,Slate));return;
        }
        var results=new StackPanel();
        // Keep the top five and the first non-framework result visible on busy systems.
        IEnumerable<DriverHit> visible=scan.Hits;
        if(!expandDrivers&&scan.Hits.Length>6) {
            var first=scan.Hits.Take(5).ToArray();
            visible=first.Append(first.All(h=>h.Framework)?scan.Hits.Skip(5).FirstOrDefault(h=>!h.Framework)??scan.Hits[5]:scan.Hits[5]);
        }
        foreach(var hit in visible) {
            var row=new DockPanel{Margin=new(0,3,0,1)};
            RightSide(row,Text($"{hit.PeakUs:N1} µs   ·   {hit.Count:N0} calls",13,Ink));
            var name=Text($"{hit.Module}   {hit.Kind}"+(hit.Framework?"  ·  shared":""),13,hit.Framework?Slate:pingBlue,true);
            row.Children.Add(name);
            row.ToolTip=$"{AtDriverPeak(hit):HH:mm:ss.fff} peak   ·   {hit.TotalUs/1000:N2} ms cumulative"+
                (hit.Framework?"\nWindows framework. The underlying device may differ.":"");
            results.Children.Add(row);
        }
        body.Children.Add(results);
        if(scan.Hits.Length>6) {
            var toggle=Segment(expandDrivers?"Show fewer  ▴":$"Show top {scan.Hits.Length}  ▾",()=>{expandDrivers=!expandDrivers;DrawDrivers();});
            toggle.Foreground=pingBlue;toggle.HorizontalAlignment=HorizontalAlignment.Left;
            body.Children.Add(toggle);
        }
        var info=Text($"{driverStarted:HH:mm:ss}   ·   {scan.Events:N0} events   ·   {scan.Unknown:N0} unmapped   ·   {(scan.Lost<0?"?":scan.Lost.ToString("N0"))} lost",12,Slate);
        info.Margin=new(0,6,0,0);body.Children.Add(info);
        body.Children.Add(Text("Shared modules serve multiple devices. Peaks alone do not prove cause.",12,Slate));
    }
    async void RunDriverScan() {
        if(driverCancel!=null||!Active||installing)return;
        using var stop=new CancellationTokenSource();
        driverCancel=stop;expandDrivers=false;scanState="Waiting for Windows…";lastScan=null;DrawDrivers();
        void Started(){
            driverStarted=DateTimeOffset.Now;driverClock=Stopwatch.GetTimestamp();
            scanState="Recording DPC and ISR events…";DrawDrivers();
        }
        try {
            var result=await (DriverProbe==null?DriverScan.Start(stop.Token,Started):DriverProbe(stop.Token,Started));
            stop.Token.ThrowIfCancellationRequested();
            lastScan=result;scanState="";
        }catch(OperationCanceledException){scanState=stop.IsCancellationRequested?"Scan cancelled.":"Scan timed out.";}
        catch(Win32Exception ex) when(ex.NativeErrorCode==1223){scanState="Windows approval declined.";}
        catch(Exception e) when(e is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or JsonException) {
            scanState="No trace available. Check Windows permissions.";
        }finally {driverCancel=null;DrawDrivers();}
    }

    // Only match the same in-memory capture. A later test cannot diagnose an earlier session.
    void DriverOverlap(Panel panel,GameReport report,GamePlot plot,FrameworkElement chart) {
        if(lastScan==null||report.CaptureClock==0||report.Frames==0)return;
        var candidate=lastScan.Peaks().Select(h=>(Hit:h,At:lastScan.Second(h,report.CaptureClock,report.Points.Length)))
            .FirstOrDefault(p=>p.At is int i&&report.Points[i].Hitches>0);
        if(candidate.At is not int at)return;
        var body=ReportCard(panel,new(16,10,16,10));var row=new DockPanel();
        var jump=Segment(Duration(at)+"  →",()=>{plot.Select(at,report.Points.Length>15?15:0);plot.Focus();chart.BringIntoView();});
        jump.Foreground=Accent;RightSide(row,jump);
        row.Children.Add(Text($"At a hitch   ·   {candidate.Hit.Module}   ·   {candidate.Hit.Kind} {candidate.Hit.PeakUs:0.#} µs",14,Ink,true));
        body.Children.Add(row);
        body.Children.Add(Text("Same second. A callback alone cannot establish the cause.",12,Slate));
    }
}
