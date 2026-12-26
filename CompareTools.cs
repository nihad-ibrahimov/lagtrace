using Microsoft.Win32;
namespace LagTrace;

public partial class MainWindow {
    void ShowBoot() {
        ToolPage(Section.Boot,"Startup detective","Only the first five minutes after Windows starts are measured. Timing includes sign-in.");
        var box=Card("Launch at sign-in","Optional for this Windows account. Opens this EXE in the tray. Keep the file in place while enabled.");
        const string run=@"Software\Microsoft\Windows\CurrentVersion\Run";
        string command="\""+Environment.ProcessPath+"\" --tray";
        var toggle=Control(box,"",()=>{});
        void Setting(bool change) {
            try {
                using var key=Registry.CurrentUser.OpenSubKey(run,change);
                var value=key?.GetValue("LagTrace");
                if(key==null||value!=null&&!Equals(value,command)){toggle.Content="Setting unavailable";toggle.IsEnabled=false;return;}
                bool enabled=value!=null;
                if(change&&!preview){
                    if(enabled)key.DeleteValue("LagTrace",false);
                    else key.SetValue("LagTrace",command);
                    enabled=!enabled;
                }
                toggle.Content=enabled?"Disable launch at sign-in":"Enable launch at sign-in";
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) {
                toggle.Content="Windows restricted this setting";toggle.IsEnabled=false;
            }
        }
        Setting(false);toggle.Click+=(_,_)=>Setting(true);
        var boots=engine.Data.Boots;
        var recent=Card("Startup history","A steady interval means 20 responding checks with CPU below 25% and disk below 35%. The first observed busy sample can follow the actual process launch.");
        if(boots.Count==0)recent.Children.Add(Text("No samples from the first five minutes yet. The next monitored startup can provide a baseline."));
        if(boots.Count>1&&boots[^1].Ready is int now&&boots[^2].Ready is int prior)
            recent.Children.Add(Text($"Steady interval reached {Math.Abs(now-prior)} s {(now<=prior?"earlier":"later")} than the previous recorded boot.",14,Accent));
        foreach(var b in boots.AsEnumerable().Reverse()) {
            Item(recent,When(b.Boot)+(b.Ready is int r?$"   ·   Steady by {r} s":"   ·   No steady interval observed"),
                $"Observed from second {b.First} to {b.Last}   ·   {b.Samples} samples");
            foreach(var p in b.Cost.OrderByDescending(p=>p.Value).Take(4))recent.Children.Add(Text(
                $"{p.Key}   ·   First busy at {b.Seen.GetValueOrDefault(p.Key)} s   ·   at least {p.Value/Math.Max(1,b.Samples):0.#}% mean CPU",13,Slate));
        }
    }
    void ShowTimeline() {
        ToolPage(Section.Timeline,"Change timeline","The last seven days. An event close to a stall may be unrelated.");
        var box=Card("System activity","Software times reflect detection. Windows times reflect when events were logged.");
        var status=Text("Reading local events…",14);box.Children.Add(status);
        int id=++queryId;
        _=Load();
        async Task Load(){
            var log=preview?new DiagnosticsLog([],false):await Task.Run(Hardware.Events);
            if(id!=queryId||section!=Section.Timeline||closing)return;
            var h=engine.Data;
            var rows=new List<(DateTimeOffset At,string Caption,string Note,Incident? Incident)>();
            foreach(var ev in log.Items)rows.Add((ev.At,ev.Kind,$"Windows event {ev.Code}",null));
            foreach(var c in h.Changes)rows.Add((c.Detected,c.Product+"   ·   "+c.Kind,c.Version,null));
            foreach(var i in h.Events.Where(x=>!x.Manual))rows.Add((i.Replay?.First??i.Snapshot.At,i.Snapshot.App+" stalled",$"{i.Seconds:0.0} s   ·   {i.Note.Title}",i));
            if(h.Fix is {} change)rows.Add((change.Start,change.Change,"Fix test started",null));
            if(h.Mark is {} mark)rows.Add((mark,h.Label,"Manual checkpoint",null));
            status.Text=rows.Count==0?"No events recorded yet.":$"{rows.Count} entries   ·   Latest 60 shown";
            if(log.Partial)status.Text+="   ·   Windows log coverage limited";
            foreach(var r in rows.OrderByDescending(x=>x.At).Take(60)) {
                var incident=r.Incident;
                Item(box,When(r.At)+"    "+r.Caption,r.Note,incident==null?null:"Why?",incident==null?null:()=>ShowWhy(incident),incident==null?Ink:Chart.Colors[2]);
            }
        }
    }
    void ShowWeek() {
        ToolPage(Section.Weekly,"Weekly health report","A local summary of observed time. Calendar weeks run Monday through Sunday.");
        var h=engine.Data;
        var week=h.Digest(DateOnly.FromDateTime(DateTime.Now));
        var info=Card("Last seven calendar days",$"{ObservedDays(week.Days)}   ·   {TimeLost(week.Checks)} of foreground checks");
        string Rate(WeekDigest d)=>d.Checks<900?"Learning":$"{d.Stalls*3600d/d.Checks:0.#} / h";
        Tiles(info,("Stalls",week.Stalls.ToString(),Ink),("Time lost",TimeLost(week.Lost),Chart.Colors[2]),("Stall rate",Rate(week),Accent));
        info.Children.Add(Text(week.Previous.HasValue?$"Previous seven days   {week.Previous:0.#} stalls/h":"Earlier rate needs 15 minutes of observations.",13,Slate));
        var top=h.Reliability().OrderByDescending(x=>x.Value.Wait).FirstOrDefault();
        if(top.Value?.Wait>0)Item(info,"Most time lost   ·   "+top.Key,$"{top.Value.Stalls} stalls   ·   {TimeLost(top.Value.Wait)}");
        var lead=h.Patterns().FirstOrDefault();
        if(h.Fix is {} study)Item(info,"Current test   ·   "+study.App,study.Result(),"Review",()=>ShowFix());
        Item(info,"Next check",lead!=null?$"Try {lead.App} while {lead.Other} is idle.":top.Value?.Wait>0?$"Review a recorded stall in {top.Key} and test one change.":"Keep monitoring your normal workload. Mark any slowdown you feel with Ctrl + Alt + L.");
        if(h.Weekly is {} prior) {
            var archived=Card("Last completed week",$"Week ending {prior.End:yyyy-MM-dd}   ·   {prior.Days} observed days");
            if(prior.Days==0)archived.Children.Add(Text("No samples in that week."));
            else Tiles(archived,("Stalls",prior.Stalls.ToString(),Ink),("Time lost",TimeLost(prior.Lost),Ink),("Stall rate",Rate(prior),Accent));
        }
    }
    void ShowLab() {
        ToolPage(Section.Lab,"A/B performance lab","Run the same task twice. Change one setting between runs. LagTrace and unobserved windows are excluded.");
        var h=engine.Data;
        if(h.Lab is not {} lab) {
            var panel=Card("Set up two runs","Use similar workloads for at least two minutes per run. Tests expire after seven days.");
            TextBox Field(string name) {
                panel.Children.Add(Text(name,13,Slate));
                var input=new TextBox{MaxLength=60,Padding=new(10,8,10,8),Margin=new(0,6,0,12)};
                System.Windows.Automation.AutomationProperties.SetName(input,name);panel.Children.Add(input);return input;
            }
            var a=Field("Run A   ·   Current setup");var b=Field("Run B   ·   Changed setup");
            Control(panel,"Start run A",()=>{
                h.Lab=new(){Created=DateTimeOffset.UtcNow,Stage=1};
                h.Lab.A.Name=a.Text.Trim().Length>0?a.Text.Trim():"Original";
                h.Lab.B.Name=b.Text.Trim().Length>0?b.Text.Trim():"Changed";
                Persist();ShowLab();
            },true);
            return;
        }
        string phase=lab.Stage switch {1=>"Run A",2=>"Change one setting",3=>"Run B",_=>"Comparison"};
        var results=Card(phase,lab.Stage==2?"Ready for run B. No samples are being added.":lab.Stage==4?lab.Verdict():
            lab.Paused||!Active?"Paused. Resume monitoring and the run to continue.":"Recording while you work. Refresh for current totals.");
        foreach(var (name,run) in new[]{("A",lab.A),("B",lab.B)}) {
            Item(results,name+"   ·   "+run.Name,$"{TimeLost(run.Checks)} observed   ·   {run.Stalls} stalls");
            if(run.Checks>0)Tiles(results,("Mean CPU",$"{run.Mean(run.Cpu):0.#}%",Ink),("Mean memory",$"{run.Mean(run.Memory):0.#}%",Ink),
                ("Mean disk response",run.Timed==0?"—":$"{run.DiskMs/run.Timed:0.##} ms",Ink));
        }
        if(lab.Stage==4)results.Children.Add(Text($"Foreground app overlap   {lab.Overlap()*100:0}%   ·   Work can differ even within the same app.",13,Slate));
        var controls=new WrapPanel();results.Children.Add(controls);
        void Save(){Persist();ShowLab();}
        if(lab.Stage is 1 or 3) {
            Control(controls,lab.Paused?"Resume run":"Pause run",()=>{lab.Paused=!lab.Paused;Save();});
            Control(controls,"Refresh",ShowLab);
        }
        if(lab.Stage!=4)Control(controls,lab.Stage==1?"Finish A":lab.Stage==2?"Start run B":"Finish B",()=>{
            lab.Stage++;lab.Paused=false;Save();
        },true);
        Control(controls,"Discard…",()=>{
            if(MessageBox.Show(this,"Remove both runs and their labels?","A/B performance lab",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes){
                h.Lab=null;Save();
            }
        });
    }
}
