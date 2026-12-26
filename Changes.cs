using Microsoft.Win32;
using System.Security;
namespace LagTrace;

public record SoftwareChange(DateTimeOffset Previous,DateTimeOffset Detected,string Product,string Kind,string Version);
public record Inventory(DateTimeOffset At,Dictionary<string,string> Versions) {
    const string Uninstall=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    public static Inventory? Read() {
        try {
            var apps=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var hive in new[]{RegistryHive.LocalMachine,RegistryHive.CurrentUser})
            foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}) {
                using var root=RegistryKey.OpenBaseKey(hive,view);
                using var keys=root.OpenSubKey(Uninstall,false);
                if(keys==null)continue;
                foreach(string id in keys.GetSubKeyNames()) {
                    using var key=keys.OpenSubKey(id,false);
                    if(key?.GetValue("DisplayName") is not string name||string.IsNullOrWhiteSpace(name)||
                        key.GetValue("SystemComponent") is 1)continue;
                    string version=key.GetValue("DisplayVersion") as string??"";
                    apps.TryAdd(name.Trim(),version.Trim());
                }
            }
            if(apps.Count==0)return null;
            using var windows=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion",false);
            if(windows?.GetValue("CurrentBuildNumber") is string build)
                apps["Windows build"]=build+"."+windows.GetValue("UBR");
            return new(DateTimeOffset.UtcNow,apps);
        } catch(Exception e) when(e is IOException or SecurityException or UnauthorizedAccessException) {return null;}
    }
}
public partial class History {
    public void RecordInventory(Inventory next) {
        var old=Inventory;Inventory=next;
        if(old==null||old.At>=next.At||old.At<next.At.AddDays(-7))return;
        foreach(var (app,version) in next.Versions) {
            if(!old.Versions.TryGetValue(app,out var previous))
                Changes.Add(new(old.At,next.At,app,"Added",version));
            else if(previous!=version)
                Changes.Add(new(old.At,next.At,app,"Version changed",$"{previous} → {version}"));
        }
        foreach(var (app,version) in old.Versions)
            if(!next.Versions.ContainsKey(app))Changes.Add(new(old.At,next.At,app,"Removed",version));
        Prune(next.At);
    }

    // Exclude the uncertain interval between inventories, including straddling buckets.
    public (Summary Before,Summary After) CompareChange(SoftwareChange c) {
        var before=Buckets.Where(b=>b.At>=c.Previous.AddDays(-1)&&b.At.AddMinutes(5)<=c.Previous);
        var after=Buckets.Where(b=>b.At>=c.Detected&&b.At.AddMinutes(5)<=c.Detected.AddDays(1));
        return (Summary.Of(before),Summary.Of(after));
    }
}

public partial class MainWindow {
    bool scanning,scanUnavailable;
    int scanGeneration;
    DateTimeOffset nextScan;
    async Task CheckChanges() {
        if(preview||ProbeTarget!=null||scanning||!Active||!engine.Data.TrackChanges||DateTimeOffset.UtcNow<nextScan)return;
        scanning=true;
        int generation=scanGeneration;
        var inventory=await Task.Run(Inventory.Read);
        scanning=false;
        if(generation!=scanGeneration||!Active||!engine.Data.TrackChanges)return;
        scanUnavailable=inventory==null;
        nextScan=DateTimeOffset.UtcNow.AddMinutes(15);
        if(inventory!=null) {
            engine.Data.RecordInventory(inventory);
            Persist();
        }
        if(!BackgroundOnly&&currentPage==Compare&&section==Section.Changes)ShowChanges();
    }
}
