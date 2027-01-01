using System.Windows.Automation;
using System.Windows.Controls.Primitives;


namespace LagTrace;

internal sealed class SessionSpark(double?[] readings,Brush stroke) : FrameworkElement {
    protected override void OnRender(DrawingContext dc) {
        var valid=readings.Where(x=>x>=0).Select(x=>x!.Value).ToArray();
        if(valid.Length<2||ActualWidth<8)return;
        double max=valid.Max(),min=valid.Min(),range=Math.Max(1,max-min);
        var path=new StreamGeometry();var area=new StreamGeometry();
        using(var line=path.Open())using(var under=area.Open()) {
            bool started=false;
            int n=Math.Min(readings.Length,Math.Max(1,(int)(ActualWidth/2)));
            double last=0;
            for(int i=0;i<n;i++) {
                int a=i*readings.Length/n,b=(i+1)*readings.Length/n;
                double sum=0;int count=0;
                for(int j=a;j<b;j++)if(readings[j] is double d&&d>=0){count++;sum+=d;}
                if(count==0){if(started)under.LineTo(new(last,ActualHeight),true,false);started=false;continue;}
                double x=ActualWidth*i/Math.Max(1,n-1);
                Point p=new(x,3+(ActualHeight-10)*(max-sum/count)/range);
                if(!started){line.BeginFigure(p,false,false);under.BeginFigure(new(x,ActualHeight),true,true);started=true;}
                else line.LineTo(p,true,false);
                under.LineTo(p,true,false);last=x;
            }
            if(started)under.LineTo(new(last,ActualHeight),true,false);
        }
        var c=((SolidColorBrush)stroke).Color;
        dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(78,c.R,c.G,c.B),Color.FromArgb(0,c.R,c.G,c.B),90),null,area);
        dc.DrawGeometry(null,new Pen(stroke,1.65){LineJoin=PenLineJoin.Round},path);
    }
}
public partial class MainWindow {
    readonly Brush pingBlue=new SolidColorBrush(Color.FromRgb(114,183,255));
    readonly Brush gatewayGold=new SolidColorBrush(Color.FromRgb(255,195,100));
    readonly Brush chartWell=new SolidColorBrush(Color.FromRgb(15,21,30));
    const string ScreenGlyph="M3,4 H21 V17 H3 Z M9,21 H15 M12,17 V21";
    const string NetGlyph="M2,8 Q12,-1 22,8 M5,12 Q12,5 19,12 M8,16 Q12,12 16,16 M12,20 V19";
    const string PulseGlyph="M2,12 H6 L10,4 L14,20 L18,12 H22";
    const string TimeGlyph="M12,2 A10,10 0 1 1 11.99,2 M12,6 V12 L16,14";
    const string SaveGlyph="M12,2 V15 M7,10 L12,15 L17,10 M3,15 V21 H21 V15";
    static string Metric(double? value,string unit="")=>value is null?"—":value switch {
        -1=>"Timeout",-2=>"Error",_=>value.Value.ToString("0.#")+unit
    };
    static string PeakText(double? ms)=>ms>=1000? $"{ms/1000:0.##} s":Metric(ms," ms");
    static StackPanel Across()=>new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    static void RightSide(DockPanel parent,UIElement element) {
        DockPanel.SetDock(element,Dock.Right);parent.Children.Add(element);
    }
    StackPanel IconLine(string glyph,string label,Brush brush,double size=15) {
        var row=Across();
        row.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(glyph),Stroke=brush,StrokeThickness=1.85,
            StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            Width=24,Height=24,VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,8,0)});
        row.Children.Add(Text(label,size,Ink,true));return row;
    }
    Border Bubble(string name,Brush tone) {
        var c=((SolidColorBrush)tone).Color;
        return new Border{Background=new SolidColorBrush(Color.FromArgb(26,c.R,c.G,c.B)),Padding=new(9,4,9,4),
            CornerRadius=new(6),Child=Text(name,12,tone,true),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
    }
    StackPanel ReportCard(Panel parent,Thickness? padding=null) {
        var body=new StackPanel();
        parent.Children.Add(new Border{Style=(Style)Resources["Card"],Child=body,Margin=new(0,0,0,12),Padding=padding??new Thickness(18,15,18,15)});
        return body;
    }
    void MetricsRow(Panel panel,GameReport r) {
        bool hasNetwork=r.Internet.Sent+r.Internet.Errors>0||r.Gateway.Sent+r.Gateway.Errors>0;
        bool hasCpu=r.Points.Any(p=>p.Cpu!=null);
        bool hasFrame=r.Frames>0;
        if(!hasNetwork&&!hasFrame&&!hasCpu)return;
        bool two=hasNetwork&&(hasFrame||hasCpu);
        var pair=new UniformGrid{Rows=1,Columns=two?2:1,Margin=new(-6,0,-6,0)};
        panel.Children.Add(pair);
        void Stat(bool net,string label,string value,string suffix,double?[] samples,params (string key,string value,string help)[] stats) {
            var stack=new StackPanel();
            var card=new Border{Style=(Style)Resources["Card"],Child=stack,Margin=new(6,0,6,12),Padding=new(18,14,18,15)};
            pair.Children.Add(card);
            var color=net?pingBlue:Accent;
            var row=new Grid();
            row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            var primary=new StackPanel();
            primary.Children.Add(IconLine(net?NetGlyph:ScreenGlyph,label,color,14));
            var big=Across();big.Children.Add(Text(value,32,color,true));
            var unit=Text(suffix,15,Slate,true);unit.Margin=new(6,8,0,0);big.Children.Add(unit);primary.Children.Add(big);
            row.Children.Add(primary);
            var line=new SessionSpark(samples,color){Height=45,VerticalAlignment=VerticalAlignment.Center,Margin=new(20,6,0,0),ToolTip=label+" trend over time"};
            Grid.SetColumn(line,1);row.Children.Add(line);stack.Children.Add(row);
            stack.Children.Add(new Border{Height=1,Background=tint,Margin=new(0,10,0,10)});
            var cells=new UniformGrid{Rows=1};
            foreach(var item in stats) {
                var stat=new StackPanel{ToolTip=item.help};
                stat.Children.Add(Text(item.key,12,Slate));
                stat.Children.Add(Text(item.value,17,item.key=="Hitches"&&r.Hitches>0||item.key=="No reply"&&r.Internet.Lost>0?Alert:Ink,true));
                cells.Children.Add(stat);
            }
            stack.Children.Add(cells);
        }
        if(hasFrame)Stat(false,"Average FPS",Metric(r.Fps),"FPS",r.Points.Select(p=>p.Fps).ToArray(),
            ("1% low",Metric(r.Low1),"FPS from the slowest 1% of frame intervals. Requires 100 samples."),
            ("0.1% low",Metric(r.Low01),"FPS from the slowest 0.1% of frame intervals. Requires 1,000 samples."),
            ("Hitches",r.Frames<30?"—":r.Hitches.ToString("N0"),"Total slow frames. Several can occur in one second."));
        else if(hasCpu)Stat(false,"Average CPU",Metric(r.Points.Average(p=>p.Cpu)),"%",r.Points.Select(p=>p.Cpu).ToArray(),
            ("Peak CPU",Metric(r.Points.Max(p=>p.Cpu),"%"),"Highest sampled CPU load"),("Samples",r.Points.Count(p=>p.Cpu.HasValue).ToString("N0"),"CPU readings"));
        if(hasNetwork)Stat(true,"Median ping",Metric(r.Internet.Median),"ms",r.Points.Select(p=>p.Internet).ToArray(),
            ("Jitter",Metric(r.Internet.Jitter," ms"),"Mean difference between consecutive replies"),
            ("No reply",Metric(r.Internet.Loss,"%"),"Share of internet probes that timed out"),
            ("Gateway",Metric(r.Gateway.Median," ms"),"Median gateway latency"));
    }
    void ReportFinding(Panel panel,GameReport r,bool live=false) {
        int h=r.Points.Count(p=>p.Hitches>0),n=r.Points.Count(p=>p.PingSpike);
        int together=r.Points.Count(p=>p.PingSpike&&p.GatewaySpike);
        bool comparable=r.Frames>=30&&r.Internet.Sent-r.Internet.Lost>=5;
        bool separate=comparable&&h>0&&n>0&&r.Overlap==0;
        string title=separate?"Frame hitches and ping spikes happened separately":r.Summary;
        string evidence=comparable?$"Slow frames in {h:N0} s   /   Ping spikes in {n:N0} s   /   {r.Overlap:N0} s in common":r.Detail;
        string hint=together>0?$"Gateway and internet spikes coincided in {together} s. Check the local connection first.":
            separate?"Inspect the longest frame stalls separately from network spikes.":
            r.Overlap>0?"Compare the two traces at a shared spike. Timing alone cannot establish a cause.":
            h>0?"Check the busiest seconds below for CPU pressure or loading pauses.":"";
        var card=ReportCard(panel,new(18,12,18,12));
        var head=new DockPanel();
        var more=ActionButton("Details",()=>{});
        more.Padding=new(10,5,10,5);more.Margin=new(8,0,0,0);
        more.Visibility=VisibleIf(!live);
        RightSide(head,more);
        var titleBlock=Text(title,16,Ink,true);
        head.Children.Add(titleBlock);card.Children.Add(head);
        var info=Text(evidence,13,Slate);info.Margin=new(0,2,0,0);card.Children.Add(info);
        var extra=new StackPanel{Visibility=Visibility.Collapsed,Margin=new(0,9,0,1)};
        if(hint!=""){var tip=Text(hint,13,Slate);tip.Margin=new(0,5,0,0);(live?card:extra).Children.Add(tip);}
        if(r.Frames>0)extra.Children.Add(Text($"{r.Frames:N0} frame intervals on the busiest swap chain. "+
            (double.IsFinite(r.Threshold)?$"Hitches exceed {r.Threshold:0.#} ms. ":"Need 30 intervals to flag hitches. ")+
            "1% and 0.1% lows require 100 and 1,000 intervals.",13,Slate));
        if(r.Internet.Sent>0)extra.Children.Add(Text($"{r.Internet.Lost} of {r.Internet.Sent:N0} probes to 1.1.1.1 timed out. Ping spikes start 30 ms above the median after five replies. Game server latency can differ.",13,Slate));
        extra.Children.Add(Text("Events are compared in one-second intervals. Their timing alone cannot identify a cause.",13,Slate));
        if(comparable&&r.Points.Any(p=>p.Hitches>0&&p.Cpu>=90))extra.Children.Add(Text($"CPU reached 90% in {r.Points.Count(p=>p.Hitches>0&&p.Cpu>=90)} s with slow frames.",13,Slate));
        more.Click+=(_,_)=>{extra.Visibility=VisibleIf(!extra.IsVisible);more.Content=extra.Visibility==Visibility.Visible?"Less":"Details";};
        card.Children.Add(extra);
        if(r.Internet.Errors+r.Gateway.Errors>0)card.Children.Add(Text($"Excluded probe errors   ·   Internet {r.Internet.Errors}   ·   Gateway {r.Gateway.Errors}",13,Alert));
    }
    Button Segment(string name,Action go) {
        var b=ActionButton(name,go);b.Style=(Style)Resources["Flat"];b.Padding=new(10,5,10,5);return b;
    }
    void ReportTimeline(Panel panel,GameReport r,bool live,bool standalone=false) {
        var target=standalone?new StackPanel():panel;
        var card=ReportCard(target,new(18,14,18,14));
        var title=new DockPanel();
        var plot=new GamePlot(r,!live);
        if(standalone){NetworkBreakdown(panel,r,plot,card);panel.Children.Add(target);}
        var modes=Across();var buttons=new List<(int span,Button button)>();
        if(!live&&r.Points.Length>15) {
            foreach(int span in new[]{0,60,15}) {
                if(span>=r.Points.Length)continue;
                var b=Segment(span==0?"Full session":span==60?"60 s":"15 s",()=>{
                    int index=plot.Selected;
                    if(index<0&&span>0)index=PeakIndex(r);
                    plot.Select(index,span);
                });
                buttons.Add((span,b));modes.Children.Add(b);
            }
            RightSide(title,new Border{Child=modes,Style=(Style)Resources["Switch"]});
        }
        var heading=Across();
        heading.Children.Add(IconLine(PulseGlyph,"Timeline",Accent,17));
        if(!live&&r.Points.Any(p=>p.Hitches>0)) {
            var worst=r.Points.Where(p=>p.Hitches>0).MaxBy(p=>p.Peak)!;
            var jump=Segment($"Worst hitch   {PeakText(worst.Peak)}   ›",()=>{
                plot.Select(worst.Second,r.Points.Length>15?15:0);
                plot.Focus();card.BringIntoView();
            });
            jump.Foreground=Alert;jump.Margin=new(12,0,0,0);
            jump.ToolTip=$"Inspect the longest frame at {Duration(worst.Second)}";
            heading.Children.Add(jump);
        }
        title.Children.Add(heading);card.Children.Add(title);
        var keys=new WrapPanel{Margin=new(0,7,0,3)};
        void Key(string text,Brush color) {
            var t=Text(text,12,color,true);t.Margin=new(0,0,16,0);keys.Children.Add(t);
        }
        if(r.Frames>0)Key("●  Frame time",Accent);
        else if(r.Points.Any(p=>p.Cpu.HasValue))Key("●  CPU",Accent);
        if(r.Internet.Sent>0)Key("●  Internet",pingBlue);
        if(r.Gateway.Sent>0)Key("●  Gateway",gatewayGold);
        if(r.Points.Any(p=>p.Hitches>0||p.PingSpike||p.GatewaySpike))Key("●  Spike",Alert);
        if(r.Internet.Lost+r.Gateway.Lost>0)Key("×  Timeout",Alert);
        if(r.Frames>0&&double.IsFinite(r.Threshold)&&r.Points.Max(p=>p.Peak)>r.Threshold)Key($"┄  Hitch threshold {r.Threshold:0.#} ms",Slate);
        card.Children.Add(keys);card.Children.Add(plot);
        var bottom=new DockPanel();
        var reset=Segment("Reset",()=>plot.Select(-1,0));reset.Foreground=Accent;
        RightSide(bottom,reset);
        var read=Text("",13,Slate);bottom.Children.Add(read);
        card.Children.Add(new Border{Background=chartWell,CornerRadius=new(6),Child=bottom,Padding=new(11,4,5,4),MinHeight=36});
        void Inspect(GamePoint? p) {
            reset.Visibility=VisibleIf(plot.Selected>=0);
            read.Foreground=p==null?Slate:Ink;
            if(p==null){read.Text=live?"Hover to inspect a second":"Click to pin a second. Use ← and → to step through the session.";return;}
            var parts=new List<string>{Duration(p.Second)};
            if(p.Hitches>0&&r.Background?.Signals.Any(s=>s.Second==p.Second)==true)parts.Add("App activity ↓");
            if(r.Frames>0){parts.Add(Metric(p.Fps," FPS"));parts.Add("Peak "+PeakText(p.Peak));}
            if(p.Cpu!=null)parts.Add("CPU "+Metric(p.Cpu,"%"));
            if(p.Internet!=null)parts.Add("Internet "+Metric(p.Internet," ms"));
            if(p.Gateway!=null)parts.Add("Gateway "+Metric(p.Gateway," ms"));
            if(!live&&r.Thermals.Length>0&&r.Thermals.FirstOrDefault(t=>t.Second==p.Second) is {} sample){
                if(sample.CpuC!=null)parts.Add("CPU "+Metric(sample.CpuC," °C"));
                if(sample.GpuC!=null)parts.Add("GPU "+Metric(sample.GpuC," °C"));
                if(sample.CoreMax!=null)parts.Add("Core "+Metric(sample.CoreMax," °C"));
                if(sample.GpuHot!=null)parts.Add("Hot spot "+Metric(sample.GpuHot," °C"));
                if(sample.SsdC!=null)parts.Add("SSD "+Metric(sample.SsdC," °C"));
                if(sample.Vram!=null)parts.Add("VRAM "+Metric(sample.Vram,"%"));
            }
            if(p.Dpc>=3)parts.Add("DPC "+Metric(p.Dpc,"%"));
            read.Text=string.Join("  ·  ",parts.Select(s=>s.Replace(" ","\u00a0")));
        }
        void Modes(){foreach(var (span,b) in buttons)Highlight(b,span==plot.WindowSeconds);}
        Modes();Inspect(null);
        plot.Inspect+=Inspect;plot.SelectionChanged+=Modes;
        if(!live&&!standalone) {
            DriverOverlap(panel,r,plot,card);
            GameAutopsy(panel,r,plot,card,keys);
            if(r.Thermals.Length>0)ThermalReport(panel,r,plot,card,keys);
            ActivityPanel(panel,r,plot,card);
            if(InternetDetective.Available(r)) {
                var detective=NetworkBreakdown(panel,r,plot,card);
                detective.Name="InternetPanel";
                var jump=Segment("Internet Detective  ↓",()=>detective.BringIntoView());
                jump.Foreground=pingBlue;keys.Children.Add(jump);
            }
            EventTable(panel,r,plot,card);
        }
    }
    static int PeakIndex(GameReport r)=>r.Points.MaxBy(p=>Math.Max(p.Peak??0,Math.Max(p.Internet??0,p.Gateway??0)))!.Second;
    void EventTable(Panel panel,GameReport r,GamePlot plot,StackPanel chart) {
        var events=r.Points.Where(p=>p.Hitches>0||p.PingSpike||p.GatewaySpike).ToArray();
        if(events.Length==0)return;
        var card=ReportCard(panel);
        var head=new DockPanel{Margin=new(0,0,0,10)};
        var options=Across();
        RightSide(head,new Border{Child=options,Style=(Style)Resources["Switch"]});
        head.Children.Add(IconLine(TimeGlyph,"Event log",Accent,17));card.Children.Add(head);
        int filter=0,index=0;bool byTime=false;
        var choices=new List<(int id,Button button)>();
        void Filter(string name,int id,int count) {
            if(count==0)return;
            var b=Segment($"{name}  {count:N0}",()=>{filter=id;index=0;Fill();});
            choices.Add((id,b));options.Children.Add(b);
        }
        Grid Cells(params FrameworkElement[] fields) {
            var grid=new Grid();
            double[] widths=[.85,1.56,1.09,.8,1,1.06,.25];
            for(int i=0;i<fields.Length;i++) {
                grid.ColumnDefinitions.Add(new(){Width=new GridLength(widths[i],GridUnitType.Star)});
                Grid.SetColumn(fields[i],i);grid.Children.Add(fields[i]);
            }
            return grid;
        }
        TextBlock Head(string t)=>Text(t,12,Slate,true);
        var labels=Cells(Head("Time"),Head("Event"),Head("Peak frame"),Head("CPU"),Head("Internet"),Head("Gateway"),Head(""));
        card.Children.Add(new Border{Child=labels,Background=chartWell,CornerRadius=new(6),Padding=new(12,8,12,8)});
        var rows=new StackPanel();card.Children.Add(rows);
        var footer=new DockPanel{Margin=new(0,8,0,0)};
        var nav=Across();RightSide(footer,nav);
        const int perPage=6;
        Button order,back,next;
        order=Segment("Time order",()=>{});
        back=Segment("Previous",()=>{});
        next=Segment("Next",()=>{});
        nav.Children.Add(order);nav.Children.Add(back);nav.Children.Add(next);
        var count=Text("",12,Slate);footer.Children.Add(count);card.Children.Add(footer);
        var refs=new List<(int at,Button row)>();
        void Mark(){foreach(var (at,row) in refs)row.Background=plot.Selected==at?selectedSurface:Brushes.Transparent;}
        Filter("All",0,events.Length);
        Filter("Frames",1,events.Count(p=>p.Hitches>0));
        Filter("Network",2,events.Count(p=>p.PingSpike||p.GatewaySpike));
        Filter("Both",3,r.Overlap);
        order.Click+=(_,_)=>{byTime=!byTime;index=0;Fill();};
        back.Click+=(_,_)=>{index=Math.Max(0,index-perPage);Fill();};
        next.Click+=(_,_)=>{index+=perPage;Fill();};
        plot.SelectionChanged+=Mark;
        void Fill() {
            foreach(var (id,b) in choices)Highlight(b,id==filter);
            var list=events.Where(p=>filter switch{1=>p.Hitches>0,2=>p.PingSpike||p.GatewaySpike,3=>p.Hitches>0&&p.PingSpike,_=>true});
            static double Network(GamePoint p)=>Math.Max(p.Internet==-1?double.PositiveInfinity:p.Internet??0,p.Gateway==-1?double.PositiveInfinity:p.Gateway??0);
            var sorted=(byTime?list:list.OrderByDescending(p=>filter==2?Network(p):Math.Max(p.Hitches>0?p.Peak??0:0,Network(p)))).ToArray();
            rows.Children.Clear();refs.Clear();
            foreach(var p in sorted.Skip(index).Take(perPage)) {
                string type=p.Hitches>0&&p.PingSpike?"Both":p.Hitches>0?"Frame hitch":p.PingSpike?"Internet":"Gateway";
                var tag=Bubble(type,type=="Both"?gatewayGold:p.Hitches>0?Alert:p.PingSpike?pingBlue:gatewayGold);
                var cells=Cells(Text(Duration(p.Second),13,Ink,true),tag,
                    Text(PeakText(p.Peak),13,p.Hitches>0?Alert:Ink,true),Text(Metric(p.Cpu,"%"),13),
                    Text(Metric(p.Internet," ms"),13,p.PingSpike?Alert:Ink),Text(Metric(p.Gateway," ms"),13,p.GatewaySpike?Alert:Ink),Text("›",19,Slate));
                var btn=new Button{Style=(Style)Resources["EventRow"],Content=cells,ToolTip="Focus this event on the timeline"};
                AutomationProperties.SetName(btn,$"Inspect {type} at {Duration(p.Second)}. Peak frame {PeakText(p.Peak)}, internet {Metric(p.Internet," ms")}");
                btn.Click+=(_,_)=>{
                    plot.Select(p.Second,r.Points.Length>15?15:0);
                    plot.Focus();chart.BringIntoView();
                };
                rows.Children.Add(btn);refs.Add((p.Second,btn));
            }
            Mark();back.IsEnabled=index>0;next.IsEnabled=index+perPage<sorted.Length;
            back.Visibility=next.Visibility=VisibleIf(sorted.Length>perPage);
            order.Content=byTime?"Sort by peak":"Sort by time";
            count.Text=$"{index+1}–{Math.Min(index+perPage,sorted.Length)} of {sorted.Length:N0} seconds   ·   Click a row to zoom";
        }
        Fill();
    }
    void DrawReport(StackPanel panel,GameReport? data,string label,string notice,GameRun? run) {
        panel.Children.Clear();
        if(notice.Length>0&&notice!="Frame capture finished.") {
            var msg=Text(notice,13,Alert);
            panel.Children.Add(new Border{Background=warningSurface,CornerRadius=new(7),Padding=new(14,9,14,9),Margin=new(0,0,0,12),Child=msg});
        }
        if(data is not {} r) {
            if(run!=null)ReportCard(panel).Children.Add(Text("Waiting for the first sample…",14,Accent));
            return;
        }
        if(viewingMatch==null) {
            var row=new DockPanel{Margin=new(2,2,2,10)};
            RightSide(row,Bubble(Duration(run?.Data.Elapsed??r.Points.Length),Accent));
            row.Children.Add(Text(run==null?label:"Live performance",16,Ink,true));panel.Children.Add(row);
        }
        if(run==null&&r.Frames>0)ReviewCard(panel,r);
        MetricsRow(panel,r);
        if(viewingMatch is {} match)ComparePrevious(panel,match);
        if(run==null)ReportFinding(panel,r);
        ReportTimeline(panel,r,run!=null);
        if(run!=null)ReportFinding(panel,r,true);
    }
}
