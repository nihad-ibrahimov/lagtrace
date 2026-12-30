using System.Text.Json;

namespace LagTrace;

internal enum ProfileTrigger { Game, Render, Battery, Schedule, Running, Foreground }
internal enum ProfileAction { BelowNormal, Low, Efficiency }
internal sealed record AutomationRule(string Id,string Name,ProfileTrigger Trigger,ProfileAction Action) {
    public string[] Targets {get;init;}=[];
    public bool Enabled {get;init;}
    public string? Source {get;init;}
    public int Start {get;init;}=22*60;
    public int End {get;init;}=8*60;
    public bool Matches(bool gaming,bool rendering,bool battery,int minute,HashSet<string> running,string? foreground)=>Trigger switch {
        ProfileTrigger.Game=>gaming,
        ProfileTrigger.Render=>rendering,
        ProfileTrigger.Battery=>battery,
        ProfileTrigger.Schedule=>Start<End?minute>=Start&&minute<End:minute>=Start||minute<End,
        ProfileTrigger.Running=>Source!=null&&running.Contains(Source),
        ProfileTrigger.Foreground=>Source!=null&&ProfileRules.Paths.Equals(Source,foreground),
        _=>false
    };
    [System.Text.Json.Serialization.JsonIgnore]
    public string When=>Trigger switch{
        ProfileTrigger.Game=>"When a game is running",
        ProfileTrigger.Render=>"During Blender renders",
        ProfileTrigger.Battery=>"While unplugged",
        ProfileTrigger.Schedule=>$"{Start/60:00}:{Start%60:00} – {End/60:00}:{End%60:00} local time",
        _=>(Source==null?"Choose an app":Path.GetFileName(Source))+(Trigger==ProfileTrigger.Running?" is running":" is in focus")
    };
    [System.Text.Json.Serialization.JsonIgnore]
    public string Policy=>Action switch {
        ProfileAction.BelowNormal=>"Below normal",
        ProfileAction.Low=>"Low priority",
        _=>"Low + EcoQoS"
    };
}
internal static class ProfileRules {
    internal static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;
    internal static AutomationRule[] Defaults()=>[
        new("gaming","Gaming Mode",ProfileTrigger.Game,ProfileAction.BelowNormal),
        new("render","Rendering Mode",ProfileTrigger.Render,ProfileAction.BelowNormal),
        new("battery","Battery Saver",ProfileTrigger.Battery,ProfileAction.Efficiency),
        new("quiet","Quiet Mode",ProfileTrigger.Schedule,ProfileAction.Efficiency)
    ];
    public static bool Allowed(string path) {
        if(string.IsNullOrWhiteSpace(path)||path.Length>1024||!Path.IsPathFullyQualified(path)||path.StartsWith(@"\\")||
           !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||path.IndexOfAny(['\r','\n','\0'])>=0||
           !Paths.Equals(Path.GetFullPath(path),path))return false;
        return !path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\",StringComparison.OrdinalIgnoreCase)
            &&!Paths.Equals(path,Environment.ProcessPath)
            &&!Path.GetFileName(path).StartsWith("LagTrace",StringComparison.OrdinalIgnoreCase)
            &&!Path.GetFileName(path).StartsWith("PresentMon",StringComparison.OrdinalIgnoreCase);
    }
    public static void Validate(AutomationRule[]? rules) {
        if(rules==null||rules.Length>32||rules.Any(r=>r==null||string.IsNullOrWhiteSpace(r.Name)||r.Name.Length>42||
            string.IsNullOrWhiteSpace(r.Id)||r.Id.Length>40||!Enum.IsDefined(r.Trigger)||!Enum.IsDefined(r.Action)||
            r.Targets==null||r.Targets.Length>24||r.Targets.Any(t=>!Allowed(t)||Paths.Equals(t,r.Source))||
            r.Targets.Distinct(Paths).Count()!=r.Targets.Length||r.Enabled&&r.Targets.Length==0||
            r.Start is <0 or >=1440||r.End is <0 or >=1440||r.Start==r.End||
            r.Trigger is ProfileTrigger.Running or ProfileTrigger.Foreground&&(r.Source==null||!Allowed(r.Source)))||
            rules.Select(r=>r.Id).Distinct().Count()!=rules.Length)throw new InvalidDataException("Invalid profile configuration.");
    }
    internal static AutomationRule[] Load(string file) {
        if(!File.Exists(file))return Defaults();
        if(new FileInfo(file).Length>4*1024*1024)throw new InvalidDataException();
        var rules=JsonSerializer.Deserialize<AutomationRule[]>(File.ReadAllBytes(file));
        Validate(rules);return rules!;
    }
    internal static void Save(string file,AutomationRule[] rules) {
        Validate(rules);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(rules);
            if(bytes.Length>4*1024*1024)throw new InvalidDataException();
            File.WriteAllBytes(temp,bytes);
            File.Move(temp,file,true);
        }finally{File.Delete(temp);}
    }
}
internal sealed record ProfileRequest(AutomationRule[] Rules,string[] Manual) {
    public string[] Suggested {get;init;}=[];
}
internal sealed record ProfileResult(string[] Active,int Changed,int Skipped,int EcoFallback,int Restored);
