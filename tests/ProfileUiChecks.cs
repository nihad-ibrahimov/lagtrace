using LagTrace;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using P=System.Diagnostics.ProcessPriorityClass;

internal static class ProfileUiChecks {
    static IEnumerable<T> Children<T>(DependencyObject root) where T:DependencyObject {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
            var obj=VisualTreeHelper.GetChild(root,i);
            if(obj is T t)yield return t;
            foreach(var c in Children<T>(obj))yield return c;
        }
    }
    static void Check(bool value,string message){if(!value)throw new Exception("Profiles UI: "+message);}
    internal static async Task Run(MainWindow w,string folder) {
        static void Click(Button b){Check(b.IsEnabled,"disabled "+b.Content);b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
        void Go(string name){
            w.UpdateLayout();
            Click(Children<Button>(w.Other).FirstOrDefault(b=>b.Content as string==name||AutomationProperties.GetName(b)==name)??throw new Exception("Missing button "+name));
        }
        Click(w.Profiles);GameAutoChecks.Snap(w,"profiles");
        Go("Edit Rendering Mode");GameAutoChecks.Snap(w,"profile-render");
        Go("Running apps");
        for(int n=0;n<50&&!Children<Button>(w.Other).Any(b=>b.Content as string=="Running apps");n++)await Task.Delay(100);
        Check(Children<Button>(w.Other).Any(b=>b.Content as string=="Running apps"),"list apps");
        Go("‹  Cancel");Go("+  New rule");Go("Schedule");
        w.UpdateLayout();
        var times=Children<TextBox>(w.Other).ToArray();times[1].Text="25:00";Go("Save profile");
        Check(w.ProfilesConfig.Length==4,"invalid schedule");times[1].Text="23:30";Go("Save profile");
        Check(w.ProfilesConfig.Length==5,"saved custom automation");
        Go("Edit Custom rule");Go("App focused");Go("Save profile");
        Check(w.ProfilesConfig.Last().Trigger==ProfileTrigger.Schedule,"missing trigger rejected");
        Go("Delete rule");Check(w.ProfilesConfig.Length==4,"delete");
        string path=Path.Combine(AppContext.BaseDirectory,"ProfileTest"+Guid.NewGuid().ToString("N")[..8]+".exe");
        File.Copy(Environment.ProcessPath!,path);
        using var p=Process.Start(new ProcessStartInfo(path,"--profile-sleeper"){UseShellExecute=false,CreateNoWindow=true})!;
        async Task Until(P priority) {
            for(int i=0;i<70;i++){p.Refresh();if(p.PriorityClass==priority)return;await Task.Delay(100);}
            throw new Exception("Expected "+priority+", got "+p.PriorityClass);
        }
        try{
            p.PriorityClass=P.Normal;
            var config=ProfileRules.Defaults();
            var playing=new ProfileSignals(new GameTarget(101,1,"Counter-Strike 2"));
            var rendering=new ProfileSignals(Render:"render");
            Button Tip(string text) {
                w.SuggestionAlert!.UpdateLayout();
                return Children<Button>(w.SuggestionAlert!).Single(b=>b.Content as string==text);
            }
            w.ObserveSuggestions(playing);
            Check(w.SuggestionAlert is {ShowActivated:false,Topmost:true,IsVisible:true},"suggest with no configuration");
            GameAutoChecks.Snap(w.SuggestionAlert!,"suggest-game");
            Click(Tip("Not now"));w.ObserveSuggestions(playing);
            Check(w.SuggestionAlert==null&&!w.QuickActive("gaming"),"dismiss once per session");
            w.ObserveSuggestions(new());w.ObserveSuggestions(rendering);
            GameAutoChecks.Snap(w.SuggestionAlert!,"suggest-render");
            w.ObserveSuggestions(new());Check(w.SuggestionAlert==null,"stale render prompt removed");
            for(int i=0;i<config.Length;i++)config[i]=config[i] with{Targets=[path]};
            Check(w.SaveProfiles(config),"write session targets");
            Click(w.Tray);w.ObserveSuggestions(playing);
            Check(!w.IsVisible&&p.PriorityClass==P.Normal,"no priority change before click");
            Click(Tip("Start Gaming Mode"));await Until(P.BelowNormal);
            Check(!w.IsVisible&&w.QuickActive("gaming")&&w.SuggestionAlert==null,"one click in tray");
            w.ObserveSuggestions(new());await Until(P.Normal);
            Check(!w.QuickActive("gaming")&&!w.ProfilesConfig.Any(r=>r.Enabled),"session is temporary");
            w.ObserveSuggestions(rendering);Click(Tip("Start Rendering Mode"));await Until(P.BelowNormal);
            w.ObserveSuggestions(rendering with {OnBattery=true,Percent=26});Check(w.SuggestionAlert==null,"26 percent");
            w.ObserveSuggestions(rendering with {OnBattery=true,Percent=25});
            GameAutoChecks.Snap(w.SuggestionAlert!,"suggest-battery");
            Click(Tip("Start Battery Saver"));await Until(P.Idle);
            w.ObserveSuggestions(rendering with {OnBattery=true,Percent=20});Check(w.SuggestionAlert==null,"battery dedup");
            w.ObserveSuggestions(rendering);await Until(P.BelowNormal);
            Check(!w.QuickActive("battery")&&w.QuickActive("render"),"AC power keeps render priority");
            w.ObserveSuggestions(new());await Until(P.Normal);
            w.ObserveSuggestions(new(Minute:1330));Click(Tip("Start Quiet Mode"));await Until(P.Idle);
            w.Restore();Click(w.Profiles);Go("End session");await Until(P.Normal);
            w.ObserveSuggestions(new());w.ObserveSuggestions(new(Render:"app"));
            Click(Tip("Start Rendering Mode"));await Until(P.BelowNormal);
            Click(w.Pause);await Until(P.Normal);Click(w.Pause);
            w.ObserveSuggestions(new());
            config=ProfileRules.Defaults();
            config[0]=config[0] with {Targets=[path]};
            Console.WriteLine("Suggestions: default, dismiss, tray activation, temporary priorities, render + low battery, AC, quiet hours and pause passed.");
            Check(w.SaveProfiles(config),"write");
            Click(w.Game);Click(w.Profiles);Go("Run now");await Until(P.BelowNormal);
            await Task.Delay(140);GameAutoChecks.Snap(w,"profiles-active");
            Click(w.Tray);await Task.Delay(1150);await Until(P.BelowNormal);w.Restore();
            Click(w.Pause);await Until(P.Normal);Click(w.Pause);
            Go("Edit Gaming Mode");w.UpdateLayout();
            Children<CheckBox>(w.Other).Single().IsChecked=true;Go("Save profile");
            Check(ProfileRules.Load(Path.Combine(folder,"smart-profiles.json"))[0].Enabled,"enable automation");
            w.ObserveSuggestions(playing);Check(w.SuggestionAlert==null,"no duplicate prompt with automation");
            Go("Run now");await Until(P.BelowNormal);
            w.Width=850;w.Height=560;GameAutoChecks.Snap(w,"profiles-small");
            Go("Turn all off");await Until(P.Normal);
            Check(w.ProfilesConfig.All(r=>!r.Enabled),"all off");
            w.Width=1190;w.Height=830;
            Check(w.SaveProfiles(ProfileRules.Defaults()),"reset");
            File.Delete(Path.Combine(folder,"smart-profiles.json"));
            Console.WriteLine("Smart Profiles UI: create, edit, validation, exact target, tray, pause, resume, disable and restore passed.");
        }finally{if(!p.HasExited)p.Kill();p.WaitForExit();File.Delete(path);}
    }
}
