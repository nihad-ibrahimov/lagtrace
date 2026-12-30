using System.Globalization;
using System.Windows.Automation;

namespace LagTrace;

// Rendering uses one path per series. Cursor movement reuses the cached paths.
internal sealed class GamePlot : FrameworkElement {
    static readonly Brush GridLine=ColorBrush(46,60,78),Muted=ColorBrush(168,185,204),Mint=ColorBrush(83,230,191),
        Blue=ColorBrush(114,183,255),Gold=ColorBrush(255,195,100),Red=ColorBrush(255,135,148);
    static SolidColorBrush ColorBrush(byte r,byte g,byte b) {
        var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;
    }
    const double Left=110,Right=30,Top=10,Row=93,Track=66;
    readonly GamePoint[] values;
    readonly bool frames,cpu,ping;
    readonly double threshold;
    DrawingGroup? cache;
    int first,last,hover=-1,focus=-1;
    public int WindowSeconds {get;private set;}
    public int Selected=>focus;
    public event Action<GamePoint?>? Inspect;
    public event Action? SelectionChanged;
    int Lanes=>(frames||cpu?1:0)+(ping?1:0);
    double Span=>Math.Max(1,ActualWidth-Left-Right);
    double X(int second)=>Left+(second-first)*Span/Math.Max(1,last-first);
    static string Clock(int second)=>second>=3600?$"{second/3600}:{second/60%60:00}:{second%60:00}":$"{second/60:00}:{second%60:00}";
    public GamePlot(GameReport data,bool interactive=true) {
        values=data.Points;threshold=data.Threshold;
        frames=data.Frames>0;cpu=!frames&&values.Any(p=>p.Cpu.HasValue);
        ping=values.Any(p=>p.Internet.HasValue||p.Gateway.HasValue);
        last=values.Length-1;
        Height=Top+Row*Math.Max(1,Lanes)+6;
        Focusable=interactive;Cursor=interactive?Cursors.Cross:Cursors.Arrow;
        AutomationProperties.SetName(this,"Performance timeline. Left and right arrows step through seconds. Escape resets the view.");
        SizeChanged+=(_,_)=>{cache=null;InvalidateVisual();};
        MouseLeave+=(_,_)=>{hover=-1;Readout();};
        MouseMove+=(_,e)=>{
            int i=Nearest(e.GetPosition(this).X);
            if(i!=hover){hover=i;Readout();}
        };
        if(!interactive)return;
        MouseLeftButtonDown+=(_,e)=>{
            Focus();
            int i=Nearest(e.GetPosition(this).X);
            Select(i==focus?-1:i,WindowSeconds);e.Handled=true;
        };
        KeyDown+=(_,e)=>{
            int start=focus>=0?focus:hover>=0?hover:first;
            switch(e.Key) {
                case Key.Left:Select(start-1<0?0:start-1,WindowSeconds);break;
                case Key.Right:Select(Math.Min(values.Length-1,start+1),WindowSeconds);break;
                case Key.Home:Select(0,WindowSeconds);break;
                case Key.End:Select(values.Length-1,WindowSeconds);break;
                case Key.Escape:Select(-1,0);break;
                default:return;
            }
            e.Handled=true;
        };
    }
    int Nearest(double x) {
        int i=Math.Clamp((int)Math.Round((x-Left)/Span*(last-first))+first,first,last);
        if(last-first<=Span)return i;
        // Prefer the most significant event when several seconds share a pixel.
        int radius=(int)Math.Ceiling((last-first)/Span*.5);
        int best=i;
        double Score(GamePoint p)=>Math.Max(p.Hitches>0?p.Peak??0:0,
            Math.Max(p.PingSpike?p.Internet<0?1000:p.Internet??0:0,p.GatewaySpike?p.Gateway<0?1000:p.Gateway??0:0));
        for(int s=Math.Max(first,i-radius);s<=Math.Min(i+radius,last);s++)
            if(Score(values[s])>Score(values[best]))best=s;
        return best;
    }
    public void Select(int index,int seconds) {
        hover=-1;focus=Math.Clamp(index,-1,values.Length-1);
        int n=seconds>0?Math.Min(seconds,values.Length):values.Length;
        if(seconds>0&&focus<0)focus=values.Length-1;
        int begin=first;
        if(seconds==0||WindowSeconds!=seconds||focus<first||focus>last)
            begin=Math.Clamp(focus-n/2,0,values.Length-n);
        if(first!=begin||last!=begin+n-1)cache=null;
        first=begin;last=first+n-1;WindowSeconds=seconds;
        Readout();SelectionChanged?.Invoke();
    }
    void Readout() {
        int i=focus>=0?focus:hover;
        Inspect?.Invoke(i>=0?values[i]:null);InvalidateVisual();
    }
    static double Ceiling(double x) {
        var scale=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(1,x))));
        return Math.Ceiling(x/scale*2)*scale/2;
    }
    // A compressed axis for long stalls keeps ordinary frames readable without clipping outliers.
    internal static double Ratio(double ms,double max,bool log)=>log?Math.Log(1+ms/5)/Math.Log(1+max/5):ms/max;
    void DrawBase(DrawingContext dc) {
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face=new Typeface("Segoe UI");
        void Label(string text,double x,double y,Brush color,double size=12,bool centered=false) {
            var ft=new FormattedText(text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,face,size,color,dpi);
            dc.DrawText(ft,new(centered?Math.Min(ActualWidth-ft.Width,x-ft.Width/2):x,y));
        }
        var grid=new Pen(GridLine,1);
        if(Lanes==0){Label("Waiting for the first sample…",0,25,Muted,14);return;}
        int steps=Math.Min(Math.Max(2,(int)(Span/112)),last-first);
        for(int k=0;k<=steps;k++) {
            int i=first+(int)Math.Round((double)k*(last-first)/Math.Max(1,steps));
            dc.DrawLine(grid,new(X(i),Top),new(X(i),Top+Row*(Lanes-1)+Track));
            Label(Clock(i),X(i),Top+Row*(Lanes-1)+Track+6,Muted,12,true);
        }
        void Lane(int row,string label,Brush color,double bound,bool log,bool percent=false) {
            double top=Top+row*Row;
            Label(label,0,top+7,color,13);
            string cap=percent?"100%":bound>=1000?$"{bound/1000:0.##} s":$"{bound:0} ms";
            Label("0 – "+cap,0,top+27,Muted,12);
            if(log)Label("Log scale",0,top+44,Muted,11);
            foreach(double y in new[]{top,top+Track*.5,top+Track})dc.DrawLine(grid,new(Left,y),new(Left+Span,y));
        }
        void Trace(Func<GamePoint,double?> get,Func<GamePoint,bool> spike,int row,Brush brush,double max,bool log) {
            double baseline=Top+row*Row+Track;
            var path=new StreamGeometry();var area=new StreamGeometry();
            var line=path.Open();var fill=area.Open();
            bool started=false;double lastX=0;
            var markers=new List<Point>();
            var cross=new Pen(Red,2);
            void End() {
                if(started)fill.LineTo(new(lastX,baseline),true,false);
                started=false;
            }
            for(int i=first;i<=last;i++) {
                var p=values[i];double? v=get(p);double x=X(i);
                if(v==null||v<0) {
                    End();
                    if(v==-1) {
                        double y=baseline-Track+5;
                        dc.DrawLine(cross,new(x-3,y-3),new(x+3,y+3));
                        dc.DrawLine(cross,new(x+3,y-3),new(x-3,y+3));
                    }
                    continue;
                }
                var pt=new Point(x,baseline-Track*Ratio(v.Value,max,log));
                if(started)line.LineTo(pt,true,false);
                else {
                    line.BeginFigure(pt,false,false);
                    fill.BeginFigure(new(x,baseline),true,true);started=true;
                    dc.DrawEllipse(brush,null,pt,1.8,1.8);
                }
                fill.LineTo(pt,true,false);lastX=x;
                if(spike(p))markers.Add(pt);
            }
            End();line.Close();fill.Close();
            var c=((SolidColorBrush)brush).Color;
            dc.DrawGeometry(new LinearGradientBrush(Color.FromArgb(62,c.R,c.G,c.B),Color.FromArgb(4,c.R,c.G,c.B),90),null,area);
            dc.DrawGeometry(null,new Pen(brush,1.5){LineJoin=PenLineJoin.Round},path);
            foreach(var pt in markers)dc.DrawEllipse(Red,null,pt,2.6,2.6);
        }
        double peak=20,network=20;
        for(int i=first;i<=last;i++){
            peak=Math.Max(peak,values[i].Peak??0);
            network=Math.Max(network,Math.Max(values[i].Gateway??0,values[i].Internet??0));
        }
        if(frames||cpu) {
            double max=cpu?100:Ceiling(peak);
            bool log=frames&&max>180;
            Lane(0,cpu?"CPU usage":"Peak frame",Mint,max,log,cpu);
            if(frames&&threshold<max) {
                double y=Top+Track*(1-Ratio(threshold,max,log));
                dc.DrawLine(new Pen(Red,.8){DashStyle=DashStyles.Dash},new(Left,y),new(Left+Span,y));
            }
            Trace(p=>cpu?p.Cpu:p.Peak,p=>p.Hitches>0,0,Mint,max,log);
        }
        if(ping) {
            int row=Lanes-1;double max=Ceiling(network);bool log=max>300;
            Lane(row,"Latency",Blue,max,log);
            Trace(p=>p.Internet,p=>p.PingSpike,row,Blue,max,log);
            Trace(p=>p.Gateway,p=>p.GatewaySpike,row,Gold,max,log);
        }
    }
    protected override void OnRender(DrawingContext dc) {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        if(cache==null) {
            cache=new DrawingGroup();
            using(var ctx=cache.Open())DrawBase(ctx);
            cache.Freeze();
        }
        dc.DrawDrawing(cache);
        int i=focus>=0?focus:hover;
        if(i<0||Lanes==0)return;
        double x=X(i);
        dc.DrawLine(new Pen(Brushes.White,1.3),new(x,Top),new(x,Top+Row*(Lanes-1)+Track));
        dc.DrawEllipse(Brushes.White,null,new(x,Top),3,3);
    }
}
