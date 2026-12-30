using System.Windows.Automation;
namespace LagTrace;

public partial class MainWindow {
    const int CheckSeconds=30;
    CancellationTokenSource? internetCheck;
    GameReport? internetReport,internetExample,liveNetwork;
    string internetLabel="";
    int checkProgress;
    Action? refreshCheck;
    internal Func<GameData,CancellationToken,int,IProgress<int>,Task> ProbePath=(data,token,limit,progress)=>GameProbe.Monitor(data,token,limit,progress);
    void CancelInternetCheck() {
        var pending=internetCheck;
        internetCheck=null;liveNetwork=null;refreshCheck=null;
        pending?.Cancel();
    }
    async Task CheckInternet() {
        if(!Active||gameRun!=null||internetCheck!=null)return;
        using var source=new CancellationTokenSource();
        var data=new GameData();
        internetCheck=source;checkProgress=0;internetExample=null;liveNetwork=null;
        var progress=new Progress<int>(elapsed=>{
            if(internetCheck!=source||closing)return;
            checkProgress=elapsed;liveNetwork=data.Report();
            if(currentPage==Internet)refreshCheck?.Invoke();
        });
        ShowInternet();
        try {
            await Task.Run(()=>ProbePath(data,source.Token,CheckSeconds,progress));
            if(internetCheck!=source)return;
            internetReport=data.Report();
            internetLabel=$"Connection test   /   {DateTime.Now:HH:mm:ss}";
            if(!InternetDetective.Available(internetReport)) {
                internetReport=null;internetLabel="No samples collected. Try again.";
            }
        }catch(OperationCanceledException) when(source.IsCancellationRequested){}
        catch(Exception e) when(e is System.Net.NetworkInformation.NetworkInformationException or
            System.Net.Sockets.SocketException or InvalidOperationException or UnauthorizedAccessException) {
            if(internetCheck==source){internetReport=null;internetLabel="Could not run the test. Check your connection and try again.";}
        }finally{
            if(internetCheck==source) {
                internetCheck=null;liveNetwork=null;refreshCheck=null;
                if(!closing&&currentPage==Internet)ShowInternet();
            }
        }
    }
    void ShowInternet() {
        TitleText.Text="Internet Detective";
        Subtitle.Text="Compare ping to your local gateway and 1.1.1.1 in the same second.";
        Other.Children.Clear();refreshCheck=null;Scroll.ScrollToHome();
        var intro=ReportCard(Other,new(20,16,20,16));
        var border=(Border)intro.Parent;
        border.Background=new LinearGradientBrush(Color.FromRgb(22,42,61),Color.FromRgb(19,26,36),12);
        var top=new DockPanel();
        bool busy=internetCheck!=null,recording=gameRun!=null;
        var controls=Across();
        var start=ActionButton(busy?"Cancel test":recording?"Game & ping":"Run 30 s test",()=>{
            if(busy){CancelInternetCheck();ShowInternet();}
            else if(recording)ShowPage(Game);
            else _=CheckInternet();
        },!busy);
        start.IsEnabled=busy||recording||Active;
        if(!busy&&!recording)start.Tag="M5,3 L20,12 L5,21 Z";
        controls.Children.Add(start);
        RightSide(top,controls);
        var details=new StackPanel{Margin=new(0,0,16,0)};
        var name=Text(recording?"Recording in Game & ping":busy?"Checking both paths…":"Gateway vs. internet",18,Ink,true);
        details.Children.Add(name);
        var message=Text(recording?"Finish the recording to run a separate test.":!Active?"Resume monitoring to run a test.":
            "One ping per second to your gateway and 1.1.1.1. Results stay in memory until you exit.",13,Slate);
        message.Margin=new(0,4,0,0);details.Children.Add(message);
        top.Children.Add(details);intro.Children.Add(top);
        if(busy) {
            var bar=new ProgressBar{Height=5,Maximum=CheckSeconds,Margin=new(0,14,0,0),Foreground=Accent,Background=tint,BorderThickness=new(0)};
            intro.Children.Add(bar);
            var graph=new StackPanel();intro.Children.Add(graph);
            refreshCheck=()=>{
                bar.Value=checkProgress;name.Text=$"Checking both paths   ·   {checkProgress} / {CheckSeconds} s";
                if(liveNetwork is not {} sample)return;
                var latest=sample.Points[^1];
                message.Text=$"Gateway   {Metric(latest.Gateway," ms")}      /      Internet   {Metric(latest.Internet," ms")}      /      Internet timeouts   {sample.Internet.Lost}";
                graph.Children.Clear();graph.Children.Add(new GamePlot(sample,false){Margin=new(0,9,0,0)});
            };
            refreshCheck();
        } else {
            var tools=new WrapPanel{Margin=new(-9,9,0,-5)};
            var example=Segment(internetExample==null?"Try example":"Close example",()=>{
                if(internetExample!=null){internetExample=null;ShowInternet();return;}
                var data=new GameData();
                for(int i=0;i<30;i++)data.Ping(i,i==11?71:2+i%3,i switch{11=>103,20=>-1,21=>-1,22=>128,_=>18+3*Math.Sin(.9*i)});
                internetExample=data.Report();ShowInternet();
            });
            example.Foreground=pingBlue;tools.Children.Add(example);
            tools.Children.Add(Segment("Wi-Fi & DNS  ›",ShowNetwork));
            if(matches.Entries.FirstOrDefault(x=>InternetDetective.Available(x.Result)) is {} match)
                tools.Children.Add(Segment("Latest game ping  ›",()=>OpenMatch(match,true)));
            intro.Children.Add(tools);
        }
        if(busy)return;
        if((internetExample??internetReport) is {} report) {
            var label=new DockPanel{Margin=new(2,0,2,8)};
            if(internetExample==null) {
                RightSide(label,Segment("Clear",()=>{internetReport=null;internetLabel="";ShowInternet();}));
                RightSide(label,Segment("Export CSV",()=>SaveTimeline(report)));
            }
            label.Children.Add(Text(internetExample!=null?"Example   /   Simulated readings":internetLabel,14,Slate,true));Other.Children.Add(label);
            ReportTimeline(Other,report,false,true);
        } else {
            if(internetLabel.Length>0)Other.Children.Add(Text(internetLabel,14,Alert));
            var guide=ReportCard(Other);
            guide.Children.Add(IconLine(NetGlyph,"Reading the two signals",pingBlue,17));
            void Hint(string label,Brush tone,string text) {
                var line=new DockPanel{Margin=new(0,13,0,0)};
                var key=Bubble(label,tone);key.Width=132;key.Margin=new(0,0,16,0);
                line.Children.Add(key);line.Children.Add(Text(text,14,Ink));guide.Children.Add(line);
            }
            Hint("Both spike",gatewayGold,"Check the connection between this PC and the router first.");
            Hint("Internet only",pingBlue,"A steady gateway points to a delay farther along the tested path.");
            Hint("During play",Accent,"Enable ping in Game & ping to get this analysis automatically after a game.");
            guide.Children.Add(Text("\nThis test measures ICMP replies. The game server may use a different route.",13,Slate));
        }
    }

    Border NetworkBreakdown(Panel parent,GameReport r,GamePlot plot,FrameworkElement chart) {
        var d=InternetDetective.Analyze(r);
        var box=ReportCard(parent);
        var top=new DockPanel();
        if(d.Worst is int second) {
            var inspect=Segment($"Inspect   {Duration(second)}   ›",()=>{
                plot.Select(second,r.Points.Length>15?15:0);plot.Focus();chart.BringIntoView();
            });
            AutomationProperties.SetName(inspect,"Inspect network event at "+Duration(second));
            inspect.Foreground=Alert;RightSide(top,inspect);
        }
        top.Children.Add(IconLine(NetGlyph,currentPage==Internet?"Path analysis":"Internet Detective",pingBlue,17));
        box.Children.Add(top);
        var (title,tip)=d.Explanation;
        var finding=Text(title,19,d.Finding==PathFinding.Stable?Accent:Ink,true);
        finding.Margin=new(0,8,0,3);box.Children.Add(finding);
        box.Children.Add(Text(tip,14,Slate));
        var tags=new WrapPanel{Margin=new(0,7,0,9)};
        void Tag(string label,int count,Brush tone) {
            if(count==0)return;
            var badge=Bubble($"{label}   {count:N0} s",tone);badge.Margin=new(0,2,7,2);tags.Children.Add(badge);
        }
        Tag("Both",d.Shared,gatewayGold);Tag("Internet only",d.Beyond,pingBlue);
        Tag("Unpaired internet",d.Unknown,Slate);Tag("Gateway only",d.LocalOnly,gatewayGold);
        Tag("Longest internet timeout streak",d.LongestTimeout,Alert);
        if(tags.Children.Count>0)box.Children.Add(tags);
        var table=new Grid{Margin=new(0,9,0,7)};
        foreach(double width in new double[]{1.25,1,1,1,1.1,.68})table.ColumnDefinitions.Add(new(){Width=new GridLength(width,GridUnitType.Star)});
        void Row(int index,Brush color,params string[] values) {
            table.RowDefinitions.Add(new(){Height=GridLength.Auto});
            for(int i=0;i<values.Length;i++) {
                var value=Text(values[i],index==0?12:14,i==0?color:index==0?Slate:Ink,i==0||index==0);
                value.Margin=new(10,5,0,5);
                Grid.SetRow(value,index);Grid.SetColumn(value,i);table.Children.Add(value);
            }
        }
        Row(0,Slate,"Path","Median","P95","Jitter","Timeouts","Spikes");
        void Link(int i,Brush c,string label,ProbeSummary s) {
            var v=s.Stats;
            Row(i,c,label,Metric(v.Median," ms"),Metric(s.P95," ms"),Metric(v.Jitter," ms"),
                v.Sent>0?$"{v.Lost:N0} / {v.Sent:N0}":"—",s.Ready?s.Spikes.ToString("N0"):"—");
        }
        Link(1,gatewayGold,"Gateway",d.Local);Link(2,pingBlue,"1.1.1.1",d.Remote);
        box.Children.Add(new Border{Child=table,Background=chartWell,CornerRadius=new(7),Margin=new(0,6,0,9)});
        if(!d.Local.Ready)box.Children.Add(Text("Gateway baseline unavailable. The router may not reply to ping.",13,gatewayGold));
        else if(d.Remote.Spikes==0&&d.Local.Spikes>0&&d.LocalOnly==0)box.Children.Add(Text("Gateway spikes had no matching internet baseline or reply.",13,gatewayGold));
        if(d.Remote.Stats.Errors+d.Local.Stats.Errors>0)
            box.Children.Add(Text($"Excluded probe errors   ·   Gateway {d.Local.Stats.Errors}    /    Internet {d.Remote.Stats.Errors}",13,gatewayGold));
        box.Children.Add(Text("P95 needs 20 replies. Spikes include timeouts or a rise of 30 ms above the median after 5 replies. ICMP timeouts do not measure game packet loss.",12,Slate));
        return (Border)box.Parent;
    }
}
