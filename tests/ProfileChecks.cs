using LagTrace;
using System.Runtime.InteropServices;
using P=System.Diagnostics.ProcessPriorityClass;

internal static class ProfileChecks {
    static void Check(bool ok,string name){if(!ok)throw new Exception("Smart Profiles: "+name);}
    internal static async Task Parent(string target) {
        var worker=new ProfileWorker();
        await worker.Update(new([ProfileRules.Defaults()[0] with {Targets=[target]}],["gaming"]));
        Console.WriteLine("Changed");Console.Out.Flush();
        await Task.Delay(20000);
        GC.KeepAlive(worker);
    }
    static P Priority(Process p) {p.Refresh();return p.PriorityClass;}
    [DllImport("kernel32")] static extern bool GetProcessInformation(nint h,int kind,[In,Out] uint[] info,int size);
    static string Power(Process p) {
        uint[] flags=[1,0,0];
        return GetProcessInformation(p.Handle,4,flags,12)?$"{flags[1]&1}/{flags[2]&1}":"unsupported";
    }
    static Process Start(string exe,string arg) {
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        info.ArgumentList.Add(arg);return Process.Start(info)!;
    }
    internal static async Task Run(string? blender) {
        string temp=Directory.CreateTempSubdirectory("ProfileChecks").FullName;
        var paths=new List<string>();
        string Copy() {
            string path=Path.Combine(AppContext.BaseDirectory,"Probe"+Guid.NewGuid().ToString("N")[..10]+".exe");
            File.Copy(Environment.ProcessPath!,path);paths.Add(path);return path;
        }
        string target=Copy(),source=Copy();
        var game=ProfileRules.Defaults()[0] with {Targets=[target]};
        var quiet=ProfileRules.Defaults()[3] with {Targets=[target]};
        var battery=ProfileRules.Defaults()[2] with {Targets=[target]};
        var render=ProfileRules.Defaults()[1] with {Targets=[target],Enabled=true};
        var custom=new AutomationRule("work","Work",ProfileTrigger.Running,ProfileAction.BelowNormal){Source=source,Enabled=true,Targets=[target]};
        var list=new HashSet<string>(ProfileRules.Paths){source};
        Check(quiet.Matches(false,false,false,1320,list,null)&&quiet.Matches(false,false,false,15,list,null)&&!quiet.Matches(false,false,false,480,list,null),"overnight schedule");
        Check(game.Matches(true,false,false,0,list,null)&&battery.Matches(false,false,true,0,list,null)&&!battery.Matches(false,false,false,0,list,null),"game + battery");
        Check((custom with {Trigger=ProfileTrigger.Foreground}).Matches(false,false,false,0,list,source.ToUpperInvariant()),"focus");
        Check(!ProfileRules.Allowed(Environment.ProcessPath!)&&!ProfileRules.Allowed(@"C:\Windows\System32\svchost.exe"),"system exclusions");
        Check(ProfileEngine.SuggestedTarget(@"C:\Apps\chrome.exe")&&ProfileEngine.SuggestedTarget(@"C:\Sync\OneDrive.exe")&&!ProfileEngine.SuggestedTarget(@"C:\Apps\chrome-helper.exe")&&!ProfileEngine.SuggestedTarget(@"C:\Apps\obs64.exe")&&!ProfileEngine.SuggestedTarget(@"C:\Windows\chrome.exe"),"suggestion allowlist");
        var available=new[]{@"C:\Apps\firefox.exe",@"C:\Sync\Dropbox.exe",@"C:\Apps\discord.exe",target};
        Check(!ProfileEngine.Targets(ProfileRules.Defaults()[0],false,available).Any(),"no consent");
        Check(ProfileEngine.Targets(ProfileRules.Defaults()[0],true,available).SequenceEqual(available.Take(2)),"one-shot defaults");
        Check(ProfileEngine.Targets(game,true,available).SequenceEqual([target]),"explicit list replaces defaults");
        string file=Path.Combine(temp,"profiles.json");
        ProfileRules.Save(file,[custom]);Check(ProfileRules.Load(file).Single().Targets.Single()==target,"round trip");
        try {ProfileRules.Save(file,[custom with {Source=target}]);throw new Exception("self-target permitted");}catch(InvalidDataException){}
        Check(ProfileRules.Load(file).Single().Name=="Work","bad save preserved");
        using var sleeper=Start(target,"--profile-sleeper");
        try {
            await Task.Delay(250);
            sleeper.PriorityClass=P.Normal;
            string originalPower=Power(sleeper);
            using(var engine=new ProfileEngine()){
                var none=new ProfileEngine.Conditions(0,false,720,null);
                var req=new ProfileRequest([game with{Enabled=true},quiet with{Enabled=true},battery with{Enabled=true}],[]);
                var playing=none with {Game=new(1234567,1,"Sample game")};
                Check(engine.Tick(req,none).Changed==0,"standby");
                Check(engine.Tick(req,playing).Changed==1&&Priority(sleeper)==P.BelowNormal,"gaming");
                Check(engine.Tick(req,playing with {ForegroundPid=sleeper.Id}).Changed==0&&Priority(sleeper)==P.Normal,"foreground restore");
                Check(engine.Tick(req,none with {Battery=true}).Changed==1&&Priority(sleeper)==P.Idle,"battery");
                Check(engine.Tick(req,none with {Minute=1400}).Changed==1&&Priority(sleeper)==P.Idle,"quiet hours");
                Check(engine.Tick(req,none).Changed==0&&Priority(sleeper)==P.Normal&&Power(sleeper)==originalPower,"AC + day restore");
                using var another=Start(target,"--profile-sleeper");
                try {
                    // A below-normal test host passes its priority on to children.
                    // Both probes must start at Normal for two actual changes.
                    another.PriorityClass=P.Normal;
                    Check(Priority(sleeper)==P.Normal&&Priority(another)==P.Normal,"two instances baseline");
                    var both=engine.Tick(req,playing);
                    Check(both.Changed==2&&Priority(sleeper)==P.BelowNormal&&Priority(another)==P.BelowNormal,"two instances");
                    Check(engine.Tick(req,none).Restored==both.Restored+2&&Priority(sleeper)==P.Normal&&Priority(another)==P.Normal,"two instances restore");
                    Check(engine.Tick(req,playing).Changed==2,"two instances reapply");
                }finally{Stop(another);}
                Check(engine.Tick(req,playing).Changed==1,"dead process released");
            }
            using(var worker=new ProfileWorker()) {
                var update=await worker.Update(new([game],["gaming"]));
                Check(Priority(sleeper)==P.BelowNormal&&update.Changed==1,"manual priority "+update);
                update=await worker.Update(new([game,quiet],["gaming","quiet"]));
                Check(Priority(sleeper)==P.Idle,"overlap low");
                string current=Power(sleeper);
                Console.WriteLine($"EcoQoS {originalPower} -> {current}, fallback {update.EcoFallback}");
                Check(current=="1/1"||update.EcoFallback==1||current=="unsupported","power policy");
                update=await worker.Update(new([game],["gaming"]));
                Check(Priority(sleeper)==P.BelowNormal&&Power(sleeper)==originalPower,"overlap restored");
                update=await worker.Update(new([],[]));
                Check(Priority(sleeper)==P.Normal&&update.Restored==1,"disable restore");
                sleeper.PriorityClass=P.Idle;
                await worker.Update(new([game],["gaming"]));Check(Priority(sleeper)==P.Idle,"no promotion");
                await worker.Update(new([],[]));sleeper.PriorityClass=P.Normal;
                using(var trigger=Start(source,"--profile-sleeper")) {
                    try {
                        await Task.Delay(200);
                        await worker.Update(new([custom],[]));Check(Priority(sleeper)==P.BelowNormal,"app trigger");
                        sleeper.PriorityClass=P.AboveNormal;
                        await worker.Update(new([custom],[]));Check(Priority(sleeper)==P.AboveNormal,"manual override");
                    }finally {Stop(trigger);}
                }
                await worker.Update(new([custom],[]));Check(Priority(sleeper)==P.AboveNormal,"preserve manual override");
                sleeper.PriorityClass=P.Normal;
                using(var trigger=Start(source,"--profile-sleeper")) {
                    try {
                        await Task.Delay(200);
                        await worker.Update(new([custom],[]));Check(Priority(sleeper)==P.BelowNormal,"second app launch");
                    }finally {Stop(trigger);}
                }
                await worker.Update(new([custom],[]));Check(Priority(sleeper)==P.Normal,"app exit restore");
                if(blender!=null)await Blender(worker,render,blender,temp,sleeper);
                await worker.Update(new([quiet],["quiet"]));
            }
            Check(Priority(sleeper)==P.Normal&&Power(sleeper)==originalPower,"clean exit restore");
            var hostInfo=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            hostInfo.ArgumentList.Add("--profile-parent");hostInfo.ArgumentList.Add(target);
            using(var host=Process.Start(hostInfo)!) {
                try {
                    Check(await host.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8))=="Changed"&&Priority(sleeper)==P.BelowNormal,"crash setup");
                }finally {Stop(host);}
            }
            for(int i=0;i<50&&Priority(sleeper)!=P.Normal;i++)await Task.Delay(100);
            Check(Priority(sleeper)==P.Normal,"parent failure restore");
            Console.WriteLine("Profiles: schedules, rules, exact path, app exit, manual override, overlap, EcoQoS, clean exit and parent failure passed.");
        } finally {
            Stop(sleeper);
            foreach(string exe in paths)File.Delete(exe);
            Directory.Delete(temp,true);
        }
    }
    static void Stop(Process p){if(!p.HasExited)p.Kill();p.WaitForExit();}
    static async Task Blender(ProfileWorker worker,AutomationRule rule,string exe,string temp,Process target) {
        string scripts=Path.Combine(temp,"scripts"),script=Path.Combine(scripts,"startup","lagtrace_render_signal.py");
        BlenderLink.Connect(script);
        var info=new ProcessStartInfo(exe){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
        info.Environment["BLENDER_USER_SCRIPTS"]=scripts;
        info.Environment["BLENDER_USER_CONFIG"]=Path.Combine(temp,"config");
        foreach(var arg in new[]{"-b","-t","1","--python-exit-code","3","--python-expr","""
import bpy, time
s = bpy.context.scene
s.render.engine = 'CYCLES'
s.cycles.samples = 1
s.render.resolution_x = s.render.resolution_y = 64
s.render.resolution_percentage = 100
print('IDLE', flush=True)
time.sleep(1)
bpy.app.handlers.render_pre.append(lambda *args: time.sleep(2))
bpy.ops.render.render()
print('DONE',flush=True)
time.sleep(2)
"""})info.ArgumentList.Add(arg);
        using var p=Process.Start(info)!;
        var error=p.StandardError.ReadToEndAsync();
        bool changed=false,reverted=false,idle=false,detected=false;
        try {
            var lines=Task.Run(async ()=>{while(await p.StandardOutput.ReadLineAsync() is {} line)if(line.Contains("Error")||line is "IDLE" or "DONE")Console.WriteLine("Blender "+line);});
            for(int i=0;i<180&&!p.HasExited;i++){
                if(ProfileSignals.Blender()=="render")detected=true;
                var result=await worker.Update(new([rule],[]));
                if(result.Active.Length>0&&Priority(target)==P.BelowNormal)changed=true;
                if(Priority(target)==P.Normal&&!p.HasExited){if(changed)reverted=true;else idle=true;}
                await Task.Delay(120);
            }
            Check(p.HasExited,"render timeout");await lines;
            Console.WriteLine("Blender "+await error);
            Check(p.ExitCode==0&&idle&&changed&&reverted&&detected,"Blender idle, render and completion");
            Console.WriteLine("Real Blender render passed. Priority restored before Blender exited.");
        }finally {Stop(p);BlenderLink.Disconnect(script);}
    }
}
