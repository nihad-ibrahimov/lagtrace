namespace LagTrace;

public partial class MainWindow {
    Guid? boxSelected;
    bool boxExample;
    Guid? seenBox;
    void OpenBoxNotice(object sender,RoutedEventArgs args) {
        boxExample=false;boxSelected=recorder?.Store.Restored?.Id;ShowPage(BlackBox);
    }
    void UpdateBoxNotice() {
        var recovered=recorder?.Store.Restored;
        bool visible=recovered!=null&&recovered.Id!=seenBox&&recorder!.Store.Reports.Any(t=>t.Id==recovered.Id);
        BoxNotice.Visibility=VisibleIf(visible);
        if(visible)BoxNotice.Content=$"Black Box recovered {recovered!.Samples.Length} readings from {recovered.At.ToLocalTime():MMM d, HH:mm:ss}    ·    Review  →";
    }
    // Both stores use the same random session ID. Never associate by title or approximate time.
    void AddExitLink(StackPanel panel,MatchReport report) {
        var link=ActionButton("Open Black Box",()=>{
            if(ExitTrace(report)==null)return;
            boxExample=false;boxSelected=report.Id;ShowPage(BlackBox);
        });
        var row=new DockPanel();
        RightSide(row,link);
        var caption=Text("",15,gatewayGold,true);row.Children.Add(caption);
        row.Margin=new(0,0,0,12);panel.Children.Insert(0,row);
        row.Tag=report.Id;
        UpdateExitLink(row,report);
    }
    BoxTrace? ExitTrace(MatchReport report)=>recorder?.Store.Reports.FirstOrDefault(t=>t.Kind==BoxKind.Exit&&t.Id==report.Id);
    void UpdateExitLink(DockPanel row,MatchReport report) {
        var trace=ExitTrace(report);
        row.Visibility=VisibleIf(trace!=null);
        if(trace!=null)((TextBlock)row.Children[1]).Text=$"{BoxAnalysis.Analyze(trace).Title}   ·   0x{trace.ExitCode:X8}";
    }
    void BoxChanged() {
        Dispatcher.InvokeAsync(()=>{
            if(closing)return;
            UpdateBoxNotice();
            if(viewingMatch is {} report&&Other.Children.OfType<StackPanel>().FirstOrDefault()?.Children.OfType<DockPanel>()
                .FirstOrDefault(r=>r.Tag is Guid id&&id==report.Id) is {} row)UpdateExitLink(row,report);
            if(currentPage==BlackBox&&!BackgroundOnly&&!boxExample)ShowBox();
        });
    }
    void SetBoxRecording(bool on) {
        if(recorder==null)return;
        try {
            recorder.Stop();
            recorder.Store.SetEnabled(on);
            recorder.Track(gameRun?.ObservedTarget);
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
            MessageBox.Show(this,"Could not save this preference. Check your local folder permissions.","Black Box");
        }
        ShowBox();
    }
    void SaveBoxCsv(BoxTrace trace) {
        var dialog=new Microsoft.Win32.SaveFileDialog {Filter="CSV files (*.csv)|*.csv",FileName="LagTrace-BlackBox.csv"};
        if(dialog.ShowDialog(this)!=true)return;
        try {File.WriteAllLines(dialog.FileName,trace.Export());}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {
            MessageBox.Show(this,"Cannot write the report. Choose a different location.","Black Box");
        }
    }
    void ShowBox() {
        Other.Children.Clear();
        TitleText.Text="Black Box";
        Subtitle.Text="Review the last three minutes before a stall, a game error or an interrupted recording.";
        var store=recorder?.Store;
        bool on=store?.Enabled==true;
        var reports=store?.Reports??[];
        var tools=new DockPanel{Margin=new(0,0,0,14)};
        if(store!=null)RightSide(tools,ActionButton(on?"Turn off":"Turn on",()=>SetBoxRecording(!on)));
        var example=ActionButton(boxExample?"Close example":"Try example",()=>{boxExample=!boxExample;ShowBox();});
        example.Margin=new(0,0,8,0);RightSide(tools,example);
        var state=Across();
        state.Children.Add(Bubble(!on?"Off":!Active?"Paused":store!.Fault?"Storage error":"●   Recording",!on||!Active?Slate:store!.Fault?Alert:Accent));
        state.Children.Add(Text($"    {reports.Length} saved   ·   Local only",13,Slate));
        tools.Children.Add(state);Other.Children.Add(tools);
        if(store?.Fault==true||store?.Incomplete==true) {
            var warn=Text(store.Fault?"Some readings could not be saved or removed. Check local storage and folder permissions.":"An unreadable file was skipped. The latest available readings are shown.",14,gatewayGold);
            warn.Margin=new(0,0,0,12);Other.Children.Add(warn);
        }
        int index=Math.Max(0,Array.FindIndex(reports,r=>r.Id==boxSelected));
        BoxTrace? trace=boxExample?BoxAnalysis.Example():reports.ElementAtOrDefault(index);
        if(trace==null) {
            var intro=ReportCard(Other,new(23));
            intro.Children.Add(IconLine((string)BlackBox.Tag,on?"No incidents recorded yet":"Recording is off",Accent,19));
            var desc=Text("Keep LagTrace running in the tray. After an interruption, open this page on the next launch to see the last available readings. Try the example to explore a simulated freeze.",15,Slate);
            desc.Margin=new(0,12,0,0);intro.Children.Add(desc);
        } else {
            if(!boxExample&&trace.Id==store?.Restored?.Id){seenBox=trace.Id;UpdateBoxNotice();}
            var result=BoxAnalysis.Analyze(trace);
            var panel=ReportCard(Other,new(20,16,20,18));
            var heading=new DockPanel();
            if(!boxExample&&reports.Length>1) {
                var nav=Across();
                void Switch(int to){boxSelected=reports[to].Id;ShowBox();Scroll.ScrollToHome();}
                var newer=ActionButton("‹",()=>Switch(index-1));newer.ToolTip="Newer report";newer.IsEnabled=index>0;
                var older=ActionButton("›",()=>Switch(index+1));older.ToolTip="Older report";older.IsEnabled=index+1<reports.Length;
                nav.Children.Add(newer);nav.Children.Add(Text($"   {index+1} / {reports.Length}   ",13,Slate));nav.Children.Add(older);
                RightSide(heading,nav);
            }
            var tags=Across();
            tags.Children.Add(Bubble(boxExample?"SIMULATED":trace.At.ToLocalTime().ToString("MMM d  ·  HH:mm:ss"),boxExample?gatewayGold:pingBlue));
            tags.Children.Add(Text("   "+result.Title,18,Ink,true));
            heading.Children.Add(tags);panel.Children.Add(heading);
            void Explain(string question,string answer,Brush color) {
                var label=Text(question,15,color,true);label.Margin=new(0,12,0,3);
                panel.Children.Add(label);panel.Children.Add(Text(answer,14,Ink));
            }
            Explain("What happened?",result.What,Alert);
            Explain("What likely caused it?",result.Why,gatewayGold);
            Explain("How can I fix it?",result.Fix,Accent);
            if(trace.Samples.Any(p=>p.CoreMax!=null||p.GpuHot!=null)) {
                var peak=Text($"Sampled peaks   ·   Hottest core  {Metric(trace.Samples.Max(p=>p.CoreMax)," °C")}    GPU hot spot  {Metric(trace.Samples.Max(p=>p.GpuHot)," °C")}",13,pingBlue);
                peak.Margin=new(0,10,0,0);panel.Children.Add(peak);
            }
            var time=ReportCard(Other,new(20,15,20,16));
            var header=new DockPanel{Margin=new(0,0,0,12)};
            if(trace.Kind==BoxKind.Stall&&!boxExample&&engine.Data.Events.LastOrDefault(i=>!i.Manual&&i.Replay?.First==trace.At&&i.Snapshot.App==trace.App) is {} replayItem)
                RightSide(header,ActionButton("Incident Replay  →",()=>ShowWhy(replayItem)));
            if(trace.Kind==BoxKind.Exit&&matches.Entries.FirstOrDefault(m=>m.Id==trace.Id) is {} match)
                RightSide(header,ActionButton("Open game report",()=>OpenMatch(match)));
            header.Children.Add(IconLine((string)Logs.Tag,"Event timeline",Accent,17));
            time.Children.Add(header);
            foreach(var item in result.Timeline) {
                var color=item.Tone switch {1=>gatewayGold,2=>Alert,3=>Accent,_=>Slate};
                var row=new DockPanel{Margin=new(0,4,0,4)};
                var stamp=Text(item.At.ToLocalTime().ToString("HH:mm:ss"),14,Slate);stamp.FontFamily=new FontFamily("Consolas");stamp.Width=82;
                row.Children.Add(stamp);
                var dot=Text("●",12,color);dot.Width=24;row.Children.Add(dot);
                row.Children.Add(Text(item.Label,14,item.Tone>=2?color:Ink,item.Tone>=2));
                time.Children.Add(row);
            }
            var readings=new StackPanel{Visibility=Visibility.Collapsed};
            Button toggle=null!;
            string caption=$"Show all readings  ({trace.Samples.Length})";
            toggle=ActionButton(caption,()=>{
                bool open=readings.Visibility!=Visibility.Visible;
                if(open&&readings.Children.Count==0) {
                    static string Ping(double? v)=>v switch {-1=>"lost",-2=>"error",_=>v?.ToString("0.#")??""};
                    var lines=trace.Samples.Select(s=>$"{s.At.ToLocalTime():HH:mm:ss}  {s.Cpu,6:0.#}  {s.Ram,6:0.#}  {s.Disk,6:0.#}  {s.DiskMs,8:0.#}  {s.Peak,9:0.#}  {s.CpuC,5:0.#}  {s.GpuC,5:0.#}  {s.CoreMax,6:0.#}  {s.GpuHot,6:0.#}  {s.SsdC,6:0.#}  {Ping(s.Lan),6}  {Ping(s.Wan),6}  {(s.Thermal?"Yes":"")}");
                    var raw=Text("Time        CPU%    RAM%   Disk%   Disk ms   Frame ms  CPU°C  GPU°C  Core°C  Hot°C   SSD°C   LAN ms  WAN ms  Limit\n"+string.Join("\n",lines),13,Slate);
                    raw.FontFamily=new FontFamily("Consolas");raw.Margin=new(0,12,0,0);raw.TextWrapping=TextWrapping.NoWrap;
                    readings.Children.Add(new ScrollViewer {Content=raw,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled});
                }
                toggle.Content=open?"Hide readings":caption;readings.Visibility=VisibleIf(open);
            });
            toggle.Margin=new(0,12,0,0);toggle.HorizontalAlignment=HorizontalAlignment.Left;
            var actions=new WrapPanel();actions.Children.Add(toggle);
            if(!boxExample) {
                var export=ActionButton("Export redacted CSV",()=>SaveBoxCsv(trace));
                export.ToolTip="Relative times and measurements only. No app names, process IDs or dates.";
                export.Margin=new(10,12,0,0);actions.Children.Add(export);
            }
            time.Children.Add(actions);time.Children.Add(readings);
        }
        Other.Children.Add(Text("Up to 12 reports for 7 days. Readings are saved about every 5 seconds. Sudden power loss can cut off the final samples. Blank fields mean no reading. Nearby events are clues, not proof of cause.",13,Slate));
        var settings=ActionButton("Manage local history",()=>ShowPage(Settings));
        settings.Margin=new(0,12,0,0);settings.HorizontalAlignment=HorizontalAlignment.Left;Other.Children.Add(settings);
    }
}
