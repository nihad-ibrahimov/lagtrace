using System.Windows.Media.Animation;
using System.Windows.Automation;
using System.Windows.Shapes;

namespace LagTrace;

public partial class MainWindow
{
    readonly record struct Meter(Button Button,TextBlock Value,TextBlock Unit,ScaleTransform Fill);
    readonly record struct Row(DockPanel Line,TextBlock Name,TextBlock Value,Border Bar,ScaleTransform Fill);
    readonly Meter[] meters=new Meter[3];
    readonly Row[] rows=new Row[5];
    readonly string[] labels=["CPU","Memory","Disk"];
    readonly Brush amberSurface=new SolidColorBrush(Color.FromRgb(51,42,32));
    TextBlock emptyProcesses=null!;
    bool Motion=>!preview && IsVisible && WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation;
    // Avoid 60 Hz interpolation on every automatic sample in the software renderer.
    // Navigation transitions and direct scrubbing are independent of this flag.
    bool InterpolateSamples=>Motion&&RenderOptions.ProcessRenderMode!=System.Windows.Interop.RenderMode.SoftwareOnly;
    internal static DoubleAnimation Transition(double from,double to,int ms)=>new(from,to,TimeSpan.FromMilliseconds(ms)) {
        FillBehavior=FillBehavior.Stop,EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}
    };

    void SetFill(ScaleTransform fill,double ratio) {
        ratio=Math.Clamp(ratio,0,1);
        double before=fill.ScaleX;
        if(before==ratio&&!fill.HasAnimatedProperties)return;
        fill.ScaleX=ratio;
        if(InterpolateSamples&&!ViewingPast&&Active&&Math.Abs(before-ratio)>.005)
            fill.BeginAnimation(ScaleTransform.ScaleXProperty,Transition(before,ratio,210));
        else if(fill.HasAnimatedProperties)fill.BeginAnimation(ScaleTransform.ScaleXProperty,null);
    }

    void BuildMonitor() {
        string[] shapes=[
            "M5,5 H19 V19 H5 Z M9,9 H15 V15 H9 Z M9,2 V5 M15,2 V5 M9,19 V22 M15,19 V22 M2,9 H5 M2,15 H5 M19,9 H22 M19,15 H22",
            "M2,5 H22 V17 H2 Z M6,9 V13 M10,9 V13 M14,9 V13 M18,9 V13 M5,17 V20 M10,17 V20 M15,17 V20 M20,17 V20",
            "M2,14 L5,5 H19 L22,14 V19 H2 Z M2,14 H22 M6,16.5 H7 M10,16.5 H11"
        ];
        for(int i=0;i<3;i++) {
            int index=i;
            var color=(SolidColorBrush)Chart.Colors[i];
            var tile=new DockPanel{LastChildFill=true};
            var chip=new Canvas{Width=24,Height=24};
            chip.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse(shapes[i]),Stroke=color,StrokeThickness=1.7,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round});
            var glyph=new Border{Width=37,Height=37,Background=new SolidColorBrush(color.Color){Opacity=.11},
                CornerRadius=new(9),VerticalAlignment=VerticalAlignment.Center,Margin=new(0,0,11,0),Child=chip};
            tile.Children.Add(glyph);
            var group=new StackPanel();
            group.Children.Add(Text(labels[i],13,color,true));
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            var value=Text("—",24,Ink,true);
            var unit=Text("%",14,Slate,true);unit.Margin=new(4,6,0,0);
            line.Children.Add(value);line.Children.Add(unit);group.Children.Add(line);
            tile.Children.Add(group);
            var root=new StackPanel();
            root.Children.Add(tile);
            var scale=new ScaleTransform(0,1);
            var track=new Grid{Height=3,Margin=new(0,6,0,0),Background=tint};
            track.Children.Add(new Border{RenderTransform=scale,Background=color,CornerRadius=new(1.5)});
            root.Children.Add(track);
            var b=new Button{Style=(Style)Resources["Flat"],Content=root,Padding=new(7,5,7,6),Margin=new(0,0,10,0),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=$"Highlight {labels[i]} on the timeline. Click again to show all."};
            // Give the content a stable width even when the sampled value has fewer digits.
            b.SizeChanged+=(_,_)=>root.Width=Math.Max(0,b.ActualWidth-16);
            b.Click+=(_,_)=>FocusMetric(Plot.Series==index?-1:index);
            Metrics.Children.Add(b);
            meters[i]=new(b,value,unit,scale);
        }
        emptyProcesses=Text("Process rates need two samples.",13,Slate);
        ProcessList.Children.Add(emptyProcesses);
        for(int i=0;i<5;i++) {
            var line=new DockPanel{Height=36};
            var value=Text("",13,Ink,true);
            value.TextAlignment=TextAlignment.Right;
            DockPanel.SetDock(value,Dock.Right);line.Children.Add(value);
            var track=new Grid{Width=96,Height=6,VerticalAlignment=VerticalAlignment.Center};
            track.Children.Add(new Border{CornerRadius=new(3),Background=tint});
            var scale=new ScaleTransform(0,1);
            var bar=new Border{CornerRadius=new(3),RenderTransform=scale};
            track.Children.Add(bar);
            DockPanel.SetDock(track,Dock.Right);line.Children.Add(track);
            var rank=Text((i+1).ToString("D2"),12,Slate);
            rank.FontFamily=new FontFamily("Consolas");rank.Width=31;
            line.Children.Add(rank);
            var name=Text("",14);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;
            name.Margin=new(0,0,12,0);
            line.Children.Add(name);ProcessList.Children.Add(line);
            rows[i]=new(line,name,value,bar,scale);
        }
    }
    void FocusMetric(int index) {
        Plot.Series=index;
        for(int i=0;i<3;i++) {
            var button=meters[i].Button;
            button.Opacity=index<0||index==i?1:.68;
            button.BorderBrush=index==i?Chart.Colors[i]:Brushes.Transparent;
            AutomationProperties.SetItemStatus(button,index==i?"Highlighted":"");
        }
    }
    void UpdateReadings(Frame? f) {
        for(int i=0;i<3;i++) {
            var meter=meters[i];
            double? v=i==0?f?.Cpu:i==1?f?.Memory:f?.Disk;
            meter.Value.Text=v?.ToString("0.#")??"—";
            meter.Unit.Visibility=VisibleIf(v!=null);
            AutomationProperties.SetName(meter.Button,$"Highlight {labels[i]}, {meter.Value.Text}"+(v==null?"":"%"));
            SetFill(meter.Fill,(v??0)/100);
        }
        ForegroundApp.Text=f?.App??"Waiting for Windows…";
        ResponseLabel.Text=f?.State switch {Response.Ready=>"Responding",Response.Timeout=>"Timed out",_=>"No response data"};
        ResponseLabel.Foreground=f?.State switch {Response.Ready=>Accent,Response.Timeout=>Alert,_=>Slate};
        var sorted=f?.Top.OrderByDescending(p=>io?p.Io:p.Cpu).Take(5).ToArray()??[];
        emptyProcesses.Visibility=VisibleIf(sorted.Length==0);
        for(int i=0;i<rows.Length;i++) {
            var row=rows[i];
            row.Line.Visibility=VisibleIf(i<sorted.Length);
            if(i>=sorted.Length)continue;
            var p=sorted[i];
            row.Name.Text=p.Name;row.Name.ToolTip=p.Name;
            row.Value.Width=io?101:63;
            row.Value.Text=io?$"{p.Io:0.##} MiB/s":$"{p.Cpu:0.#}%";
            row.Bar.Background=io?Chart.Colors[2]:Accent;
            SetFill(row.Fill,io?p.Io/Math.Max(.01,sorted[0].Io):p.Cpu/Math.Max(.01,sorted[0].Cpu));
        }
    }
}
