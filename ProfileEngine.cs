using System.Text;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace LagTrace;

// Every write and restore goes through the same process handle. A reused PID cannot inherit a lease.
internal sealed class ProfileEngine : IDisposable {
    [DllImport("kernel32")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(SafeProcessHandle h,int flags,StringBuilder path,ref int length);
    [DllImport("kernel32")] static extern uint GetPriorityClass(SafeProcessHandle h);
    [DllImport("kernel32")] static extern bool SetPriorityClass(SafeProcessHandle h,uint value);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(SafeProcessHandle h,uint timeout);
    [DllImport("kernel32")] static extern bool ProcessIdToSessionId(int pid,out int session);
    [DllImport("advapi32")] static extern bool OpenProcessToken(SafeProcessHandle h,int access,out SafeAccessTokenHandle token);
    [DllImport("kernel32")] static extern bool IsProcessCritical(SafeProcessHandle h,out bool critical);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window,out int pid);
    [StructLayout(LayoutKind.Sequential)] struct Power { public uint Version,Control,State; }
    [DllImport("kernel32")] static extern bool GetProcessInformation(SafeProcessHandle h,int kind,ref Power info,int size);
    [DllImport("kernel32")] static extern bool SetProcessInformation(SafeProcessHandle h,int kind,ref Power info,int size);
    const uint Idle=0x40,Below=0x4000,Normal=0x20;
    static readonly int Session=ProcessIdToSessionId(Environment.ProcessId,out int sid)?sid:-1;
    static SecurityIdentifier? User() {using var me=WindowsIdentity.GetCurrent();return me.User;}
    static readonly SecurityIdentifier? Owner=User();
    static string? Image(SafeProcessHandle h) {
        int length=1024;
        var buf=new StringBuilder(length);
        return !h.IsInvalid&&QueryFullProcessImageName(h,0,buf,ref length)?buf.ToString():null;
    }
    internal static string[] VisibleApps() {
        var paths=new HashSet<string>(ProfileRules.Paths);
        foreach(var p in Process.GetProcesses())using(p) {
            try {
                if(p.Id==Environment.ProcessId||!ProcessIdToSessionId(p.Id,out int session)||session!=Session||p.MainWindowHandle==0)continue;
                using var h=OpenProcess(0x1000,false,p.Id);
                if(Image(h) is {} path&&ProfileRules.Allowed(path)&&Mine(h))paths.Add(path);
            }catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or System.Security.SecurityException or UnauthorizedAccessException){}
        }
        return paths.OrderBy(Path.GetFileName,ProfileRules.Paths).ToArray();
    }
    static string? Lookup(int pid) {
        using var h=OpenProcess(0x1000,false,pid);
        return Image(h);
    }
    static bool Mine(SafeProcessHandle h) {
        if(Owner==null||!IsProcessCritical(h,out bool critical)||critical||!OpenProcessToken(h,8,out var token))return false;
        using(token)using(var identity=new WindowsIdentity(token.DangerousGetHandle()))return identity.User is {} sid&&Owner.Equals(sid);
    }
    sealed class Lease(SafeProcessHandle handle,uint initial,string path) : IDisposable {
        readonly uint original=initial;
        uint applied=initial;
        Power? before;
        bool overridden,ecoOverride;
        public string Path=>path;
        public bool Exited=>WaitForSingleObject(handle,0)==0;
        public bool Changed=>original!=applied||before!=null;
        public bool EcoFallback {get;private set;}
        bool Eco(bool enable) {
            if(before==null&&!enable)return true;
            if(ecoOverride)return false;
            var now=new Power{Version=1};
            if(!GetProcessInformation(handle,4,ref now,12))return false;
            bool enabled=(now.Control&now.State&1)!=0;
            if(before!=null&&!enabled){before=null;ecoOverride=true;return false;}
            if(enable==enabled)return true;
            // Change only the execution-speed bit, retaining e.g. timer-resolution policy.
            var wanted=new Power { Version=1,Control=(now.Control&~1u)|(enable?1:before!.Value.Control&1),
                State=(now.State&~1u)|(enable?1:before!.Value.State&1) };
            if(!SetProcessInformation(handle,4,ref wanted,12))return false;
            before=enable?now:null;
            return true;
        }
        public bool Apply(ProfileAction? action) {
            EcoFallback=false;
            uint current=GetPriorityClass(handle);
            if(current==0)return false;
            if(current!=applied){overridden=true;applied=original;}
            if(overridden){Eco(false);return false;}
            uint wanted=action==null?original:original==Idle||action!=ProfileAction.BelowNormal?Idle:Below;
            if(current!=wanted) {
                if(!SetPriorityClass(handle,wanted))return false;
                applied=wanted;
            }
            bool useEco=action==ProfileAction.Efficiency;
            bool ok=Eco(useEco);
            EcoFallback=useEco&&!ok;
            return ok||useEco;
        }
        public void Dispose(){if(!Exited&&Changed)Apply(null);handle.Dispose();}
    }
    readonly Dictionary<int,Lease> leases=[];
    GameTarget? game;
    int restored;
    internal static bool Rendering(int pid) {
        try { using var signal=EventWaitHandle.OpenExisting(@"Local\LagTrace.BlenderRender."+pid);return signal.WaitOne(0); }
        catch(Exception ex) when(ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException){return false;}
    }
    static Lease? Open(int pid,string path) {
        // SYNCHRONIZE, QUERY_LIMITED_INFORMATION, SET_INFORMATION. Never request debug rights.
        SafeProcessHandle? handle=OpenProcess(0x101200,false,pid);
        try {
            if(handle.IsInvalid||!ProfileRules.Paths.Equals(Image(handle),path)||!Mine(handle))return null;
            uint original=GetPriorityClass(handle);
            if(original is not (Idle or Below or Normal or 0x8000 or 0x80))return null;
            var lease=new Lease(handle,original,path);handle=null;return lease;
        }catch(Exception e) when(e is System.Security.SecurityException or ArgumentException or UnauthorizedAccessException){return null;}
        finally {handle?.Dispose();}
    }
    // An empty preset only uses this narrow list after an explicit, one-session click.
    static readonly HashSet<string> BackgroundApps=new(ProfileRules.Paths){
        "chrome","msedge","firefox","brave","opera","vivaldi","OneDrive","Dropbox","GoogleDriveFS"
    };
    internal static bool SuggestedTarget(string path)=>ProfileRules.Allowed(path)&&BackgroundApps.Contains(Path.GetFileNameWithoutExtension(path));
    internal static IEnumerable<string> Targets(AutomationRule rule,bool suggested,IEnumerable<string> running)=>
        rule.Targets.Length==0&&suggested?running.Where(SuggestedTarget):rule.Targets;
    internal sealed record Conditions(int ForegroundPid,bool Battery,int Minute,GameTarget? Game);
    public ProfileResult Tick(ProfileRequest request,Conditions? observed=null) {
        ProfileRules.Validate(request.Rules);
        bool Suggested(AutomationRule r)=>request.Suggested.Contains(r.Id)&&r.Id is "gaming" or "render" or "battery" or "quiet";
        var rules=request.Rules.Where(r=>r.Enabled||request.Manual.Contains(r.Id)||Suggested(r)).ToArray();
        bool needsGame=rules.Any(r=>r.Trigger==ProfileTrigger.Game);
        if(!needsGame)game=null;
        else if(observed!=null)game=observed.Game;
        else if(game==null||!GameDetector.Alive(game))game=GameDetector.Find(GameRules.Load(GameRules.UserFile),null);
        GetWindowThreadProcessId(GetForegroundWindow(),out var foregroundPid);
        if(observed!=null)foregroundPid=observed.ForegroundPid;
        string? foreground=Lookup(foregroundPid);
        var watch=new HashSet<string>(ProfileRules.Paths);
        foreach(var rule in rules) {
            if(Suggested(rule)&&rule.Targets.Length==0)watch.UnionWith(BackgroundApps);
            foreach(string target in rule.Targets)watch.Add(Path.GetFileNameWithoutExtension(target));
            if(rule.Source!=null)watch.Add(Path.GetFileNameWithoutExtension(rule.Source));
            if(rule.Trigger==ProfileTrigger.Render)watch.Add("blender");
        }
        var found=new Dictionary<int,string>();
        if(watch.Count>0)foreach(var p in Process.GetProcesses())using(p) {
            try {
                if(p.Id==Environment.ProcessId||!watch.Contains(p.ProcessName)||!ProcessIdToSessionId(p.Id,out int session)||session!=Session)continue;
                if(Lookup(p.Id) is {} path)found[p.Id]=path;
            }catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
        }
        var running=new HashSet<string>(found.Values,ProfileRules.Paths);
        var protectedPaths=new HashSet<string>(ProfileRules.Paths);
        if(foreground!=null)protectedPaths.Add(foreground);
        if(game!=null&&found.TryGetValue(game.Pid,out var gamePath))protectedPaths.Add(gamePath);
        bool rendering=false;
        foreach(var (pid,path) in found)
            if(ProfileRules.Paths.Equals(Path.GetFileName(path),"blender.exe")&&Rendering(pid)){rendering=true;protectedPaths.Add(path);}
        var time=DateTime.Now;bool battery=observed?.Battery??(Hardware.Supply().Power==2);
        var active=rules.Where(r=>Suggested(r)||request.Manual.Contains(r.Id)||r.Matches(game!=null,rendering,battery,observed?.Minute??(time.Hour*60+time.Minute),running,foreground)).ToArray();
        var wanted=new Dictionary<string,ProfileAction>(ProfileRules.Paths);
        foreach(var rule in active) {
            if(rule.Source!=null)protectedPaths.Add(rule.Source);
            var targets=Targets(rule,Suggested(rule),running);
            foreach(string path in targets)if(!wanted.TryGetValue(path,out var policy)||policy<rule.Action)wanted[path]=rule.Action;
        }
        int skipped=0;
        foreach(var (pid,lease) in leases.ToArray()) {
            if(!lease.Exited) {
                if(pid!=foregroundPid&&!protectedPaths.Contains(lease.Path)&&wanted.ContainsKey(lease.Path)&&
                    found.TryGetValue(pid,out string? path)&&ProfileRules.Paths.Equals(path,lease.Path))continue;
                bool changed=lease.Changed;
                if(!lease.Apply(null)&&lease.Changed){skipped++;continue;}
                if(changed)restored++;
            }
            lease.Dispose();leases.Remove(pid);
        }
        foreach(var (pid,path) in found) {
            if(!wanted.TryGetValue(path,out var action))continue;
            if(pid==foregroundPid||protectedPaths.Contains(path)){skipped++;continue;}
            if(!leases.TryGetValue(pid,out var lease)) {
                lease=Open(pid,path);
                if(lease==null){skipped++;continue;}
                leases.Add(pid,lease);
            }
            if(!lease.Apply(action))skipped++;
        }
        return new(active.Select(x=>x.Id).ToArray(),leases.Values.Count(x=>x.Changed),skipped,leases.Values.Count(x=>x.EcoFallback),restored);
    }
    public void Dispose(){foreach(var lease in leases.Values)lease.Dispose();leases.Clear();}
}
