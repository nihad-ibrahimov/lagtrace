using System.Windows.Interop;
namespace LagTrace;

public sealed partial class Engine {
    public Incident? MarkLag(DateTimeOffset now) {
        if(sessionStart==null||last==null||(now-last.At).TotalSeconds is <0 or >3)return null;
        var points=Frames.Where(x=>x.At>=sessionStart&&x.At>now.AddSeconds(-60)).TakeLast(60).Select(Compact).ToArray();
        if(points.Length==0)return null;
        if(Data.Events.LastOrDefault(x=>x.Marked)?.Replay?.Last==points[^1].At)return null;
        // A subjective lag report must never increase the measured stall count.
        var peak=points.MaxBy(f=>Math.Max(f.Cpu/88,Math.Max(f.Memory/93,(f.Disk??0)/90)))!;
        var saved=new Incident(peak,0,new("User reported lag","Review the preceding minute. This mark does not count as a measured stall."),true) {
            Marked=true,Replay=new(points[^1].At,points[^1].At,points,Data.Fingerprint())
        };
        Data.Events.Add(saved);Data.Prune(now);
        return saved;
    }
}
public partial class MainWindow {
    const int ShortcutId=0x4C54;
    internal uint ShortcutKey {get;init;}=0x4C;
    [DllImport("user32",SetLastError=true)]static extern bool RegisterHotKey(nint h,int id,uint flags,uint key);
    [DllImport("user32")]static extern bool UnregisterHotKey(nint h,int id);
    HwndSource? hotSource;
    bool registered;
    internal bool Registered=>registered;
    void UpdateShortcut() {
        if(preview||ProbeTarget!=null)return;
        if(registered&&hotSource!=null){UnregisterHotKey(hotSource.Handle,ShortcutId);registered=false;}
        if(!Active||!engine.Data.Shortcut)return;
        if(hotSource==null) {
            hotSource=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            hotSource?.AddHook(HandleShortcut);
        }
        if(hotSource!=null)registered=RegisterHotKey(hotSource.Handle,ShortcutId,0x4003,ShortcutKey);
    }
    nint HandleShortcut(nint hwnd,int message,nint wparam,nint lparam,ref bool handled) {
        if(registered&&message==0x312&&wparam==ShortcutId) {
            handled=true;
            CaptureLag(false);
        }
        return 0;
    }
    internal void CaptureLag(bool open) {
        if(!Active)return;
        var saved=engine.MarkLag(DateTimeOffset.UtcNow);
        if(saved==null)return;
        Persist();
        if(open)ShowWhy(saved);
        else {
            if(!BackgroundOnly&&currentPage==Logs&&section==Section.Main)RefreshIncidents();
            if(!BackgroundOnly&&currentPage==Home)RefreshOverview();
            if(tray?.Visible==true&&engine.Data.DesktopAlerts)
                tray.ShowBalloonTip(2200,"LagTrace","Lag marked. Open Incidents to review it.",System.Windows.Forms.ToolTipIcon.Info);
        }
    }
}
