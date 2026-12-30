using System.Text.Json;
using System.ComponentModel;

namespace LagTrace;

public partial class MainWindow {
    string ProfileFile=>Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"smart-profiles.json");
    internal AutomationRule[] ProfilesConfig {get;private set;}=ProfileRules.Defaults();
    readonly HashSet<string> manualModes=[];
    readonly DispatcherTimer profileTimer=new(){Interval=TimeSpan.FromSeconds(1)};
    ProfileWorker? worker;
    Task profileTask=Task.CompletedTask;
    ProfileResult profileStatus=new([],0,0,0,0);
    int profileVersion;
    bool profileFault,profileLocked;
    string profileMessage="";
    Action? repaintProfiles;

    void LoadProfiles() {
        try{ProfilesConfig=ProfileRules.Load(ProfileFile);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException) {
            profileLocked=true;profileMessage="Cannot read smart-profiles.json. Automation is off. Check the file and restart LagTrace.";
        }
        LoadSuggestions();
        profileTimer.Tick+=(_,_)=>PollProfiles();
    }
    internal bool SaveProfiles(AutomationRule[] rules) {
        if(profileLocked)return false;
        try {ProfileRules.Save(ProfileFile,rules);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException) {
            profileMessage="Could not save. Check your app paths, schedule and permission to write to the LagTrace folder.";return false;
        }
        foreach(var r in rules)if(!ProfilesConfig.Contains(r))quickModes.Remove(r.Id);
        DismissSuggestion();ProfilesConfig=rules;profileMessage="";UpdateProfiles();return true;
    }
    void UpdateProfiles() {
        profileVersion++;profileFault=false;
        profileTimer.Stop();
        if(closing) {
            // Queued cleanup runs off the Dispatcher, even if the final scan is still in flight.
            profileTask.ContinueWith(_=>{worker?.Dispose();worker=null;},TaskScheduler.Default).Wait(TimeSpan.FromSeconds(4));
            return;
        }
        if(preview)return;
        if(!Active){manualModes.Clear();quickModes.Clear();}
        profileTimer.Start();PollProfiles();
    }
    void PollProfiles() {
        if(!profileTask.IsCompleted||closing||profileFault)return;
        var enabled=Active?ProfilesConfig.Where(r=>r.Enabled||manualModes.Contains(r.Id)||quickModes.Contains(r.Id)).ToArray():[];
        if(enabled.Length==0)profileTimer.Stop();
        var request=new ProfileRequest(enabled,manualModes.ToArray()){Suggested=quickModes.ToArray()};
        int version=profileVersion;
        profileTask=Task.Run(async ()=>{
            ProfileResult result=new([],0,0,0,0);
            bool failed=false;
            try {
                if(enabled.Length==0){worker?.Dispose();worker=null;}
                else result=await (worker??=new ProfileWorker()).Update(request);
            }catch(Exception e) when(e is IOException or InvalidOperationException or TimeoutException or Win32Exception or JsonException or UnauthorizedAccessException or InvalidDataException) {
                failed=true;worker?.Dispose();worker=null;
            }
            if(closing)return;
            _=Dispatcher.InvokeAsync(()=>{
                if(version!=profileVersion||closing)return;
                profileStatus=result;
                if(failed){profileFault=true;profileTimer.Stop();}
                if(currentPage==Profiles&&section==Section.Main)repaintProfiles?.Invoke();
            });
        });
    }
    void ToggleProfile(AutomationRule rule) {
        if(manualModes.Contains(rule.Id))manualModes.Remove(rule.Id);
        else if(Active&&rule.Targets.Length>0)manualModes.Add(rule.Id);
        UpdateProfiles();ShowProfiles();
    }
    void DisableProfiles() {
        manualModes.Clear();quickModes.Clear();DismissSuggestion();
        if(!SaveProfiles(ProfilesConfig.Select(r=>r with{Enabled=false}).ToArray())) {
            profileTimer.Stop();profileVersion++;profileFault=true;
            profileTask=profileTask.ContinueWith(_=>{worker?.Dispose();worker=null;},TaskScheduler.Default);
        }
        ShowProfiles();
    }
}
