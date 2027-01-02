using System.ComponentModel;
namespace LagTrace;

internal readonly record struct CpuAccess(bool Driver,bool Service,bool ServiceBundled,bool DriverBundled) {
    public bool Automatic=>Driver&&Service;
    public bool Setup=>ServiceBundled&&!Automatic&&(Driver||DriverBundled);
    public string Prompt=>Driver?
        "Install the LagTrace CPU service for this Windows account?\n\nIt runs as LocalSystem on demand and returns only CPU temperatures. Remove it anytime in Settings.":
        "Install the signed PawnIO 2.2.0 hardware driver for this PC"+(Service?"?":" and the LagTrace CPU service for this account?")+
        "\n\nThe service runs as LocalSystem on demand. Remove it in LagTrace Settings. Other apps can use PawnIO, so remove the driver separately in Windows Settings.";
    public static string Result(int code)=>code switch {
        0=>"",
        PawnSetup.Restart=>"Restart Windows to finish CPU setup.",
        PawnSetup.Untrusted=>"Driver verification failed. Get a fresh copy of LagTrace.",
        PawnSetup.Failed=>"PawnIO installation failed. Check Windows driver restrictions.",
        5=>"A CPU service folder already exists. Check the original Windows account.",
        _=>"Setup incomplete. Check Windows permissions and try again."
    };
}

public partial class MainWindow {
    internal Func<CancellationToken,Task<ICpuReader>>? CpuProbe {get;init;}
    internal Func<CancellationToken,Task<ICpuReader>>? AutoCpuProbe {get;set;}
    ICpuReader? cpuReader;
    bool cpuStarting,cpuSetup,cpuDisabled;
    CpuAccess? cpuAccess;
    internal CpuAccess? CpuAccessPreview {get;set;}
    bool cpuRestart;
    int cpuFailures;
    long lastCpuUse,retryCpu;
    string cpuMessage="";
    CpuAccess Access=>CpuAccessPreview??(AutoCpuProbe!=null?new(true,true,true,true):
        cpuAccess??=new(CpuProbe!=null||CpuReader.Installed,CpuProbe==null&&!SimulateLimitedAccess&&CpuService.Installed,
            CpuService.Bundled&&!SimulateLimitedAccess,PawnSetup.Bundled));
    bool AutomaticCpu=>Access.Automatic&&!cpuRestart;
    bool CanSetupCpu=>Access.Setup&&!cpuRestart;
    void CpuButton(DockPanel header) {
        if(cpuRestart)return;
        if(!AutomaticCpu&&CanSetupCpu&&cpuReader==null) {
            var setup=ActionButton(cpuSetup?"Waiting…":"Set up CPU",()=>ChangeCpu(true));
            setup.IsEnabled=Active&&!cpuStarting&&!cpuSetup&&!installing;
            setup.ToolTip=Access.Driver?"Install the on-demand CPU reader.":"Includes the signed PawnIO driver and CPU reader.";
            RightSide(header,setup);
        }
        if(!Access.Driver)return;
        string label=cpuStarting?"Starting…":cpuReader!=null?"Stop CPU":
            AutomaticCpu?"Start CPU":CanSetupCpu?"Allow once":"Enable CPU";
        var button=ActionButton(label,ToggleCpu);
        button.IsEnabled=Active&&!cpuStarting&&!cpuSetup&&!installing;
        button.ToolTip=cpuReader!=null?"Stop CPU temperature readings for this session.":
            AutomaticCpu?"Resume automatic CPU readings.":"Allow a temporary CPU reader until paused or inactive for one minute.";
        RightSide(header,button);
    }
    string CpuHint=>cpuSetup?"Waiting for Windows setup…":cpuMessage!=""?cpuMessage:AutomaticCpu?
        cpuDisabled?"CPU readings off for this session.":cpuReader!=null?"CPU automatic  ·  On demand":"CPU automatic  ·  Connecting…":
        cpuReader!=null?"CPU reader active  ·  Stops after 1 min idle":
        CanSetupCpu?(Access.Driver?"Set up once for automatic readings, or allow this session only.":"CPU setup includes the signed PawnIO driver. No download needed."):
        Access.Driver?"CPU sensors require temporary Windows approval.":"Optional CPU sensors require PawnIO.";
    void CpuAccessCard() {
        if(!Access.Service&&!CanSetupCpu&&!cpuRestart)return;
        var card=Card("CPU temperatures",cpuRestart?CpuAccess.Result(PawnSetup.Restart):AutomaticCpu?
            "Automatic while viewing Thermal or recording games. The local reader stops when idle.":
            !Access.Driver?"Set up the included PawnIO driver and on-demand reader with one Windows approval.":
            "Approve once to install a local Windows service. It starts only when readings are needed.");
        void Option(bool add) {
            var button=ActionButton(cpuSetup?"Waiting…":add?"Set up CPU":"Remove CPU service",()=>ChangeCpu(add));
            button.IsEnabled=!cpuSetup&&!cpuStarting&&!installing;
            card.Children.Add(button);
        }
        if(CanSetupCpu)Option(true);
        if(Access.Service)Option(false);
        if(cpuMessage!=""&&!cpuRestart)card.Children.Add(Text(cpuMessage,13,Slate));
    }
    void RefreshCpuView() {
        if(closing||section!=Section.Main)return;
        if(currentPage==Thermal)ShowThermal();
        else if(currentPage==Settings)ShowPage(Settings);
    }
    void StopCpu(string message="") {
        cpuReader?.Dispose();cpuReader=null;cpuFailures=0;cpuMessage=message;
    }
    async void ChangeCpu(bool add) {
        if(cpuStarting||cpuSetup||installing||closing||SimulateLimitedAccess||CpuAccessPreview!=null)return;
        bool includeDriver=add&&!Access.Driver;
        string message=add?Access.Prompt:
            "Remove the LagTrace CPU service and stop automatic readings? PawnIO will stay installed.";
        if(MessageBox.Show(this,message,"CPU temperatures",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        cpuSetup=true;StopCpu();RefreshCpuView();
        try {
            int result=await Task.Run(()=>CpuService.Change(add,includeDriver));
            cpuRestart=result==PawnSetup.Restart;
            cpuMessage=CpuAccess.Result(result);
        }catch(Win32Exception e) when(e.NativeErrorCode==1223){cpuMessage="Setup cancelled.";}
        catch(Exception e) when(e is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException) {
            cpuMessage="Windows could not change CPU access.";
        }finally {
            cpuAccess=null;
            cpuSetup=false;cpuDisabled=false;retryCpu=0;RefreshCpuView();
            if(add&&cpuMessage==""&&ShowingThermal&&Active&&session!=null)RequestAutomaticCpu(session.Token);
        }
    }
    void ToggleCpu() {
        if(cpuStarting||cpuSetup||installing||!Active||session==null||CpuAccessPreview!=null)return;
        if(cpuReader!=null){cpuDisabled=AutomaticCpu;StopCpu();sensorHistory.Clear();ShowThermal();return;}
        cpuDisabled=false;retryCpu=0;
        _=OpenCpu(session.Token,AutomaticCpu);
    }
    async Task OpenCpu(CancellationToken token,bool automatic) {
        if(cpuStarting||cpuSetup||cpuReader!=null||token.IsCancellationRequested)return;
        cpuStarting=true;cpuMessage="";
        if(ShowingThermal)ShowThermal();
        try {
            var reader=automatic?await (AutoCpuProbe?.Invoke(token)??Task.Run(()=>CpuService.Connect(token),token)):
                CpuProbe==null?await CpuReader.Start(token):await CpuProbe(token);
            if(token.IsCancellationRequested||closing){reader.Dispose();return;}
            cpuReader=reader;
            lastCpuUse=Environment.TickCount64;
        }catch(Win32Exception e) when(e.NativeErrorCode==1223){cpuMessage="CPU access declined.";}
        catch(OperationCanceledException){if(!token.IsCancellationRequested)cpuMessage="CPU reader timed out.";}
        catch(Exception e) when(e is Win32Exception or IOException or InvalidOperationException or UnauthorizedAccessException) {
            cpuMessage="CPU reader unavailable. Check PawnIO.";
        }finally {
            if(automatic&&cpuReader==null&&!token.IsCancellationRequested)retryCpu=Environment.TickCount64+60000;
            cpuStarting=false;
            if(!closing&&(ShowingThermal||currentPage==Settings))RefreshCpuView();
        }
    }
    void RequestAutomaticCpu(CancellationToken token) {
        if(!cpuDisabled&&!cpuSetup&&!cpuStarting&&cpuReader==null&&Environment.TickCount64>=retryCpu&&AutomaticCpu)
            _=OpenCpu(token,true);
    }
    async Task<ThermalSample> ReadCpu(ThermalSample sample,CancellationToken token) {
        if(cpuReader is not {} reader)return sample;
        try {
            lastCpuUse=Environment.TickCount64;
            var heat=await reader.Read(token);
            if(reader!=cpuReader)return sample;
            if(heat.Any){cpuFailures=0;return heat.Apply(sample);}
            if(++cpuFailures<2)return sample;
        }catch(Exception e) when(e is IOException or InvalidOperationException or OperationCanceledException) {
            if(reader!=cpuReader||token.IsCancellationRequested)return sample;
        }
        StopCpu("No CPU sensor data. Check PawnIO and processor support.");
        retryCpu=Environment.TickCount64+60000;
        if(ShowingThermal)ShowThermal();
        return sample;
    }
}
