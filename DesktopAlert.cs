using System.Windows.Automation;

namespace LagTrace;

public partial class MainWindow
{
    Window? alert;
    TextBlock? alertTitle,alertInfo;
    readonly DispatcherTimer alertTimeout=new(){Interval=TimeSpan.FromSeconds(6)};
    internal Window? CurrentAlert=>alert;

    void DismissAlert() {
        alertTimeout.Stop();
        alert?.Close();
    }

    void ShowAlert() {
        DismissAlert();
        if(preview||closing||locked||SuggestionAlert!=null||MatchAlert!=null||!engine.Data.DesktopAlerts)return;
        var bounds=SystemParameters.WorkArea;
        double width=Math.Min(365,bounds.Width-24);
        var content=new StackPanel();
        var header=new DockPanel();
        var dismiss=ActionButton("×",DismissAlert);
        dismiss.Padding=new(8,2,8,3);
        AutomationProperties.SetName(dismiss,"Dismiss stall alert");
        DockPanel.SetDock(dismiss,Dock.Right);
        header.Children.Add(dismiss);
        alertTitle=Text("LagTrace  ·  Stall detected",15,Alert,true);
        header.Children.Add(alertTitle);
        content.Children.Add(header);
        alertInfo=Text("",13,Ink);
        alertInfo.Margin=new(0,6,0,10);
        alertInfo.TextWrapping=TextWrapping.NoWrap;
        alertInfo.TextTrimming=TextTrimming.CharacterEllipsis;
        content.Children.Add(alertInfo);
        var review=ActionButton("Review incidents  →",()=>{
            DismissAlert();Restore();ShowPage(Logs);
        });
        review.Padding=new(9,4,9,4);review.HorizontalAlignment=HorizontalAlignment.Left;
        review.Foreground=Accent;
        content.Children.Add(review);
        alert=new Window {
            Title="LagTrace stall alert",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStartupLocation=WindowStartupLocation.Manual,
            Width=width,Height=134,Left=bounds.Right-width-16,Top=bounds.Bottom-150,
            FontFamily=FontFamily,Background=(Brush)Resources["Surface"],
            Content=new Border{Child=content,BorderThickness=new(1),BorderBrush=tint,Padding=new(16,12,16,10)}
        };
        AutomationProperties.SetAutomationId(alert,"LagTraceStallAlert");
        alert.Closed+=(_,_)=>{alertTimeout.Stop();alert=null;alertTitle=alertInfo=null;};
        UpdateAlert();
        alert.Show();
        alertTimeout.Start();
    }
    void UpdateAlert() {
        if(alert==null||engine.Data.Events.LastOrDefault(i=>!i.Manual) is not {} entry)return;
        alertTitle!.Text=engine.Stalled?"LagTrace  ·  Stall detected":"LagTrace  ·  Stall recorded";
        alertTitle.Foreground=engine.Stalled?Alert:Accent;
        alertInfo!.Text=$"~{entry.Seconds:0.0} s   ·   {entry.Snapshot.App}";
    }
}
