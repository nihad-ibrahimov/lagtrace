using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LagTrace;

internal sealed record GameTarget(int Pid,long Born,string Name);
internal sealed class GameRules {
    readonly Dictionary<string,bool> paths=new(StringComparer.OrdinalIgnoreCase);
    public IEnumerable<KeyValuePair<string,bool>> Entries=>paths;
    public static string UserFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LagTrace","game-rules.txt");
    public bool? Choice(string path)=>paths.TryGetValue(path,out var enabled)?enabled:null;
    public bool Set(string path,bool? enabled) {
        if(!Path.IsPathFullyQualified(path)||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||
           path.IndexOfAny(['\r','\n','\0'])>=0)return false;
        if(enabled==null)return paths.Remove(path);
        if(paths.Count>=128&&!paths.ContainsKey(path))return false;
        paths[path]=enabled.Value;return true;
    }
    public static GameRules Load(string file) {
        var rules=new GameRules();
        if(!File.Exists(file))return rules;
        if(new FileInfo(file).Length>1024*1024)throw new InvalidDataException();
        foreach(var line in File.ReadLines(file))
            if(line.Length>1&&line[0] is '+' or '-')rules.Set(line[1..],line[0]=='+');
        return rules;
    }
    public void Save(string file) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllLines(temp,paths.Select(p=>(p.Value?"+":"-")+p.Key));
            File.Move(temp,file,true);
        }finally{File.Delete(temp);}
    }
}

// Only examine visible top-level applications while idle. Once tracking, follow the
// original process lifetime, not its foreground window, launcher or reused PID.
internal static class GameDetector {
    static readonly Dictionary<string,string> Known=new(StringComparer.OrdinalIgnoreCase) {
        ["cs2"]="Counter-Strike 2",["csgo"]="CS:GO",["VALORANT-Win64-Shipping"]="VALORANT",
        ["League of Legends"]="League of Legends",["FortniteClient-Win64-Shipping"]="Fortnite",
        ["TslGame"]="PUBG",["GTA5"]="GTA V",["GTA5_Enhanced"]="GTA V Enhanced",
        ["RDR2"]="Red Dead Redemption 2",["RocketLeague"]="Rocket League",["dota2"]="Dota 2",
        ["r5apex"]="Apex Legends",["r5apex_dx12"]="Apex Legends",["Overwatch"]="Overwatch 2",
        ["RainbowSix"]="Rainbow Six Siege",["RainbowSix_Vulkan"]="Rainbow Six Siege",["RainbowSix_DX11"]="Rainbow Six Siege",
        ["cod"]="Call of Duty",["ModernWarfare"]="Call of Duty: Modern Warfare",
        ["Minecraft.Windows"]="Minecraft",["RobloxPlayerBeta"]="Roblox",["RustClient"]="Rust",
        ["EldenRing"]="Elden Ring",["Cyberpunk2077"]="Cyberpunk 2077",["witcher3"]="The Witcher 3",
        ["EscapeFromTarkov"]="Escape from Tarkov",["Hearthstone"]="Hearthstone",
        ["Wow"]="World of Warcraft",["WowClassic"]="WoW Classic",["Diablo IV"]="Diablo IV",
        ["StarCraft II"]="StarCraft II",["SC2_x64"]="StarCraft II",["ffxiv_dx11"]="Final Fantasy XIV",
        ["GenshinImpact"]="Genshin Impact",["YuanShen"]="Genshin Impact",["StarRail"]="Honkai: Star Rail",
        ["ZenlessZoneZero"]="Zenless Zone Zero",["ForzaHorizon5"]="Forza Horizon 5",["ForzaHorizon4"]="Forza Horizon 4",
        ["eFootball"]="eFootball",["bf2042"]="Battlefield 2042",["bf1"]="Battlefield 1",["bfv"]="Battlefield V",
        ["DeadByDaylight-Win64-Shipping"]="Dead by Daylight",["EuroTruckSimulator2"]="Euro Truck Simulator 2",
        ["eurotrucks2"]="Euro Truck Simulator 2",["acs"]="Assetto Corsa",["FarmingSimulator2025Game"]="Farming Simulator 25",
        ["FC24"]="EA Sports FC 24",["FC25"]="EA Sports FC 25",["FC26"]="EA Sports FC 26",
        ["TheSims4"]="The Sims 4",["TS4_x64"]="The Sims 4",["pathofexile_x64"]="Path of Exile",
        ["Warframe.x64"]="Warframe",["WorldOfTanks"]="World of Tanks",["Brawlhalla"]="Brawlhalla",
        ["osu!"]="osu!",["Terraria"]="Terraria",["Stardew Valley"]="Stardew Valley",["Among Us"]="Among Us"
    };
    static readonly string[] Stores=[@"\steamapps\common\",@"\Epic Games\",@"\GOG Games\",@"\XboxGames\",
        @"\Ubisoft Game Launcher\games\",@"\EA Games\",@"\Origin Games\",@"\Riot Games\",@"\Battle.net\Games\"];
    static readonly string[] Helpers=["launcher","bootstrap","crash","helper","overlay","anticheat","anti-cheat","battleye","service","updater",
        "unins","setup","install","splash","webview","cefsubprocess","redistributable","dedicatedserver","editor","wallpaper","benchmark"];
    static readonly HashSet<string> NonGames=new(StringComparer.OrdinalIgnoreCase){
        "steam","EpicGamesLauncher","RiotClientUx","LeagueClient","LeagueClientUx","VALORANT","GalaxyClient","EADesktop","UbisoftConnect",
        "Unity Hub","Godot","UnrealEditor","chrome","msedge","firefox","discord","obs64","obs32","blender","explorer","applicationframehost","gamebar","cmd","powershell","pwsh",
        "msedgewebview2","conhost","rundll32","steamvr","unity","wmplayer","devenv","code","java","javaw","playgtav","notepad","dwm"
    };
    static readonly string SystemRoot=Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\";
    internal static string? Identify(string path,GameRules rules,bool engineWindow=false) {
        if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||path.StartsWith(SystemRoot,StringComparison.OrdinalIgnoreCase))return null;
        string name=Path.GetFileNameWithoutExtension(path);
        if(name.Length==0||name.StartsWith("LagTrace",StringComparison.OrdinalIgnoreCase)||rules.Choice(path)==false)return null;
        if(Known.TryGetValue(name,out var title))return title;
        if(name.Equals("javaw",StringComparison.OrdinalIgnoreCase)&&path.Contains(@"\.minecraft\",StringComparison.OrdinalIgnoreCase))return "Minecraft";
        if(NonGames.Contains(name))return null;
        if(rules.Choice(path)==true)return ShortName(name);
        if(Helpers.Any(h=>name.Contains(h,StringComparison.OrdinalIgnoreCase))||
           name.EndsWith("_BE",StringComparison.OrdinalIgnoreCase)||name.Contains("_EAC",StringComparison.OrdinalIgnoreCase))return null;
        if(name.EndsWith("-Win64-Shipping",StringComparison.OrdinalIgnoreCase)||name.EndsWith("-Win32-Shipping",StringComparison.OrdinalIgnoreCase))
            return ShortName(name[..^15]);
        if(engineWindow)return ShortName(name);
        foreach(var root in Stores) {
            int i=path.IndexOf(root,StringComparison.OrdinalIgnoreCase);
            if(i<0)continue;
            var tail=path[(i+root.Length)..];
            int end=tail.IndexOf('\\');
            if(end<=0)continue;
            var folder=tail[..end];
            if(folder.StartsWith("UE_",StringComparison.OrdinalIgnoreCase)||folder.StartsWith("Steamworks",StringComparison.OrdinalIgnoreCase)
                ||folder.Equals("Riot Client",StringComparison.OrdinalIgnoreCase)||folder.Equals("DirectXRedist",StringComparison.OrdinalIgnoreCase))continue;
            return ShortName(folder);
        }
        return null;
    }
    internal static string ShortName(string name)=>name.Length>32?name[..31]+"…":name;
    delegate bool WindowProc(nint hwnd,nint arg);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowProc callback,nint arg);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out int pid);
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(SafeProcessHandle h,out int code);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(SafeProcessHandle h,out long created,out long exit,out long kernel,out long user);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(SafeProcessHandle h,int flags,StringBuilder path,ref int length);
    [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(int pid,out int session);
    static readonly int Session=ProcessIdToSessionId(Environment.ProcessId,out int session)?session:-1;
    internal static SafeProcessHandle? ObserveExit(GameTarget target) {
        var handle=OpenProcess(0x1000,false,target.Pid);
        if(!handle.IsInvalid&&GetProcessTimes(handle,out long born,out _,out _,out _)&&born==target.Born)return handle;
        handle.Dispose();return null;
    }
    internal static int? ExitCode(SafeProcessHandle handle)=>GetExitCodeProcess(handle,out int code)?code:null;
    internal static bool Alive(GameTarget target) {
        using var handle=OpenProcess(0x1000,false,target.Pid);
        return !handle.IsInvalid&&GetProcessTimes(handle,out long birth,out _,out _,out _)&&GetExitCodeProcess(handle,out int code)&&code==259&&birth==target.Born;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(nint window,StringBuilder name,int length);
    static bool EngineWindow(nint window) {
        var name=new StringBuilder(128);
        return GetClassName(window,name,name.Capacity)>0&&name.ToString() is "UnityWndClass" or "UnrealWindow" or "UnrealWindow64" or "Godot_Engine";
    }
    static bool HasEngineWindow(int pid) {
        bool found=false;
        EnumWindows((window,arg)=>{
            GetWindowThreadProcessId(window,out int owner);
            if(owner==pid&&EngineWindow(window))found=true;
            return !found;
        },0);
        return found;
    }
    internal static GameTarget? ManualTarget(int pid) {
        if(pid<=0)return null;
        using var h=OpenProcess(0x1000,false,pid);
        var path=new StringBuilder(1024);int size=path.Capacity;
        if(h.IsInvalid||!GetProcessTimes(h,out long born,out _,out _,out _)||!QueryFullProcessImageName(h,0,path,ref size))return null;
        return new(pid,born,Path.GetFileNameWithoutExtension(path.ToString()));
    }
    internal static GameTarget? Inspect(int pid,GameRules rules,nint? visibleWindow=null) {
        if(pid<=0||pid==Environment.ProcessId||!ProcessIdToSessionId(pid,out int session)||session!=Session)return null;
        using var handle=OpenProcess(0x1000,false,pid);
        if(handle.IsInvalid||!GetProcessTimes(handle,out long birth,out _,out _,out _)||!GetExitCodeProcess(handle,out int code)||code!=259)return null;
        int length=1024;
        var path=new StringBuilder(length);
        if(!QueryFullProcessImageName(handle,0,path,ref length))return null;
        string? name=Identify(path.ToString(),rules,visibleWindow is {} w?EngineWindow(w):HasEngineWindow(pid));
        return name==null?null:new(pid,birth,name);
    }
    internal static GameTarget? Find(GameRules rules,GameTarget? skip,bool onlyCs=false) {
        var seen=new HashSet<int>();
        GameTarget? result=null;
        bool Visit(nint hwnd,nint _) {
            if(!IsWindowVisible(hwnd))return true;
            GetWindowThreadProcessId(hwnd,out int pid);
            if(!seen.Add(pid)&&!EngineWindow(hwnd))return true;
            var candidate=Inspect(pid,rules,hwnd);
            if(candidate==null||candidate==skip||onlyCs&&candidate.Name!="Counter-Strike 2")return true;
            result=candidate;return false;
        }
        if(Visit(GetForegroundWindow(),0))EnumWindows(Visit,0);
        return result;
    }
}
