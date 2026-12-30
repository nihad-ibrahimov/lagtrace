using System.Windows.Automation;

namespace LagTrace;

public partial class MainWindow {
    const string FreezeGlyph="M3,11 A8,8 0 1 1 19,11 A8,8 0 1 1 3,11 M17,17 L22,22 M5,11 H8 L10,7 L12,15 L14,11 H17";
    void PhaseTable(Panel parent,FreezeAutopsy data,bool game) {
        var grid=new Grid();
        foreach(double weight in new[]{1.2,1,1,1})grid.ColumnDefinitions.Add(new(){Width=new GridLength(weight,GridUnitType.Star)});
        var mid=new Border{Background=warningSurface,CornerRadius=new(6)};
        Grid.SetColumn(mid,2);Grid.SetRowSpan(mid,data.Rows.Length+1);grid.Children.Add(mid);
        void Row(params string[] values) {
            int n=grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
            for(int i=0;i<values.Length;i++) {
                var label=Text(values[i],n==0?12:14,i==2?Alert:n==0||i==0?Slate:Ink,n==0||i==2);
                label.Margin=new(12,4,4,4);Grid.SetRow(label,n);Grid.SetColumn(label,i);
                grid.Children.Add(label);
            }
        }
        Row(game?"1 s samples":"Checks",$"Before  ·  {data.Before}",$"During  ·  {data.During}",$"After  ·  {data.After}");
        foreach(var m in data.Rows) {
            string Format(double? value)=>m.Label=="Longest frame"?PeakText(value):Metric(value,m.Unit);
            Row(m.Label,Format(m.Before),Format(m.During),Format(m.After));
        }
        parent.Children.Add(new Border{Child=grid,Background=chartWell,CornerRadius=new(7),Padding=new(2,4,2,4),Margin=new(0,9,0,6)});
        parent.Children.Add(Text(game?
            "Medians on either side, peaks during. A long frame is counted once even if it spans several seconds. Ping uses replies only.":
            "Medians of up to five responsive checks on each side. The middle shows each metric’s peak during missed checks.",12,Slate));
        if(data.Evidence!="") {
            var info=Text(data.Evidence,13,Ink);
            info.Margin=new(0,7,0,0);parent.Children.Add(info);
        }
    }
    void DesktopAutopsy(Panel parent,FreezeAutopsy data) {
        var title=new DockPanel{Margin=new(0,12,0,0)};
        RightSide(title,Bubble(data.Status,data.Status=="App responded again"?Accent:gatewayGold));
        title.Children.Add(IconLine(FreezeGlyph,"Freeze Autopsy",Accent,16));
        parent.Children.Add(title);
        PhaseTable(parent,data,false);
    }
    void GameAutopsy(Panel parent,GameReport r,GamePlot plot,FrameworkElement chart,WrapPanel keys) {
        var bursts=HitchBurst.Group(r);
        if(bursts.Length==0)return;
        int worst=Array.IndexOf(bursts,bursts.MaxBy(x=>r.Points[x.Peak].Peak)!);
        var box=ReportCard(parent);
        var head=new DockPanel();box.Children.Add(head);
        var nav=Across();RightSide(head,nav);
        head.Children.Add(IconLine(FreezeGlyph,"Freeze Autopsy",Accent,17));
        var jump=Segment("Freeze Autopsy  ↓",()=>box.BringIntoView());
        jump.Foreground=Accent;keys.Children.Add(jump);
        int index=worst;
        void Select(int i) {
            if(i<0||i>=bursts.Length)return;
            plot.Select(bursts[i].Peak,r.Points.Length>15?15:0);
        }
        var previous=Segment("‹  Earlier",()=>Select(index-1));
        var counter=Text("",13,Slate,true);
        var next=Segment("Later  ›",()=>Select(index+1));
        if(bursts.Length>1){
            nav.Children.Add(previous);nav.Children.Add(counter);nav.Children.Add(next);
        }
        var focus=Segment("View peak  ↑",()=>{Select(index);plot.Focus();chart.BringIntoView();});
        focus.Foreground=pingBlue;nav.Children.Add(focus);
        var body=new StackPanel();box.Children.Add(body);
        int displayed=-1;
        void Update() {
            int point=plot.Selected;
            // A normal frame or a ping-only selection is not a new hitch.
            index=point<0||r.Points[point].Hitches==0?worst:Array.FindIndex(bursts,x=>point>=x.Start&&point<=x.End);
            if(displayed==index)return;
            displayed=index;
            var burst=bursts[index];
            previous.IsEnabled=index>0;next.IsEnabled=index<bursts.Length-1;
            counter.Text=$"{index+1:N0} / {bursts.Length:N0}";
            string span=Duration(burst.Start)+(burst.End>burst.Start?" – "+Duration(burst.End):"");
            AutomationProperties.SetName(focus,"Inspect hitch peak at "+Duration(burst.Peak));
            var result=FreezeAutopsy.Game(r,burst);
            body.Children.Clear();
            var title=new DockPanel{Margin=new(0,8,0,1)};
            RightSide(title,Bubble(result.Status,result.After>=2?Accent:gatewayGold));
            string label=index==worst?"Worst burst":"Hitch burst";
            title.Children.Add(Text($"{label}   {span}    /    {burst.Hitches:N0} slow frame"+(burst.Hitches==1?"":"s"),15,Ink,true));
            body.Children.Add(title);
            PhaseTable(body,result,true);
            var action=Text("Try next    "+result.Next,13,Accent,true);action.Margin=new(0,6,0,4);body.Children.Add(action);
            body.Children.Add(Text("Adjacent seconds with slow frames form one burst. Shared timing cannot establish a cause.",12,Slate));
        }
        Update();plot.SelectionChanged+=Update;
    }
}
