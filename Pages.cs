namespace LagTrace;

public partial class MainWindow
{
    StackPanel incidentList=null!;
    int incidentPage;
    const int PerPage=12;
    void ShowIncidents() {
        TitleText.Text="Incidents";
        Subtitle.Text="Two consecutive timeouts in the same window count as one stall. Times are approximate.";
        incidentPage=0;
        var tools=new DockPanel{Margin=new(0,0,0,13)};
        var statsButton=ActionButton("App reliability  →",()=>ShowStats());
        DockPanel.SetDock(statsButton,Dock.Right);tools.Children.Add(statsButton);
        var autopsy=ActionButton("Freeze Autopsy",()=>{
            var latest=engine.Data.Events.LastOrDefault(i=>!i.Manual&&i.Replay!=null);
            if(latest==null)Example();else ShowWhy(latest);
        });
        autopsy.ToolTip="Open the latest recorded stall with a replay, or see a simulated example.";
        autopsy.Foreground=Accent;autopsy.Margin=new(0,0,9,0);DockPanel.SetDock(autopsy,Dock.Right);tools.Children.Add(autopsy);
        lostLabel=Text("",14,Accent,true);
        tools.Children.Add(lostLabel);
        Other.Children.Add(tools);
        incidentList=Card("Recent activity","Up to 300 saved moments and stalls from the past seven days.");
        RefreshIncidents();
    }
    void RefreshIncidents() {
        lostLabel.Text=LostLabel();
        var list=engine.Data.Events.OrderByDescending(i=>i.Marked?i.Replay?.Last??i.Snapshot.At:i.Snapshot.At).ToList();
        incidentList.Children.RemoveRange(2,incidentList.Children.Count-2);
        if(list.Count==0) {
            var empty=Text("No incidents yet. Select a point on the Monitor timeline and choose Save moment to keep it here.",14);
            empty.Margin=new(0,16,0,16);
            incidentList.Children.Add(empty);
            incidentList.Children.Add(ActionButton("Open monitor",()=>ShowPage(Home)));
            return;
        }
        incidentPage=Math.Min(incidentPage,(list.Count-1)/PerPage);
        foreach(var item in list.Skip(incidentPage*PerPage).Take(PerPage)) {
            var f=item.Snapshot;
            var row=new DockPanel{Margin=new(0,11,0,11)};
            var open=ActionButton("Inspect  →",()=>Inspect(item));
            DockPanel.SetDock(open,Dock.Right);row.Children.Add(open);
            if(!item.Manual||item.Marked&&item.Replay!=null) {
                var why=ActionButton(item.Marked?"Review":"Why?",()=>ShowWhy(item));
                why.ToolTip="Why did my PC freeze?";
                why.Foreground=Accent;why.Margin=new(0,0,7,0);
                DockPanel.SetDock(why,Dock.Right);row.Children.Add(why);
            }
            var date=new StackPanel{Width=96,VerticalAlignment=VerticalAlignment.Center};
            var stamp=(item.Marked?item.Replay?.Last:null)??f.At;
            date.Children.Add(Text(stamp.ToLocalTime().ToString("HH:mm:ss"),14,Ink,true));
            date.Children.Add(Text(stamp.ToLocalTime().ToString("yyyy-MM-dd"),12,Slate));
            row.Children.Add(date);
            var kind=Text(item.Marked?"Felt lag":item.Manual?"Saved":$"~{item.Seconds:0.0} s stall",12,item.Manual?Accent:Alert,true);
            kind.TextAlignment=TextAlignment.Center;
            row.Children.Add(new Border{Child=kind,CornerRadius=new(6),Padding=new(5,4,5,4),Width=95,VerticalAlignment=VerticalAlignment.Center,
                Background=item.Manual?selectedSurface:warningSurface,Margin=new(0,0,19,0)});
            var stats=new Grid{Width=153,Margin=new(0,0,8,0)};
            DockPanel.SetDock(stats,Dock.Right);
            for(int j=0;j<3;j++) {
                stats.ColumnDefinitions.Add(new());
                var value=j==0?f.Cpu:j==1?f.Memory:f.Disk;
                var group=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                group.Children.Add(Text(j==0?"CPU":j==1?"RAM":"Disk",12,Slate));
                group.Children.Add(Text(value==null?"—":$"{value:0}%",14,Chart.Colors[j],true));
                Grid.SetColumn(group,j);stats.Children.Add(group);
            }
            row.Children.Add(stats);
            var detail=new StackPanel{Margin=new(0,0,15,0)};
            detail.Children.Add(Text(f.App,14,null,true));
            detail.Children.Add(Text(item.Note.Title,13,Slate));
            row.Children.Add(detail);
            incidentList.Children.Add(new Border{Child=row,BorderBrush=tint,BorderThickness=new(0,1,0,0)});
        }
        if(list.Count>PerPage) {
            var pager=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new(0,10,0,0)};
            var prev=ActionButton("Newer",()=>{incidentPage--;RefreshIncidents();Scroll.ScrollToTop();});
            prev.IsEnabled=incidentPage>0;
            var next=ActionButton("Older",()=>{incidentPage++;RefreshIncidents();Scroll.ScrollToTop();});
            next.IsEnabled=(incidentPage+1)*PerPage<list.Count;
            pager.Children.Add(prev);pager.Children.Add(Text($"     {incidentPage+1} / {(list.Count+PerPage-1)/PerPage}     ",13,Slate));pager.Children.Add(next);
            incidentList.Children.Add(pager);
        }
    }

    StackPanel comparison=null!;
    readonly List<TextBlock[]> compareRows=[];
    TextBlock comparisonMarker=null!,comparisonHelp=null!;
    void ShowComparison() {
        TitleText.Text="Compare performance";
        Subtitle.Text="Set a checkpoint before a change, then repeat the same work and compare both periods.";
        var card=Card("Checkpoint","For example, mark the moment before you close extra tabs or pause a file transfer.");
        var line=new DockPanel{Margin=new(0,6,0,0)};
        var entry=new TextBox{MaxLength=72,Padding=new(9,7,9,7),Margin=new(0,0,12,0),FontSize=14,VerticalContentAlignment=VerticalAlignment.Center};
        System.Windows.Automation.AutomationProperties.SetName(entry,"Checkpoint name (optional)");
        var button=ActionButton(engine.Data.Mark==null?"Set checkpoint":"Replace checkpoint",()=>{
            if(engine.Data.Mark!=null&&MessageBox.Show(this,"Replace your current checkpoint? Your samples will be kept.","LagTrace",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            engine.Mark(DateTimeOffset.UtcNow,string.IsNullOrWhiteSpace(entry.Text)?"My change":entry.Text);
            Persist();ShowPage(Compare);
        },true);
        DockPanel.SetDock(button,Dock.Right);line.Children.Add(button);line.Children.Add(entry);
        card.Children.Add(Text("Checkpoint name (optional)",13,Slate));
        card.Children.Add(line);
        comparison=Card("Before and after","Uses samples from this device over the last seven days. Paused time is excluded.");
        compareRows.Clear();
        comparisonMarker=Text("",15,Accent,true);
        comparisonMarker.Margin=new(0,4,0,8);
        comparisonHelp=Text("",13,Slate);
        comparisonHelp.Margin=new(0,12,0,0);
        comparison.Children.Add(comparisonMarker);
        comparison.Children.Add(comparisonHelp);
        RefreshComparison();
        var links=new WrapPanel();
        links.Children.Add(ActionButton("Change detective  →",ShowChanges));
        var profile=ActionButton("Performance fingerprint  →",()=>ShowStats());
        profile.Margin=new(9,0,0,0);links.Children.Add(profile);
        Other.Children.Add(links);
    }
    void RefreshComparison() {
        var data=engine.Data;
        if(data.Mark is not DateTimeOffset mark) {
            comparisonMarker.Text=$"Collecting your baseline   ·   {data.Buckets.Sum(x=>x.Count):N0} samples";
            comparisonHelp.Visibility=Visibility.Collapsed;
            if(compareRows.Count>0) {
                comparison.Children.RemoveRange(3,compareRows.Count);
                compareRows.Clear();
            }
            return;
        }
        var a=Summary.Of(data.Buckets.Where(x=>x.At<mark));
        var b=Summary.Of(data.Buckets.Where(x=>x.At>=mark));
        comparisonMarker.Text=$"{data.Label}   ·   {mark.ToLocalTime():yyyy-MM-dd  HH:mm:ss}";
        int rowNumber=0;
        void Row(string label,string before,string after,string change="—",bool heading=false) {
            if(rowNumber==compareRows.Count) {
                var line=new Grid{Margin=new(0,8,0,8)};
                var cells=new TextBlock[4];
                foreach(double width in new[]{1.45,1,1,.78}) {
                    int col=line.Children.Count;
                    line.ColumnDefinitions.Add(new(){Width=new GridLength(width,GridUnitType.Star)});
                    var cell=cells[col]=Text("",heading?13:14,Ink,heading||col>0);
                    Grid.SetColumn(cell,col);line.Children.Add(cell);
                }
                comparison.Children.Insert(3+rowNumber,new Border{Child=line,BorderBrush=tint,BorderThickness=new(0,0,0,1)});
                compareRows.Add(cells);
            }
            int i=0;
            foreach(var value in new[]{label,before,after,change}) {
                Brush color=heading?Slate:Ink;
                if(!heading&&i==3)color=value.StartsWith("−")?Accent:value.StartsWith("+")?Chart.Colors[2]:Slate;
                var cell=compareRows[rowNumber][i++];
                cell.Text=value;cell.Foreground=color;
            }
            rowNumber++;
        }
        static string Rate(Summary s)=>s.Checked<60?"Need 60 checks":$"{s.Stalls*3600d/s.Checked:0.#}";
        static string Diff(double before,double after,string unit="")=>(after-before).ToString("+0.#;−0.#;0")+unit;
        bool both=a.Samples>0&&b.Samples>0;
        Row("Metric","Before","After","Change",true);
        Row("Samples",$"{a.Samples:N0}",$"{b.Samples:N0}");
        Row("Mean CPU",a.Samples>0?$"{a.Cpu:0.#}%":"—",b.Samples>0?$"{b.Cpu:0.#}%":"—",both?Diff(a.Cpu,b.Cpu," pts"):"—");
        Row("Mean memory",a.Samples>0?$"{a.Memory:0.#}%":"—",b.Samples>0?$"{b.Memory:0.#}%":"—",both?Diff(a.Memory,b.Memory," pts"):"—");
        Row("Window checks",$"{a.Checked:N0}",$"{b.Checked:N0}");
        Row("Estimated stalls per hour",Rate(a),Rate(b),Math.Min(a.Checked,b.Checked)>=60?Diff(a.Stalls*3600d/a.Checked,b.Stalls*3600d/b.Checked):"—");
        var launches=data.Launches.GroupBy(l=>l.App).Where(g=>g.Any(l=>l.At<mark)&&g.Any(l=>l.At>=mark))
            .OrderByDescending(g=>g.Count()).Take(5).ToList();
        if(launches.Count>0) {
            Row("First response after launch","Before (mean)","After (mean)","Change",true);
            foreach(var g in launches) {
                double before=g.Where(l=>l.At<mark).Average(l=>l.Seconds);
                double after=g.Where(l=>l.At>=mark).Average(l=>l.Seconds);
                Row(g.Key,$"{before:0.0} s",$"{after:0.0} s",Diff(before,after," s"));
            }
        }
        if(compareRows.Count>rowNumber) {
            comparison.Children.RemoveRange(3+rowNumber,compareRows.Count-rowNumber);
            compareRows.RemoveRange(rowNumber,compareRows.Count-rowNumber);
        }
        comparisonHelp.Visibility=Visibility.Visible;
        comparisonHelp.Text=a.Samples==0?"There are no earlier samples. Collect some data and replace the checkpoint to compare.":
            launches.Count>0?"First response includes time until focus. Only apps seen within 30 seconds of launch on both sides appear.":
            "CPU and memory changes are in percentage points. Hourly rates need at least 60 window checks on each side.";
    }

    void ShowSettings() {
        TitleText.Text="Settings & privacy";
        Subtitle.Text="LagTrace works locally. Closing the window stops monitoring. Hide it in the tray to keep sampling.";
        var alerts=Card("Desktop alerts","Show one six-second notification when a stall is confirmed, even when LagTrace is in the tray. It includes the app name and estimated duration.");
        var toggle=new Button{HorizontalAlignment=HorizontalAlignment.Left};
        void UpdateToggle() {
            toggle.Content=engine.Data.DesktopAlerts?"Alerts on":"Alerts off";
            toggle.Foreground=engine.Data.DesktopAlerts?Accent:Slate;
        }
        UpdateToggle();
        toggle.Click+=(_,_)=>{
            engine.Data.DesktopAlerts=!engine.Data.DesktopAlerts;
            if(!engine.Data.DesktopAlerts)DismissAlert();
            UpdateToggle();Persist();
        };
        alerts.Children.Add(toggle);
        var shortcut=Card("I felt lag","Ctrl + Alt + L saves up to 60 seconds of recent samples, even in the tray. Pause releases the shortcut.");
        var binding=Small("",()=>{});
        binding.HorizontalAlignment=HorizontalAlignment.Left;
        void UpdateBinding()=>binding.Content=!engine.Data.Shortcut?"Enable shortcut":registered?"Disable shortcut":Active?"Shortcut unavailable · turn off":"Enabled while monitoring · turn off";
        binding.Click+=(_,_)=>{engine.Data.Shortcut=!engine.Data.Shortcut;UpdateShortcut();UpdateBinding();Persist();};
        UpdateBinding();shortcut.Children.Add(binding);
        var software=Card("Change detective","Every 15 minutes, check locally registered app names, versions and the Windows build. Turning this off removes the inventory and change log.");
        var enable=new Button{HorizontalAlignment=HorizontalAlignment.Left};
        void SetChangeButton()=>enable.Content=engine.Data.TrackChanges?"Stop and clear change tracking…":"Enable change tracking";
        SetChangeButton();
        enable.Click+=(_,_)=>{
            if(engine.Data.TrackChanges&&MessageBox.Show(this,"Stop tracking and remove software history?","LagTrace",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            engine.Data.TrackChanges=!engine.Data.TrackChanges;
            scanGeneration++;engine.Data.Inventory=null;engine.Data.Changes.Clear();
            nextScan=default;SetChangeButton();Persist();
            if(engine.Data.TrackChanges)_=CheckChanges();
        };
        software.Children.Add(enable);
        var info=Card("What LagTrace records","Once a second, LagTrace checks whether the foreground window responds within 240 ms. Red marks on the timeline show missed checks. A single miss does not count as a stall.");
        info.Children.Add(Text("The live timeline stays in memory. The last 50 stalls can retain readings from 15 seconds before to 10 seconds after. Local history includes process names, the focused process ID, usage, responsiveness, launch times, software changes and your checkpoint. History covers seven days. Exported reports omit identifiers.",14));
        info.Children.Add(Text("Insights retains app activity, overlapping apps, power readings, recent lag marks and your fix note for up to seven days. Daily totals without app names last 30 days. Black Box also checks Windows system events when recovering a recording after a restart.",13,Slate));
        info.Children.Add(Text("A/B runs and startup summaries are local for up to seven days. Memory trends and question text stay in this session. The internet test contacts example.com DNS and 1.1.1.1. Internet Detective and optional Game & ping checks contact your gateway and 1.1.1.1. Game & ping keeps up to 20 completed sessions in memory. Keep on this PC saves them locally, including game names, dates, per-second performance data and names of apps flagged during hitches.",13,Slate));
        info.Children.Add(Text("Black Box writes the latest 3 minutes of system measurements and available game readings locally. Up to 12 incident recordings with app or game names are kept for 7 days. You can turn recording off in Black Box.",13,Slate));
        var hint=Text("No window titles, screenshots, keystrokes or document contents are recorded. Pause stops new samples. Windows may restrict checks for some apps.",13,Slate);
        hint.Margin=new(0,10,0,0);info.Children.Add(hint);
        var storage=Card("Local history",file);
        if(blocked)storage.Children.Add(Text("The existing file could not be read. It has been left untouched. Clear history to start over.",14,Alert));
        var clear=ActionButton("Clear history…",()=>{
            if(MessageBox.Show(this,"Delete saved history, game reports, Black Box recordings, timeline and checkpoint on this PC? This cannot be undone.","Clear history",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            ClearHistory();
        });
        clear.HorizontalAlignment=HorizontalAlignment.Left;clear.Foreground=Alert;
        storage.Children.Add(clear);
        Card("Reading the results","High activity during a stall is a clue. It cannot establish the cause. Process bars are relative to the busiest process shown. I/O includes more than physical disk transfers.");
    }
    internal void ClearHistory() {
        StopSession();
        ResetGame();internetExample=null;internetReport=null;internetLabel="";viewingMatch=null;allSessions=false;filterGame=null;
        try {
            PendingWrite.GetAwaiter().GetResult();
            if(!preview) {recorder?.Store.Clear();boxSelected=null;boxExample=false;UpdateBoxNotice();matches.Clear();File.Delete(file+".tmp");File.Delete(file);}
            blocked=writeError=false;engine.Clear();
            scanGeneration++;nextScan=default;
            chosen=null;replay=null;savedNote=null;
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
            MessageBox.Show(this,"Could not remove local history. Check folder permissions.","LagTrace");
        }
        UpdateSession();ShowPage(Settings);
    }
}
