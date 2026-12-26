using Microsoft.Win32;
namespace LagTrace;

public partial class MainWindow {
    enum Section { Main,Why,Stats,Changes,Patterns,Fix,Trends,Device,Tools,Ask,Resources,Boot,Network,Timeline,Weekly,Lab }
    Section section;
    TextBlock lostLabel=null!;
    Incident? inspected;
    bool simulated;
    TextBlock? traceName;
    Chart? scopePlot;
    TextBlock? scopeValue;
    StackPanel? causes;
    Frame? cursor;
    Button? play;
    readonly DispatcherTimer playback=new(){Interval=TimeSpan.FromMilliseconds(500)};
    static string TimeLost(double seconds)=>seconds<60?$"{seconds:0.#} s":seconds<3600?
        $"{(int)(seconds/60)} min {(int)(seconds%60)} s":$"{(int)(seconds/3600)} h {(int)(seconds%3600/60)} min";
    static string ObservedDays(int days)=>days==1?"1 day observed":$"{days} days observed";
    string LostLabel() {
        var now=DateTimeOffset.Now;
        return $"Est. time lost    {TimeLost(engine.Data.Lost(now,true))} today    /    {TimeLost(engine.Data.Lost(now,false))} in 7 days";
    }
    void ReleaseDetails() {
        playback.Stop();playback.Tick-=Advance;
        inspected=null;scopePlot=null;scopeValue=null;causes=null;play=null;cursor=null;traceName=null;simulated=false;
    }
    void OpenSection(Section kind,Button parent,string title,string caption,bool scroll=true) {
        ReleaseDetails();section=kind;currentPage=parent;
        foreach(var item in new[]{Home,Logs,Compare,Insights,Settings})Highlight(item,item==parent,true);
        Actions.Visibility=Overview.Visibility=Visibility.Collapsed;
        Other.Children.Clear();TitleText.Text=title;Subtitle.Text=caption;
        if(scroll)Scroll.ScrollToTop();
        RefreshStatus();
    }
    void RefreshSection() {
        if(section==Section.Why)RefreshTrace();
        else if(section==Section.Changes)ShowChanges();
        else if(section==Section.Stats)ShowStats(false);
    }
    void ExplainLast(object sender,RoutedEventArgs e) {
        var list=engine.Data.Events;
        var item=list.LastOrDefault(i=>!i.Manual&&i.Snapshot.At==chosen?.At)??list.LastOrDefault(i=>!i.Manual);
        if(item!=null)ShowWhy(item);
        else Example();
    }
    void Example() {
        // Isolated engine. No changes to history, alerts, learned ranges or counters.
        var demo=new Engine(new());
        var start=DateTimeOffset.UtcNow.AddSeconds(-94);
        for(int i=0;i<94;i++) {
            bool stuck=i is >=80 and <=83;
            double io=i is >=77 and <=83?58:0;
            demo.Add(new(start.AddSeconds(i),12+6*Math.Sin(i),56+i%4,stuck?99:i>=77&&i<80?20*(i-76):5+i%7,
                "Editor",1,stuck?Response.Timeout:Response.Ready,[new("File sync",4,io)]));
        }
        ShowWhy(demo.Data.Events.Single(),true);
    }
    Button Small(string title,Action run) {
        var button=ActionButton(title,run);
        button.Padding=new(11,6,11,6);
        return button;
    }
    Incident Latest(Incident item)=>engine.Data.Events.LastOrDefault(i=>!i.Manual&&
        (item.Replay!=null?i.Replay?.First==item.Replay.First:i.Snapshot.At==item.Snapshot.At))??item;
    void ShowWhy(Incident item,bool example=false) {
        OpenSection(Section.Why,Logs,item.Marked?"I felt lag":"Why did my PC freeze?",item.Marked?"Your manual mark covers up to a minute of recent activity. Peaks can occur at different times.":example?
            "Simulated example only. No incident was added to your history.":
            "Evidence from the foreground window and system counters. A timing match alone cannot establish cause.");
        simulated=example;
        if(!example&&!item.Marked)item=Latest(item);
        inspected=item;
        var toolbar=new DockPanel{Margin=new(0,0,0,13)};
        if(!example) {
            var export=Small("Export redacted report",Export);
            export.Foreground=Accent;DockPanel.SetDock(export,Dock.Right);toolbar.Children.Add(export);
            if(item.Replay==null) {
                var sample=Small("Try sample replay",Example);sample.Margin=new(0,0,6,0);
                DockPanel.SetDock(sample,Dock.Right);toolbar.Children.Add(sample);
            }
        }
        toolbar.Children.Add(Small("←  Incidents",()=>ShowPage(Logs)));
        var name=traceName=Text("",14,example?Chart.Colors[2]:Slate,true);
        name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
        name.Margin=new(15,0,8,0);toolbar.Children.Add(name);Other.Children.Add(toolbar);
        causes=new StackPanel();Other.Children.Add(causes);
        if(item.Replay!=null) {
            var card=Card("Incident replay");
            var controls=new DockPanel{Margin=new(0,5,0,0)};
            play=Small("Play",TogglePlay);play.Width=68;
            controls.Children.Add(play);
            var peak=Small("Peak",()=>{StopReplay();ChoosePoint(inspected!.Snapshot);});
            peak.Margin=new(6,0,11,0);controls.Children.Add(peak);
            scopeValue=Text("",13,Slate,true);controls.Children.Add(scopeValue);
            scopePlot=new Chart{Height=144,Margin=new(0,9,0,3),Focusable=true,Cursor=Cursors.Cross};
            scopePlot.Pick+=f=>{StopReplay();ChoosePoint(f??inspected!.Snapshot);};
            card.Children.Add(scopePlot);card.Children.Add(controls);
            card.Children.Add(Text("CPU in mint   ·   Memory in blue   ·   Disk in amber   ·   Red marks missed checks",12,Slate));
        }
        RenderAnalysis();
        RefreshEvidence();
    }
    void RefreshEvidence() {
        // The toolbar, explanation and optional plot stay mounted during playback.
        // Rebuild the evidence below them when the stall ends or its peak changes.
        var item=inspected!;
        int fixedCount=scopePlot==null?2:3;
        if(Other.Children.Count>fixedCount)Other.Children.RemoveRange(fixedCount,Other.Children.Count-fixedCount);
        if(item.Replay!=null)ShowLatency(item);
        if(!simulated&&!item.Manual)Related(item);
    }
    void RefreshTrace() {
        if(inspected==null||simulated||inspected.Marked)return;
        var latest=Latest(inspected);
        if(ReferenceEquals(latest,inspected))return;
        if(cursor?.At==inspected.Snapshot.At&&!playback.IsEnabled)cursor=null;
        bool changed=latest.Replay?.Last!=inspected.Replay?.Last||latest.Key!=inspected.Key;
        inspected=latest;RenderAnalysis();
        if(changed)RefreshEvidence();
    }
    void RenderAnalysis() {
        var item=inspected!;
        traceName!.Text=simulated?"EXAMPLE    ·    Simulated disk activity":
            $"{item.Snapshot.App}   ·   {(item.Replay?.First??item.Snapshot.At).ToLocalTime():yyyy-MM-dd  HH:mm:ss}";
        var analysis=Explanation.For(item);
        var panel=causes!;
        panel.Children.Clear();
        var body=new StackPanel();
        var heading=new DockPanel();
        var duration=Text(item.Marked?"Marked":$"~{item.Seconds:0.0} s",18,item.Marked?Accent:Alert,true);
        DockPanel.SetDock(duration,Dock.Right);heading.Children.Add(duration);
        heading.Children.Add(Text(analysis.Summary,18,Ink,true));
        body.Children.Add(heading);
        body.Children.Add(Text(analysis.Scope,12,Slate));
        if(analysis.Ranked.FirstOrDefault() is {Before:double prior,After:double after} lead) {
            var bars=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Margin=new(0,13,0,2)};
            void Level(string caption,double value,Brush color) {
                var box=new StackPanel();
                box.Children.Add(Text(caption,12,Slate));
                box.Children.Add(Text($"{value:0.#}%",20,color,true));
                bars.Children.Add(box);
            }
            Level(lead.Resource+" before  ·  median",prior,Ink);
            Level("During  ·  peak",lead.Peak,Chart.Colors[2]);
            Level("After  ·  mean",after,Ink);
            body.Children.Add(bars);
        }
        foreach(var finding in analysis.Ranked) {
            var row=new DockPanel{Margin=new(0,10,0,0)};
            var rank=Text(finding.Confidence+" evidence",13,finding.Confidence=="Strong"?Accent:Chart.Colors[2],true);
            rank.Width=140;row.Children.Add(rank);
            var evidence=new StackPanel();
            bool hasLevels=finding==analysis.Ranked[0]&&finding.Before!=null&&finding.After!=null;
            evidence.Children.Add(Text(hasLevels?finding.Context:finding.Evidence,13,Ink));
            if(finding.Activity!="")evidence.Children.Add(Text(finding.Activity,13,Slate));
            row.Children.Add(evidence);
            body.Children.Add(row);
        }
        body.Children.Add(new Border{Background=selectedSurface,CornerRadius=new(7),Margin=new(0,12,0,0),Padding=new(12,9,12,9),
            Child=Text("Try next    "+analysis.Next,13,Accent,true)});
        panel.Children.Add(new Border{Style=(Style)Resources["Card"],Child=body,Margin=new(0,0,0,12)});
        if(scopePlot!=null)ChoosePoint(cursor??item.Snapshot);
    }
    Frame[] Points() {
        var i=inspected!;
        return i.Replay?.WithPeak(i.Snapshot)??[i.Snapshot];
    }
    void ChoosePoint(Frame frame) {
        var points=Points();
        var hit=points.MinBy(p=>Math.Abs((p.At-frame.At).TotalSeconds))!;
        cursor=hit;
        var trace=inspected!.Replay!;
        double offset=(hit.At-trace.First).TotalSeconds;
        string phase=hit.At<trace.First?"Before":inspected.Marked?"Mark":hit.At>trace.Last?"After":"During";
        string disk=hit.Disk==null?"—":$"{hit.Disk:0}%";
        scopeValue!.Text=$"{phase}  {offset:+0.#;-0.#;0} s    ·    CPU {hit.Cpu:0}%    RAM {hit.Memory:0}%    Disk {disk}    ·    {hit.App}";
        scopeValue.TextWrapping=TextWrapping.NoWrap;scopeValue.TextTrimming=TextTrimming.CharacterEllipsis;
        var cpu=hit.Top.MaxBy(p=>p.Cpu);var io=hit.Top.MaxBy(p=>p.Io);
        scopeValue.ToolTip=cpu==null?"No process data":$"CPU   {cpu.Name}   {cpu.Cpu:0.#}%\nI/O    {io!.Name}   {io.Io:0.#} MiB/s";
        scopePlot!.ShowFrames(points,hit,Math.Max(301,(int)Math.Ceiling((points[^1].At-points[0].At).TotalSeconds)+1),false);
    }
    void TogglePlay() {
        if(playback.IsEnabled){StopReplay();return;}
        if(cursor==null||cursor.At>=Points()[^1].At||cursor.At==inspected!.Snapshot.At)ChoosePoint(Points()[0]);
        playback.Tick-=Advance;playback.Tick+=Advance;
        play!.Content="Pause";playback.Start();
    }
    void StopReplay(){playback.Stop();if(play!=null)play.Content="Play";}
    void Advance(object? sender,EventArgs e) {
        var next=Points().FirstOrDefault(p=>p.At>cursor!.At);
        if(next==null||BackgroundOnly)StopReplay();
        else ChoosePoint(next);
    }
    void Export() {
        var dialog=new SaveFileDialog{FileName="LagTrace-incident.txt",Filter="Text report (*.txt)|*.txt",AddExtension=true,OverwritePrompt=true};
        if(inspected==null||dialog.ShowDialog(this)!=true)return;
        try {File.WriteAllText(dialog.FileName,Explanation.Report(inspected));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            MessageBox.Show(this,"The report could not be saved. Try a different folder.","LagTrace");
        }
    }

    void ShowStats(bool scroll=true) {
        var parent=currentPage==Compare?Compare:Logs;
        OpenSection(Section.Stats,parent,"App reliability",LostLabel(),scroll);
        var back=Small(parent==Compare?"←  Compare":"←  Incidents",()=>ShowPage(parent));
        back.HorizontalAlignment=HorizontalAlignment.Left;back.Margin=new(0,0,0,12);Other.Children.Add(back);
        var p=engine.Data.Fingerprint();
        var normal=Card("Performance fingerprint",$"{p.Count:N0} responsive samples   ·   Rolling seven days   ·   Typical upper range (90th percentile)");
        string Level(double? v)=>v.HasValue?$"~{v:0}%":"Learning";
        var levels=new System.Windows.Controls.Primitives.UniformGrid{Rows=1};
        levels.Children.Add(Text("CPU    "+Level(p.Cpu),16,Chart.Colors[0],true));
        levels.Children.Add(Text("Memory    "+Level(p.Memory),16,Chart.Colors[1],true));
        levels.Children.Add(Text("Disk    "+Level(p.Disk),16,Chart.Colors[2],true));
        normal.Children.Add(levels);
        if(p.Count<60)normal.Children.Add(Text("Collect 60 responsive samples to establish your usual range.",13,Slate));
        var apps=Card("Foreground apps","Observed time is estimated from checks. Rates appear after 60 checks. Short sessions can exaggerate hourly rates.");
        var stats=engine.Data.Reliability().OrderByDescending(x=>x.Value.Rate).ThenByDescending(x=>x.Value.Checks).ToList();
        if(stats.Count==0){apps.Children.Add(Text("Waiting for the first foreground check.",14,Slate));return;}
        void Row(string name,string time,string stalls,string lost,string rate,bool title=false) {
            var line=new Grid{Margin=new(0,7,0,7)};
            foreach(double w in new[]{1.7,1.1,.7,.95,.9})line.ColumnDefinitions.Add(new(){Width=new GridLength(w,GridUnitType.Star)});
            int index=0;
            foreach(string value in new[]{name,time,stalls,lost,rate}) {
                var cell=Text(value,13,title?Slate:Ink,!title&&index==0);
                cell.TextWrapping=TextWrapping.NoWrap;cell.TextTrimming=TextTrimming.CharacterEllipsis;cell.ToolTip=value;
                Grid.SetColumn(cell,index++);line.Children.Add(cell);
            }
            apps.Children.Add(line);
        }
        Row("Application","Observed","Stalls","Time lost","Stalls / h",true);
        foreach(var (name,r) in stats)Row(name,TimeLost(r.Checks),r.Stalls.ToString(),TimeLost(r.Wait),r.Rate?.ToString("0.#")??"—");
    }
    void ShowChanges() {
        OpenSection(Section.Changes,Compare,"Change detective","Changes are observed between local scans. Timing alone cannot establish why performance changed.");
        var back=Small("←  Compare",()=>ShowPage(Compare));
        back.HorizontalAlignment=HorizontalAlignment.Left;back.Margin=new(0,0,0,12);Other.Children.Add(back);
        var data=engine.Data;
        string state=!data.TrackChanges?"Off. Enable change tracking in Settings.":scanUnavailable?"Inventory unavailable. LagTrace will retry automatically.":
            data.Inventory==null?"Waiting for the first local scan.":$"Last scan   {data.Inventory.At.ToLocalTime():yyyy-MM-dd  HH:mm}   ·   Checked every 15 minutes while monitoring.";
        var list=Card("App and Windows changes",state);
        if(data.Changes.Count==0) {
            if(data.Inventory!=null)list.Children.Add(Text("No changes observed since tracking began. The first scan establishes a baseline.",14));
            return;
        }
        foreach(var c in data.Changes.OrderByDescending(x=>x.Detected)) {
            var (before,after)=data.CompareChange(c);
            var body=new StackPanel();
            body.Children.Add(Text($"{c.Product}   ·   {c.Kind}   {c.Version}",14,Ink,true));
            body.Children.Add(Text($"Between {c.Previous.ToLocalTime():MMM d HH:mm} and {c.Detected.ToLocalTime():MMM d HH:mm}   ·   {before.Checked:N0} checks before / {after.Checked:N0} after",13,Slate));
            string impact=Math.Min(before.Checked,after.Checked)<60?"Need 60 checks on both sides of the scan interval.":
                $"CPU {before.Cpu:0.#}% → {after.Cpu:0.#}%     Memory {before.Memory:0.#}% → {after.Memory:0.#}%     Stalls / h {before.Stalls*3600d/before.Checked:0.#} → {after.Stalls*3600d/after.Checked:0.#}";
            body.Children.Add(Text(impact,13,Accent));
            list.Children.Add(new Border{BorderBrush=tint,BorderThickness=new(0,1,0,0),Padding=new(0,11,0,11),Child=body});
        }
        list.Children.Add(Text("Up to 24 hours on either side. Samples overlapping the uncertain change interval are excluded.",12,Slate));
    }
}
