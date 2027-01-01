using System.Windows.Automation;
using System.Windows.Controls.Primitives;

namespace LagTrace;

public partial class MainWindow {
    readonly GameHistory matches;
    MatchReport? latestMatch=>matches.Latest;
    bool allSessions;
    string? filterGame;
    static string WhenPlayed(MatchReport report)=>report.Started.ToLocalTime().ToString("MMM d, HH:mm");

    void GameSessions() {
        if(!gamesReady||gameRun!=null||finishingMatch||(!gamesConfigured&&matches.Latest==null))return;
        var list=matches.Entries;
        var card=ReportCard(Other);
        var head=new DockPanel();
        var keep=new CheckBox{IsChecked=matches.Keep,Content=Text("Keep on this PC",13,Ink),VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Save up to 20 reports on this PC, including names of apps with activity at hitches."};
        AutomationProperties.SetName(keep,"Keep game sessions on this PC");
        keep.Click+=(_,_)=>{
            bool enable=keep.IsChecked==true;
            if(!enable&&list.Count>0&&MessageBox.Show(this,"Delete saved game reports from this PC? They will remain available until LagTrace exits. CSV exports are not affected.",
                "Turn off saved sessions",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes){keep.IsChecked=true;return;}
            try{matches.SetKeep(enable);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){MessageBox.Show(this,"Could not change storage. Check the LagTrace folder permissions.","LagTrace");}
            ShowGame();
        };
        RightSide(head,keep);
        head.Children.Add(IconLine(TimeGlyph,"Session history",Accent,17));card.Children.Add(head);
        var sub=Text(matches.Keep?"Up to 20 reports stored locally, including apps flagged during hitches.":"Up to 20 game reports until you exit LagTrace.",13,Slate);
        sub.Margin=new(0,4,0,0);card.Children.Add(sub);
        if(matches.Warning!="")card.Children.Add(Text(matches.Warning,13,Alert));
        else if(!matches.Pending.IsCompleted) {
            var saveState=Text("Saving sessions…",12,Slate);card.Children.Add(saveState);
            _=ShowStorageResult(saveState);
        }
        if(list.Count==0)return;
        var latest=list[0];
        if(!list.Any(r=>r.GameName==filterGame))filterGame=null;
        var header=new DockPanel{Margin=new(0,12,0,9)};
        var open=ActionButton("Open latest",()=>OpenMatch(latest),true);
        open.Tag="M3,12 H20 M13,5 L20,12 L13,19";
        open.Padding=new(12,6,12,6);
        RightSide(header,open);
        var picker=Across();
        var toggle=Segment(allSessions?"Show recent":$"View all  ({list.Count})",()=>{
            allSessions=!allSessions;filterGame=null;ShowGame();
        });
        toggle.Foreground=Accent;
        if(list.Count>3)picker.Children.Add(toggle);
        if(allSessions&&list.Count>3) {
            var filter=Segment((filterGame??"All games")+"  ▾",()=>{});
            filter.Click+=(_,_)=>{
                var menu=new ContextMenu{PlacementTarget=filter,Placement=PlacementMode.Bottom};
                void Option(string? game){
                    var opt=new MenuItem{Header=game??"All games",IsChecked=filterGame==game};
                    opt.Click+=(_,_)=>{filterGame=game;ShowGame();};menu.Items.Add(opt);
                }
                Option(null);
                foreach(var game in list.Select(r=>r.GameName).Distinct().Order())Option(game);
                menu.IsOpen=true;
            };
            picker.Children.Add(filter);
        }else if(list.Count<=3)picker.Children.Add(Text("Recent games",14,Ink,true));
        header.Children.Add(picker);card.Children.Add(header);
        Grid Fields(params TextBlock[] items) {
            var grid=new Grid();
            double[] sizes=[2.25,1.08,1,1,1.05,1.1,.25];
            for(int i=0;i<items.Length;i++) {
                grid.ColumnDefinitions.Add(new(){Width=new GridLength(sizes[i],GridUnitType.Star)});
                var item=items[i];item.VerticalAlignment=VerticalAlignment.Center;
                item.TextWrapping=TextWrapping.NoWrap;item.TextTrimming=TextTrimming.CharacterEllipsis;
                item.Margin=new(0,0,4,0);Grid.SetColumn(item,i);grid.Children.Add(item);
            }
            return grid;
        }
        var labels=Fields(new[]{"Game","Duration","Avg FPS","1% low","Ping","Hitches/min",""}.Select(s=>Text(s,12,Slate,true)).ToArray());
        card.Children.Add(new Border{Child=labels,Background=chartWell,CornerRadius=new(6),Padding=new(10,7,42,7)});
        foreach(var report in list.Where(x=>!allSessions||filterGame==null||x.GameName==filterGame).Take(allSessions?20:3)) {
            var detail=report.Result;
            var line=new DockPanel();
            var remove=Segment("×",()=>RemoveSession(report));
            remove.ToolTip="Delete this session";remove.Width=32;
            AutomationProperties.SetName(remove,"Delete "+report.Label);RightSide(line,remove);
            var name=Text(report.GameName,13,Ink,true);
            var columns=Fields(name,Text(Duration(detail.Points.Length),13,Ink),Text(Metric(detail.Fps),14,Accent,true),
                Text(Metric(detail.Low1),13),Text(Metric(detail.Internet.Median," ms"),13,pingBlue),Text(Metric(report.HitchRate),13),Text("›",16,Slate));
            columns.Children.Remove(name);
            var game=new StackPanel{Margin=new(0,0,8,0)};
            game.Children.Add(name);game.Children.Add(Text(WhenPlayed(report),12,Slate));columns.Children.Add(game);
            var row=new Button{Style=(Style)Resources["EventRow"],Content=columns,ToolTip="Open "+report.Label};
            AutomationProperties.SetName(row,"Open "+report.Label);
            row.Click+=(_,_)=>OpenMatch(report);
            line.Children.Add(row);card.Children.Add(line);
        }
    }

    async Task ShowStorageResult(TextBlock state) {
        await matches.Pending;
        if(closing)return;
        state.Text=matches.Warning;state.Foreground=Alert;
        state.Visibility=VisibleIf(matches.Warning!="");
    }
    void RemoveSession(MatchReport report) {
        if(MessageBox.Show(this,$"Delete {report.GameName} from {WhenPlayed(report)}? This removes the report and its timeline. CSV exports are not affected.",
            "Delete game session",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(report.Id==latestMatch?.Id)DismissGameAlert();
        if(ReferenceEquals(report.Result,gameResult))ResetGame();
        matches.Remove(report.Id);
        if(matches.Entries.Count<=3){allSessions=false;filterGame=null;}
        ShowGame();RefreshStatus();
    }

    void ComparePrevious(Panel panel,MatchReport current) {
        if(matches.Previous(current) is not {} prior)return;
        var a=current.Result;var b=prior.Result;
        var grid=new UniformGrid{Rows=1,Margin=new(0,8,0,0)};
        void Delta(string name,double? value,double? before,bool higherIsBetter,string unit="") {
            if(value==null||before==null)return;
            double change=Math.Round(value.Value,1)-Math.Round(before.Value,1);
            var field=new StackPanel();
            field.Children.Add(Text(name,12,Slate));
            var color=change==0?Slate:(change>0)==higherIsBetter?Accent:Alert;
            var amount=Text(change==0?"No change":change.ToString("+0.#;-0.#;0")+unit,17,color,true);
            field.Children.Add(amount);
            field.ToolTip=Metric(before,unit)+" → "+Metric(value,unit);grid.Children.Add(field);
        }
        Delta("Avg FPS",a.Fps,b.Fps,true);Delta("1% low",a.Low1,b.Low1,true);
        if(a.Internet.HasBaseline&&b.Internet.HasBaseline)
            Delta("Median ping",a.Internet.Median,b.Internet.Median,false," ms");
        Delta("Hitches / min",current.HitchRate,prior.HitchRate,false);
        if(grid.Children.Count==0)return;
        var card=ReportCard(panel,new(18,11,18,12));
        var row=new DockPanel();var open=Segment("Open previous  ›",()=>OpenMatch(prior));
        open.Foreground=Accent;RightSide(row,open);
        row.Children.Add(Text($"vs. previous session    ·    {WhenPlayed(prior)}    /    {Duration(b.Points.Length)}",14,Ink,true));
        card.Children.Add(row);card.Children.Add(grid);
        var changes=PerformanceReview.Changes(current,matches.Entries,engine.Data.Changes);
        if(changes.Length>0) {
            var note=new StackPanel{Visibility=Visibility.Collapsed};
            foreach(var item in changes)note.Children.Add(Text(item,13,Ink));
            note.Children.Add(Text("Same game. Scene and settings may differ.",12,Slate));
            var toggle=Segment($"What changed on my PC?   ·   {changes.Length}  ▾",()=>note.Visibility=VisibleIf(note.Visibility!=Visibility.Visible));
            toggle.Foreground=pingBlue;toggle.HorizontalAlignment=HorizontalAlignment.Left;
            card.Children.Add(toggle);card.Children.Add(note);
        }
    }
}
