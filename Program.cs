using Forms = System.Windows.Forms;
using Microsoft.Win32;

namespace LagTrace;

internal static class Program
{
    [STAThread]
    static void Main() {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("en-US");
        using var mutex=new Mutex(true,@"Local\LagTrace.Main",out bool first);
        using var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\LagTrace.Show");
        if(!first){wake.Set();return;}
        RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app=new Application();
        var window=new MainWindow(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LagTrace","history.json"));
        var registration=ThreadPool.RegisterWaitForSingleObject(wake,(_,_)=>window.Dispatcher.InvokeAsync(window.Restore),null,-1,false);
        try { app.Run(window); }
        finally {registration.Unregister(null);mutex.ReleaseMutex();}
    }
}

public partial class MainWindow : Window
{
    readonly string file;
    readonly Engine engine;
    readonly bool preview;
    Forms.NotifyIcon? tray;
    Forms.ContextMenuStrip? menu;
    System.Drawing.Icon? icon;
    CancellationTokenSource? session;
    bool paused,locked,closing,blocked,counterError;
    volatile bool writeError;
    internal Task PendingWrite {get;private set;}=Task.CompletedTask;
    internal nint? ProbeTarget {get;init;}
    int sinceWrite;
    bool Active=>!paused&&!locked&&!closing;

    public MainWindow(string path,bool preview=false) {
        this.preview=preview;
        file=path;
        History history;
        try { history=History.Read(file); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) {
            history=new();
            blocked=true;
        }
        engine=new(history);
        InitializeComponent();
        BuildMonitor();
        alertTimeout.Tick+=(_,_)=>DismissAlert();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        if(Icon is System.Windows.Media.Imaging.BitmapFrame frame && frame.Decoder!=null)
            Brand.Source=frame.Decoder.Frames.MaxBy(x=>x.PixelWidth);
        Plot.Pick+=SelectFrame;
        SizeChanged+=(_,_)=>ArrangeMonitor();
        StateChanged+=(_,_)=>{
            if(!IsVisible||WindowState==WindowState.Minimized)return;
            RefreshStatus();
            if(section!=Section.Main){RefreshSection();return;}
            if(currentPage==Home)RefreshOverview();
            else if(currentPage==Insights)RefreshInsights();
            else if(currentPage==Compare)RefreshComparison();
            else if(currentPage==Logs)RefreshIncidents();
        };
        SourceInitialized+=(_,_)=>{
            int dark=1;
            DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle,20,ref dark,sizeof(int));
        };
        ShowPage(Home);
        if(preview)return;
        Loaded+=Start;
        if(Environment.GetCommandLineArgs().Contains("--tray"))Loaded+=(_,_)=>HideWindow(this,new RoutedEventArgs());
        Closed+=(_,_)=>{
            closing=true;
            UpdateShortcut();
            SystemEvents.SessionSwitch-=SessionChanged;
            StopSession();
            tray?.Dispose();menu?.Dispose();icon?.Dispose();
            Persist();
            PendingWrite.GetAwaiter().GetResult();
        };
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint hwnd,int attribute,ref int value,int size);

    void Start(object sender,RoutedEventArgs e) {
        Loaded-=Start;
        SystemEvents.SessionSwitch+=SessionChanged;
        icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        menu=new Forms.ContextMenuStrip();
        menu.Items.Add("Show LagTrace",null,(_,_)=>Restore());
        menu.Items.Add("Pause",null,(_,_)=>Toggle(this,new RoutedEventArgs()));
        menu.Items.Add("Exit",null,(_,_)=>Close());
        menu.Items.Add("I felt lag",null,(_,_)=>CaptureLag(false));
        tray=new Forms.NotifyIcon{Icon=icon,Text="LagTrace",ContextMenuStrip=menu};
        tray.MouseClick+=(_,ev)=>{if(ev.Button==Forms.MouseButtons.Left)Restore();};
        UpdateSession();
    }

    internal void Restore() {
        if(closing)return;
        Show();
        if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
        Activate();
        if(tray!=null)tray.Visible=false;
        if(section==Section.Main)ShowPage(currentPage);
        else RefreshSection();
    }
    void HideWindow(object sender,RoutedEventArgs e) {
        if(tray?.Icon==null)return;
        tray.Visible=true;
        Hide();
    }
    void SessionChanged(object sender,SessionSwitchEventArgs e) {
        if(e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionUnlock)
            Dispatcher.InvokeAsync(()=>{locked=e.Reason==SessionSwitchReason.SessionLock;UpdateSession();});
    }
    void Toggle(object sender,RoutedEventArgs e) {
        paused=!paused;
        UpdateSession();
    }
    void StopSession() {
        session?.Cancel();
        session=null;
        engine.Break();
        DismissAlert();
    }
    void UpdateSession() {
        StopSession();
        UpdateShortcut();
        if(Active&&!preview) {
            session=new();
            _=Collect(session);
        } else if(!preview)Persist();
        RefreshStatus();
        if(currentPage==Home&&section==Section.Main)RefreshOverview();
    }

    async Task Collect(CancellationTokenSource source) {
        var token=source.Token;
        using(source)
        {
            Sampler? sampler=null;
            try {
                while(!token.IsCancellationRequested) {
                    try {
                        var frame=await Task.Run(async ()=>{
                            if(sampler==null) {
                                sampler=new Sampler();
                                sampler.MissEnded+=elapsed=>Dispatcher.InvokeAsync(()=>{
                                    if(!token.IsCancellationRequested)FinishStall(elapsed);
                                },DispatcherPriority.Send);
                            }
                            return await sampler.NextAsync(token,ProbeTarget).ConfigureAwait(false);
                        },token);
                        if(token.IsCancellationRequested)break;
                        counterError=false;
                        Accept(frame,sampler!.MissSeconds);
                    } catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception) {
                        sampler?.Dispose();sampler=null;
                        if(engine.Stalled)Persist();
                        engine.Break();counterError=true;RefreshStatus();
                        await Task.Delay(1000,token);
                    }
                }
            } catch(OperationCanceledException) when(token.IsCancellationRequested) {}
            finally { sampler?.Dispose(); }
        }
    }
    internal void FinishStall(double elapsed) {
        if(!engine.EndStall(elapsed))return;
        Persist();
        UpdateAlert();
        if(BackgroundOnly)return;
        RefreshStatus();
        if(section!=Section.Main){RefreshSection();return;}
        if(currentPage==Logs)RefreshIncidents();
        if(currentPage==Home&&chosen!=null)RefreshOverview();
    }
    bool BackgroundOnly=>!preview&&(!IsVisible||WindowState==WindowState.Minimized);
    internal void Accept(Frame frame,double? elapsed=null) {
        bool wasStalled=engine.Stalled;
        var newIncident=engine.Add(frame,elapsed);
        Hardware.SavePoint(engine.Data,frame,Hardware.Boot);
        if(newIncident||engine.ReplayCompleted||wasStalled&&!engine.Stalled||++sinceWrite>=(engine.Stalled?5:30))Persist();
        if(!preview&&DateTimeOffset.UtcNow>=nextScan&&engine.Data.TrackChanges&&!scanning)_=CheckChanges();
        if(newIncident)ShowAlert();
        else if(engine.NotifyRisk&&engine.Risk is {} risk&&engine.Data.DesktopAlerts&&!preview&&Active)
            ShowForecast(risk);
        else if(wasStalled)UpdateAlert();
        if(BackgroundOnly)return;
        RefreshStatus();
        if(section!=Section.Main) {
            if(section==Section.Why)RefreshTrace();
            else if(section==Section.Stats&&(newIncident||frame.At.Second%15==0))ShowStats(false);
            return;
        }
        if(currentPage==Insights&&frame.At.Second%30==0)RefreshInsights();
        else if(currentPage==Home&&chosen==null) RefreshOverview();
        else if(currentPage==Compare) RefreshComparison();
        else if(currentPage==Logs && (wasStalled||engine.Stalled))RefreshIncidents();
    }
    void Persist() {
        if(blocked||preview)return;
        sinceWrite=0;
        var snapshot=engine.Data.Snapshot();
        // Serialize off the dispatcher and preserve write order, including on shutdown.
        PendingWrite=PendingWrite.ContinueWith(_=>{
            bool failed;
            try {snapshot.Write(file);failed=false;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){failed=true;}
            if(writeError==failed)return;
            writeError=failed;
            Dispatcher.InvokeAsync(()=>{if(!closing)RefreshStatus();});
        },TaskScheduler.Default);
    }
    void RefreshStatus() {
        StateBadge.Visibility=VisibleIf(!ViewingPast||paused||locked||counterError);
        Status.Text=paused?"Paused":locked?"Locked":counterError?"Retrying":engine.Stalled?"Stall":"Live";
        StateBadge.Background=paused||locked?tint:counterError||engine.Stalled?warningSurface:selectedSurface;
        Light.Fill=Status.Foreground=paused||locked?Slate:counterError||engine.Stalled?Alert:Accent;
        Pause.Content=paused?"Resume":"Pause";
        Pause.Tag=paused?"M6,4 L20,12 6,20 Z":"M8,5 V19 M16,5 V19";
        if(tray!=null&&menu!=null) {
            menu.Items[1].Text=(string)Pause.Content;
            tray.Text="LagTrace • "+Status.Text;
        }
        Footer.Text=blocked?"History could not be read. This session is in memory only. See Settings.":
            writeError?"History could not be saved. Check access to the local folder.":
            counterError?"Windows counters are unavailable. Retrying automatically.":
            "";
        Footer.Visibility=VisibleIf(Footer.Text.Length>0);
    }
}
