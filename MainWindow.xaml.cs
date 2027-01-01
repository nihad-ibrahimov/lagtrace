namespace LagTrace;

public partial class MainWindow
{
    Button currentPage=null!;
    Frame? chosen;
    Frame[]? replay;
    Insight? savedNote;
    int range=60;
    bool io;
    bool ViewingPast=>currentPage==Home&&chosen!=null;
    Brush tint=>(Brush)Resources["Line"];
    Brush selectedSurface=>(Brush)Resources["Selected"];
    readonly Brush warningSurface=new SolidColorBrush(Color.FromRgb(61,33,42));
    Brush Accent=>(Brush)Resources["Accent"];
    Brush Alert=>(Brush)Resources["Alert"];
    Brush Slate=>(Brush)Resources["Slate"];
    Brush Ink=>(Brush)Resources["Ink"];
    static Visibility VisibleIf(bool show)=>show?Visibility.Visible:Visibility.Collapsed;

    TextBlock Text(string value,double size=14,Brush? color=null,bool strong=false) =>
        new(){Text=value,FontSize=size,Foreground=color??Ink,TextWrapping=TextWrapping.Wrap,
            FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    Button ActionButton(string caption,Action run,bool primary=false) {
        var button=new Button {Content=caption,VerticalAlignment=VerticalAlignment.Center,
            Style=primary?(Style)Resources["Primary"]:(Style)Resources[typeof(Button)]};
        button.Click+=(_,_)=>run();
        return button;
    }
    StackPanel Card(string heading,string help="") {
        var body=new StackPanel();
        body.Children.Add(Text(heading,18,null,true));
        if(help.Length>0) {
            var hint=Text(help,13,Slate);
            hint.Margin=new(0,5,0,8);
            body.Children.Add(hint);
        }
        Other.Children.Add(new Border{Style=(Style)Resources["Card"],Child=body,Margin=new(0,0,0,14)});
        return body;
    }
    void ArrangeMonitor() {
        bool compact=ActualWidth<1010;
        Side.Width=compact?74:188;
        Wordmark.Visibility=LocalLabel.Visibility=VisibleIf(!compact);
        void Nav(Button b,string name) {
            b.Content=compact?null:name;
            b.ToolTip=name;
            System.Windows.Automation.AutomationProperties.SetName(b,name);
        }
        Nav(Home,"Monitor");Nav(Logs,"Incidents");Nav(BlackBox,"Black Box");Nav(Compare,"Compare");Nav(Settings,"Settings");Nav(Tray,"Hide in tray");
        Nav(Game,"Game & ping");Nav(Internet,"Internet");Nav(Thermal,"Thermal");Nav(Profiles,"Smart Profiles");Nav(Insights,"Insights");
        Plot.Height=Math.Clamp(ActualHeight-620,150,450);
    }
    void Highlight(Button button,bool active,bool nav=false) {
        button.Background=active?(nav?selectedSurface:tint):Brushes.Transparent;
        button.Foreground=active?(nav?Accent:Ink):Slate;
    }
    void Navigate(object sender,RoutedEventArgs e) {
        if(sender!=currentPage||section!=Section.Main||viewingMatch!=null)ShowPage((Button)sender);
    }
    void OpenHistory(object sender,RoutedEventArgs e)=>ShowPage(Logs);
    void ShowPage(Button page) {
        driverCard=null;ssdTemperature=null;liveSensors=null;
        viewingMatch=null;ReportActions.Children.Clear();
        section=Section.Main;
        ReleaseDetails();
        var previous=currentPage;
        if(page!=BlackBox){boxSelected=null;boxExample=false;}
        currentPage=page;
        foreach(var item in new[]{Home,Logs,BlackBox,Compare,Game,Internet,Thermal,Profiles,Insights,Settings})Highlight(item,item==page,true);
        Scroll.ScrollToHome();
        Actions.Visibility=Overview.Visibility=VisibleIf(page==Home);
        Other.Children.Clear();
        RefreshStatus();
        if(page==Home){UpdateBoxNotice();RefreshOverview();}
        else if(page==Logs)ShowIncidents();
        else if(page==BlackBox)ShowBox();
        else if(page==Compare)ShowComparison();
        else if(page==Game)ShowGame();
        else if(page==Internet)ShowInternet();
        else if(page==Thermal)ShowThermal();
        else if(page==Profiles)ShowProfiles();
        else if(page==Insights)ShowInsights();
        else ShowSettings();
        if(previous!=null&&previous!=page&&Motion) {
            var slide=new TranslateTransform();
            Body.RenderTransform=slide;
            slide.BeginAnimation(TranslateTransform.YProperty,Transition(5,0,140));
        }
    }
    void SelectFrame(Frame? f) {
        replay=f==null?null:replay??engine.Frames.ToArray();
        chosen=f;savedNote=null;
        RefreshOverview();
    }
    void ReturnLive(object sender,RoutedEventArgs e)=>SelectFrame(null);
    void Range(object sender,RoutedEventArgs e) {
        range=sender==Short?60:300;
        if(chosen!=null&&replay!=null&&chosen.At<replay[^1].At.AddSeconds(-range)) SelectFrame(null);
        else RefreshOverview();
    }
    void SortChanged(object sender,RoutedEventArgs e) {
        io=sender==ByIo;
        RefreshOverview();
    }
    void Inspect(Incident item) {
        var recent=engine.Frames;
        if(recent.Contains(item.Snapshot)) {
            replay=recent.ToArray();
            if((replay[^1].At-item.Snapshot.At).TotalSeconds>range)range=300;
            savedNote=null;
        } else {
            replay=[item.Snapshot];
            savedNote=item.Note;
        }
        chosen=item.Snapshot;
        ShowPage(Home);
    }
    void JumpToStall(object sender,RoutedEventArgs e) {
        if(engine.Data.Events.LastOrDefault(i=>!i.Manual) is {} last)Inspect(last);
    }
    void OnFelt(object sender,RoutedEventArgs e)=>CaptureLag(true);
    void SaveMoment(object sender,RoutedEventArgs e) {
        var f=chosen??engine.Frames.LastOrDefault();
        if(f==null||engine.Data.Events.Any(i=>i.Snapshot.At==f.At))return;
        if(chosen==null)SelectFrame(f);
        engine.Bookmark(f,replay);
        Persist();RefreshStatus();RefreshOverview();
    }

    void RefreshOverview() {
        bool single=savedNote!=null;
        IReadOnlyList<Frame> frames=replay??(IReadOnlyList<Frame>)engine.Frames;
        var f=chosen??frames.LastOrDefault();
        bool saved=f!=null&&engine.Data.Events.Any(i=>i.Snapshot.At==f.At);
        TitleText.Text=single?"Incident snapshot":chosen!=null?"Moment replay":"Performance";
        Subtitle.Text=single?"This saved sample includes the processes active at the time.":
            chosen!=null?"Timeline frozen. Use the arrow keys to step through samples.":
            paused?"Sampling paused. You can still explore the timeline.":
            "Click or drag on the timeline to inspect a moment.";
        Live.Visibility=VisibleIf(chosen!=null);
        Felt.Visibility=VisibleIf(chosen==null);
        Felt.IsEnabled=Active&&f!=null&&(DateTimeOffset.UtcNow-f.At).TotalSeconds is >=0 and <=3;
        Felt.ToolTip=registered?"Save the last minute  ·  Ctrl + Alt + L":"Save the last minute";
        Live.Content=paused?"Back to monitor":"Return to live";
        StateBadge.Visibility=VisibleIf(!ViewingPast||paused||locked||counterError);
        Save.Visibility=VisibleIf(!saved||chosen==null);
        Save.IsEnabled=f!=null&&!saved;
        Save.Content=saved?"Saved":"Save moment";
        Ranges.Visibility=Plot.Visibility=VisibleIf(!single);
        Metrics.Margin=new(0,0,17,single?16:0);
        var last=engine.Data.Events.LastOrDefault(i=>!i.Manual);
        Why.ToolTip=last==null?"No stalls recorded. See a simulated example.":"Explain the selected stall or the most recent one";
        Jump.Visibility=VisibleIf(last!=null&&chosen==null);
        Jump.ToolTip=last==null?null:$"{last.Snapshot.App}  ·  {last.Snapshot.At.ToLocalTime():MMM d, HH:mm:ss}";
        Highlight(Short,range==60);Highlight(Long,range==300);
        Highlight(ByIo,io);Highlight(ByCpu,!io);
        At.Text=f==null?"":f.At.ToLocalTime().ToString(single?"yyyy-MM-dd  HH:mm:ss":"HH:mm:ss");
        Plot.ShowFrames(frames,chosen,range,InterpolateSamples&&Active&&chosen==null);
        UpdateReadings(f);
        var note=savedNote??(saved&&chosen!=null?engine.Data.Events.LastOrDefault(i=>!i.Manual&&i.Snapshot.At==chosen.At)?.Note:null)
            ??(f==null?new Insight("Waiting for data","Your first sample will appear here."):Diagnostics.Explain(f,frames));
        Diagnosis.Text=note.Title;Advice.Text=note.Explanation;
        if(saved&&chosen!=null) {
            var entry=engine.Data.Events.Last(x=>x.Snapshot.At==chosen.At);
            Subtitle.Text=(entry.Manual?"Saved moment":$"Recorded stall  ·  ~{entry.Seconds:0.0} s")+
                (single?"  ·  Snapshot only":"  ·  Use the arrow keys to inspect nearby samples.");
        }
        Diagnosis.Foreground=f?.State==Response.Timeout?Alert:note.SignalCount>0?Chart.Colors[2]:Accent;
        DiagnosticBox.Background=Diagnosis.Foreground==Alert?warningSurface:Diagnosis.Foreground==Accent?selectedSurface:amberSurface;
        int stallCount=engine.Data.Buckets.Sum(x=>x.Stalls);
        int savedCount=engine.Data.Events.Count(x=>x.Manual);
        Week.Text=$"{stallCount} {(stallCount==1?"stall":"stalls")}   ·   {savedCount} saved {(savedCount==1?"moment":"moments")}";
    }
}
