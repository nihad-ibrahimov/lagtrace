using System.Globalization;

namespace LagTrace;

public sealed class Chart : FrameworkElement
{
    public static readonly Brush[] Colors = {
        new SolidColorBrush(Color.FromRgb(83,230,191)),
        new SolidColorBrush(Color.FromRgb(144,158,255)),
        new SolidColorBrush(Color.FromRgb(255,183,83))
    };
    static readonly Brush TextColor = new SolidColorBrush(Color.FromRgb(151,168,189));
    static readonly Brush Red = new SolidColorBrush(Color.FromRgb(255,132,145));
    static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(20,26,35));
    static readonly Pen GridLine = new(new SolidColorBrush(Color.FromRgb(46,56,71)),1){DashStyle=new DashStyle(new[]{3d,4},0)};
    static readonly Brush Miss = new SolidColorBrush(Color.FromArgb(34,255,101,118));
    static readonly Typeface Face = new("Consolas");
    static readonly Brush Wash=new LinearGradientBrush(Color.FromArgb(65,83,230,191),Color.FromArgb(1,83,230,191),90);
    const int Left=40;
    double Right=>ActualWidth-9;
    double Bottom=>ActualHeight-26;
    Frame[] samples=[];
    Frame? selected;
    double? hover;
    double seconds;
    int series=-1,lastRange;
    Frame? lastSample;
    DrawingGroup? grid,curves;
    Size drawnSize;
    double drawnDpi;
    readonly TranslateTransform pan=new();
    readonly TranslateTransform[] tips=[new(),new(),new()];
    readonly Dictionary<(Brush,string),FormattedText> labels=new();
    public int Series {
        get=>series;
        set {
            if(series==value)return;
            series=value;curves=null;StopMotion();InvalidateVisual();
        }
    }
    void StopMotion() {
        if(pan.HasAnimatedProperties)pan.BeginAnimation(TranslateTransform.XProperty,null);
        foreach(var tip in tips)
            if(tip.HasAnimatedProperties)tip.BeginAnimation(TranslateTransform.YProperty,null);
    }
    public event Action<Frame?>? Pick;

    public void ShowFrames(IReadOnlyList<Frame> frames,Frame? chosen,int range,bool motion) {
        var latest=frames.Count>0?frames[^1]:null;
        var old=lastSample;
        bool advancing=motion&&selected==null&&old!=null&&latest!=null&&!IsMouseOver&&lastRange==range;
        selected=chosen;
        if(!motion)StopMotion();
        if(ReferenceEquals(old,latest)&&range==lastRange&&frames.Count>=samples.Length) {
            InvalidateVisual();return;
        }
        double previousSeconds=seconds;
        lastSample=latest;lastRange=range;
        seconds=range;
        var cutoff=latest?.At.AddSeconds(-range);
        samples=latest==null?[]:frames.Where(f=>f.At>=cutoff).ToArray();
        if(range==60 && samples.Length>0)
            seconds=Math.Clamp((samples[^1].At-samples[0].At).TotalSeconds,10,60);
        if(range>300&&samples.Length>0)
            seconds=Math.Max(5,(samples[^1].At-samples[0].At).TotalSeconds);
        grid=curves=null;
        StopMotion();
        if(advancing&&Math.Abs(previousSeconds-seconds)<.01&&Right>Left) {
            double gap=(latest!.At-old!.At).TotalSeconds;
            if(gap is >0 and <=1.6) {
                pan.BeginAnimation(TranslateTransform.XProperty,MainWindow.Transition(gap*(Right-Left)/seconds,0,280));
                for(int i=0;i<3;i++)
                    if(Metric(old,i) is double prior && Metric(latest,i) is double value)
                        tips[i].BeginAnimation(TranslateTransform.YProperty,MainWindow.Transition(Y(prior)-Y(value),0,280));
            }
        }
        InvalidateVisual();
    }
    double X(Frame f)=>Right-(samples[^1].At-f.At).TotalSeconds/seconds*(Right-Left);
    double Y(double value)=>Bottom-value/100*(Bottom-9);
    static double? Metric(Frame f,int i)=>i switch {0=>f.Cpu,1=>f.Memory,_=>f.Disk};
    void Label(DrawingContext dc,string text,double x,double y,double align=0,Brush? color=null) {
        var key=(color??TextColor,text);
        if(!labels.TryGetValue(key,out var label)) {
            if(labels.Count>192)labels.Clear();
            labels[key]=label=new FormattedText(text,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                Face,12,color??TextColor,drawnDpi);
        }
        dc.DrawText(label,new Point(x-label.Width*align,y));
    }
    void DrawGrid(DrawingContext dc) {
        for(int p=0;p<=100;p+=25) {
            dc.DrawLine(GridLine,new(Left,Y(p)),new(Right,Y(p)));
            Label(dc,p+"%",Left-9,Y(p)-8,1);
        }
        for(int i=0;i<=5;i++) {
            double x=Left+(Right-Left)*i/5;
            dc.DrawLine(GridLine,new(x,9),new(x,Bottom));
            if(samples.Length>0)Label(dc,samples[^1].At.ToLocalTime().AddSeconds(-seconds*(5-i)/5).ToString("HH:mm:ss"),
                x,Bottom+9,i==0?0:i==5?1:.5);
        }
    }
    void DrawCurves(DrawingContext dc) {
        double half=Math.Max(2,(Right-Left)/seconds/2);
        Frame? previous=null;
        foreach(var f in samples) {
            if(f.State==Response.Timeout) {
                double x=X(f);
                dc.DrawRectangle(Miss,null,new Rect(Math.Max(Left,x-half),9,Math.Min(Right,x+half)-Math.Max(Left,x-half),Bottom-9));
                if(previous?.State!=Response.Timeout || (f.At-previous.At).TotalSeconds>2.5) {
                    dc.DrawLine(new Pen(Red,1),new(x,9),new(x,Bottom));
                    dc.DrawEllipse(Red,new Pen(Panel,1.5),new(x,9),4,4);
                }
            }
            previous=f;
        }
        // Each contiguous CPU segment has its own fill so a pause leaves a genuine gap.
        var area=new StreamGeometry();
        using(var fill=area.Open()) {
            Frame? prior=null;
            foreach(var f in samples) {
                if(prior==null||(f.At-prior.At).TotalSeconds>2.5) {
                    if(prior!=null)fill.LineTo(new(X(prior),Bottom),false,false);
                    fill.BeginFigure(new(X(f),Bottom),true,true);
                }
                fill.LineTo(new(X(f),Y(f.Cpu)),false,false);
                prior=f;
            }
            fill.LineTo(new(Right,Bottom),false,false);
        }
        if(series<=0)dc.DrawGeometry(Wash,null,area);
        for(int i=2;i>=0;i--) {
            if(series>=0&&series!=i)dc.PushOpacity(.18);
            var path=new StreamGeometry();
            using(var ctx=path.Open()) {
                Frame? prior=null;
                foreach(var f in samples) {
                    if(Metric(f,i) is not double v) {prior=null;continue;}
                    Point pt=new(X(f),Y(v));
                    if(prior==null || (f.At-prior.At).TotalSeconds>2.5) ctx.BeginFigure(pt,false,false);
                    else ctx.LineTo(pt,true,true);
                    prior=f;
                }
            }
            dc.DrawGeometry(null,new Pen(Colors[i],series==i?2.7:i==0?2.2:1.8){LineJoin=PenLineJoin.Round},path);
            if(series>=0&&series!=i)dc.Pop();
        }
    }
    static DrawingGroup Layer(Action<DrawingContext> render) {
        var layer=new DrawingGroup();
        using(var context=layer.Open())render(context);
        layer.Freeze();
        return layer;
    }
    protected override void OnRender(DrawingContext dc) {
        if(Right<=Left||Bottom<=10||seconds==0)return;
        var dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if(drawnSize!=RenderSize||drawnDpi!=dpi) {
            drawnSize=RenderSize;drawnDpi=dpi;
            labels.Clear();grid=curves=null;
        }
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        dc.DrawDrawing(grid??=Layer(DrawGrid));
        if(samples.Length==0) { Label(dc,"Waiting for a sample…",ActualWidth/2,Y(50)-10,.5);return; }
        dc.PushClip(new RectangleGeometry(new Rect(Left-4,0,Right-Left+4,Bottom+6)));
        dc.PushTransform(pan);
        dc.DrawDrawing(curves??=Layer(DrawCurves));
        dc.Pop();
        dc.Pop();
        var focus=selected??samples[^1];
        if(!samples.Contains(focus))return;
        double marker=X(focus);
        if(selected!=null) dc.DrawLine(new Pen(TextColor,1),new(marker,5),new(marker,Bottom));
        for(int i=0;i<3;i++)
            if((series<0||i==series)&&Metric(focus,i) is double val) {
                dc.PushTransform(tips[i]);
                dc.PushOpacity(.14);
                dc.DrawEllipse(Colors[i],null,new(marker,Y(val)),8,8);
                dc.Pop();
                dc.DrawEllipse(Colors[i],new Pen(Panel,1.5),new(marker,Y(val)),4.5,4.5);
                dc.Pop();
            }
        if(hover is double pointer && !IsMouseCaptured && Closest(pointer) is Frame hit) {
            double x=X(hit);
            dc.DrawLine(new Pen(TextColor,1){DashStyle=DashStyles.Dash},new(x,9),new(x,Bottom));
            double left=x>Right-155?x-150:x+10;
            dc.DrawRoundedRectangle(Panel,new Pen(TextColor,1),new Rect(left,13,140,102),6,6);
            Label(dc,hit.At.ToLocalTime().ToString("HH:mm:ss"),left+12,22,0,Brushes.White);
            if(hit.State==Response.Timeout)Label(dc,"Miss",left+124,22,1,Red);
            string[] names={"CPU","Memory","Disk"};
            for(int i=0;i<3;i++) {
                Label(dc,names[i],left+12,45+20*i,0,Colors[i]);
                Label(dc,Metric(hit,i) is double v?$"{v:0.#}%":"—",left+126,45+20*i,1,Brushes.White);
            }
        }
    }
    Frame? Closest(double x) {
        if(samples.Length==0)return null;
        int lo=0,hi=samples.Length-1;
        while(lo<hi) {
            int mid=(lo+hi)/2;
            if(X(samples[mid])<x)lo=mid+1;else hi=mid;
        }
        var nearest=lo>0&&x<(X(samples[lo-1])+X(samples[lo]))*.5?samples[lo-1]:samples[lo];
        return Math.Abs(X(nearest)-x)<=Math.Max(5,(Right-Left)*1.3/seconds)?nearest:null;
    }
    void SelectAt(double x) {
        if(Closest(x) is Frame hit && hit!=selected)Pick?.Invoke(hit);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
        Focus();CaptureMouse();SelectAt(e.GetPosition(this).X);e.Handled=true;
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        StopMotion();
        var prior=hover.HasValue?Closest(hover.Value):null;
        hover=e.GetPosition(this).X;
        if(IsMouseCaptured)SelectAt(hover.Value);
        else if(!ReferenceEquals(prior,Closest(hover.Value)))InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e) {hover=null;InvalidateVisual();}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
        ReleaseMouseCapture();InvalidateVisual();
    }
    protected override void OnKeyDown(KeyEventArgs e) {
        if(samples.Length==0)return;
        int index=selected==null?samples.Length-1:Array.IndexOf(samples,selected);
        switch(e.Key) {
            case Key.Left: Pick?.Invoke(samples[Math.Max(0,index-1)]);break;
            case Key.Right: Pick?.Invoke(samples[Math.Min(samples.Length-1,index+1)]);break;
            case Key.Home: Pick?.Invoke(samples[0]);break;
            case Key.End: case Key.Escape: Pick?.Invoke(null);break;
            default:return;
        }
        e.Handled=true;
    }
}
