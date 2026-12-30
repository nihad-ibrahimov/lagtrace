using System.Windows.Automation;

namespace LagTrace;

public partial class MainWindow {
    void ActivityPanel(Panel parent,GameReport report,GamePlot plot,StackPanel chart) {
        if(report.Background is not {} activity||activity.HitchSeconds==0)return;
        var box=ReportCard(parent,new(18,13,18,13));
        var header=new DockPanel();
        var info=Segment("How it works",()=>{});
        RightSide(header,info);
        header.Children.Add(IconLine("M3,19 V12 H7 V19 Z M10,19 V4 H14 V19 Z M17,19 V9 H21 V19 Z","Background activity",Accent,17));
        box.Children.Add(header);
        var about=Text("CPU and I/O are compared with the previous five samples. A flag needs a rise of at least 5 CPU percentage points and 50%, or 10 MiB/s and 100% for I/O. RAM means a working set increase of at least 64 MiB since the previous sample. I/O includes network and file transfers. Disk busy and RAM in the header are system-wide. The largest rise per metric is shown for each second.",13,Slate);
        about.Margin=new(0,6,0,10);about.Visibility=Visibility.Collapsed;box.Children.Add(about);
        info.Click+=(_,_)=>{about.Visibility=VisibleIf(about.Visibility==Visibility.Collapsed);info.Content=about.IsVisible?"Hide details":"How it works";};
        var note=Text("",13,Slate);note.Margin=new(0,4,0,5);box.Children.Add(note);
        var rows=new StackPanel();box.Children.Add(rows);
        var footer=new DockPanel{Margin=new(0,5,0,0)};
        var reset=Segment("Show overview",()=>plot.Select(-1,0));reset.Foreground=Accent;RightSide(footer,reset);
        footer.Children.Add(Text("Shared timing is a clue. It cannot establish what caused a hitch.",12,Slate));box.Children.Add(footer);
        var covered=activity.Covered.ToHashSet();
        var overview=activity.Signals.GroupBy(s=>(s.App,s.Metric)).OrderByDescending(g=>g.Count()).Select(g=>g.First()).Take(3).ToArray();
        var byTime=activity.Signals.ToLookup(s=>s.Second);
        void Refresh() {
            rows.Children.Clear();
            int second=plot.Selected;
            bool inspect=second>=0&&report.Points[second].Hitches>0;
            reset.Visibility=VisibleIf(inspect);
            if(!inspect) {
                note.Text=covered.Count==0?"No comparable samples during hitches. A stable five-second baseline is needed.":
                    $"Activity rose in {activity.MatchedSeconds:N0} of {covered.Count:N0} sampled hitch seconds."+
                    (covered.Count<activity.HitchSeconds?$"  {activity.HitchSeconds-covered.Count:N0} s had no baseline.":"")+
                    (activity.MatchedSeconds>HitchActivity.DetailLimit?$"  Details for the {HitchActivity.DetailLimit} longest matches.":"");
            }else {
                note.Text=Duration(second)+"   ·   "+(!covered.Contains(second)?"No comparable background readings for this second.":
                    byTime.Contains(second)?"Changes during this frame hitch":
                    activity.MatchedSeconds>HitchActivity.DetailLimit?"No details retained for this second.":"No sampled app crossed the activity thresholds.");
            }
            if(inspect&&activity.Context.FirstOrDefault(x=>x.Second==second) is {} host) {
                note.Text=$"{Duration(second)}   ·   System RAM {host.Memory:0.#}%";
                if(host.Disk.HasValue)note.Text+=$"   ·   Disk busy {host.Disk:0.#}%";
            }
            var items=inspect?byTime[second].ToArray():overview;
            if(items.Length==0)return;
            Grid Cells(params FrameworkElement[] fields) {
                var grid=new Grid();
                double[] widths=[.85,1.55,1,1.35,1.4,1.35,.2];
                for(int i=0;i<fields.Length;i++) {
                    grid.ColumnDefinitions.Add(new(){Width=new GridLength(widths[i],GridUnitType.Star)});
                    var cell=fields[i];
                    if(cell is TextBlock t){t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;}
                    cell.VerticalAlignment=VerticalAlignment.Center;
                    cell.Margin=new(0,0,4,0);Grid.SetColumn(cell,i);grid.Children.Add(cell);
                }
                return grid;
            }
            var headings=Cells(new[]{"Time","Application","Metric","Before","At hitch","Increase",""}.Select(s=>Text(s,12,Slate,true)).ToArray());
            rows.Children.Add(new Border{Child=headings,Background=chartWell,CornerRadius=new(6),Padding=new(12,6,12,6)});
            foreach(var s in items) {
                var (tag,unit,tone)=s.Metric switch {
                    AppMetric.Cpu=>("CPU","%",Accent),
                    AppMetric.Memory=>("RAM"," MiB",pingBlue),
                    _=>("I/O"," MiB/s",gatewayGold)
                };
                string before=Metric(s.Before,unit),now=Metric(s.Value,unit),delta="+"+Metric(s.Value-s.Before,s.Metric==AppMetric.Cpu?" pp":unit);
                var cells=Cells(Text(Duration(s.Second),13,Ink,true),Text(s.App,13,Ink,true),Bubble(tag,tone),
                    Text(before,13,Slate),Text(now,13,Ink),Text(delta,13,tone,true),Text("›",16,Slate));
                var description=$"{s.App}   ·   {tag}   {before} → {now}   ·   {Duration(s.Second)}";
                var row=new Button{Content=cells,Style=(Style)Resources["EventRow"],ToolTip=description};
                AutomationProperties.SetName(row,"Inspect background activity "+description);
                row.Click+=(_,_)=>{
                    plot.Select(s.Second,report.Points.Length>15?15:0);
                    plot.Focus();chart.BringIntoView();
                };
                rows.Children.Add(row);
            }
        }
        Refresh();plot.SelectionChanged+=Refresh;
    }
}
