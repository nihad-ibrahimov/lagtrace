using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Globalization;

namespace LagTrace;
public partial class MainWindow {
    const string BoltGlyph="M14,2 L4,14 H11 L10,22 L20,9 H13 Z";
    void ShowProfiles() {
        TitleText.Text="Smart Profiles";
        Subtitle.Text="Give selected background apps less CPU priority while you work or play.";
        Other.Children.Clear();Scroll.ScrollToHome();
        var state=ReportCard(Other);
        ((Border)state.Parent).Background=new LinearGradientBrush(Color.FromRgb(18,49,51),Color.FromRgb(20,26,38),8);
        var row=new DockPanel();
        var create=ActionButton("+  New rule",()=>EditProfile(new(Guid.NewGuid().ToString("N"),"Custom rule",ProfileTrigger.Running,ProfileAction.BelowNormal)),true);
        create.IsEnabled=!profileLocked&&ProfilesConfig.Length<32;
        RightSide(row,create);
        bool configured=ProfilesConfig.Any(r=>r.Enabled)||manualModes.Count>0||quickModes.Count>0;
        if(configured) {
            var stop=ActionButton("Turn all off",DisableProfiles);
            stop.Margin=new(0,0,8,0);RightSide(row,stop);
        }
        var status=Text("",18,Ink,true);row.Children.Add(status);state.Children.Add(row);
        var summary=Text("",13,Slate);summary.Margin=new(0,7,0,0);state.Children.Add(summary);
        var tips=new CheckBox{IsChecked=tipsEnabled,VerticalContentAlignment=VerticalAlignment.Center,Margin=new(0,11,0,0),
            Content=Text("Suggest modes for games, Blender, low battery (25%) and quiet hours",13,Ink)};
        tips.Click+=(_,_)=>SetTips(tips.IsChecked==true);state.Children.Add(tips);
        if(profileMessage!="")state.Children.Add(Text(profileMessage,13,Alert));
        var retry=Segment("Retry monitor",()=>{UpdateProfiles();ShowProfiles();});retry.HorizontalAlignment=HorizontalAlignment.Left;state.Children.Add(retry);
        var cards=new UniformGrid{Columns=2};
        Other.Children.Add(cards);
        var labels=new List<Action>();
        int index=0;
        foreach(var rule in ProfilesConfig) {
            bool custom=!ProfileRules.Defaults().Any(x=>x.Id==rule.Id);
            var color=rule.Id switch {"gaming"=>Accent,"battery"=>gatewayGold,"render"=>pingBlue,_=>new SolidColorBrush(Color.FromRgb(191,164,255))};
            var glyph=rule.Id switch {"gaming"=>(string)Game.Tag,"render"=>"M12,2 L21,7 V17 L12,22 L3,17 V7 Z M3,7 L12,12 L21,7 M12,12 V22",
                "battery"=>"M2,6 H20 V18 H2 Z M22,10 V14 M6,9 V15 M10,9 V15 M14,9 V15",
                "quiet"=>"M19,16 A9,9 0 0 1 8,4 A9,9 0 1 0 19,16",_=>BoltGlyph};
            var box=ReportCard(cards,new(17,15,17,14));
            bool left=index++%2==0;
            ((Border)box.Parent).Margin=new(left?0:6,0,left?6:0,12);
            var head=new DockPanel();var badge=new ContentControl();
            RightSide(head,badge);
            var title=IconLine(glyph,custom?GameDetector.ShortName(rule.Name):rule.Name,color,16);
            title.ToolTip=rule.Name;
            if(title.Children[1] is TextBlock label){label.MaxWidth=190;label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;}
            head.Children.Add(title);box.Children.Add(head);
            var when=Text(rule.When,14,Ink,true);when.Margin=new(0,12,0,4);when.ToolTip=rule.When;
            when.TextWrapping=TextWrapping.NoWrap;when.TextTrimming=TextTrimming.CharacterEllipsis;box.Children.Add(when);
            bool quick=quickModes.Contains(rule.Id);
            var info=Text(quick&&rule.Targets.Length==0?$"Browsers + sync   ·   {rule.Policy}":$"{rule.Targets.Length} selected   ·   {rule.Policy}",13,Slate);info.ToolTip=string.Join("\n",rule.Targets);box.Children.Add(info);
            var tools=Across();tools.Margin=new(0,14,0,0);
            bool manual=manualModes.Contains(rule.Id);
            var configure=ActionButton(rule.Targets.Length==0?"Choose apps":"Edit",()=>EditProfile(rule));
            configure.IsEnabled=!profileLocked;
            AutomationProperties.SetName(configure,"Edit "+rule.Name);
            tools.Children.Add(configure);
            if(quick) {
                var end=Segment("End session",()=>{quickModes.Remove(rule.Id);RefreshQuick();});end.Foreground=gatewayGold;end.Margin=new(6,0,0,0);tools.Children.Add(end);
            }else if(rule.Targets.Length>0) {
                var run=Segment(manual?"End manual":"Run now",()=>ToggleProfile(rule));
                run.Margin=new(6,0,0,0);run.Foreground=manual?gatewayGold:Accent;
                run.ToolTip=manual?"Return to automatic rules":"Apply now until stopped, paused or closed";
                run.IsEnabled=Active&&!profileLocked;
                tools.Children.Add(run);
                if(rule.Enabled) {
                    var off=Segment("Turn off",()=>{
                        manualModes.Remove(rule.Id);
                        SaveProfiles(ProfilesConfig.Select(r=>r.Id==rule.Id?r with {Enabled=false}:r).ToArray());ShowProfiles();
                    });
                    tools.Children.Add(off);
                }
            }
            box.Children.Add(tools);
            labels.Add(()=>{
                bool applied=Active&&!profileFault&&profileStatus.Active.Contains(rule.Id);
                badge.Content=Bubble(!Active?"Paused":applied?quick?"Session":manual?"Manual":"Active":rule.Enabled?"Auto":"Off",applied?Accent:rule.Enabled?pingBlue:Slate);
            });
        }
        var note=Text("Suggestions apply for one session. With no apps selected, only supported background browsers and sync apps are adjusted. Bringing an app into focus restores its priority.",13,Slate);
        note.Margin=new(2,2,2,8);Other.Children.Add(note);
        repaintProfiles=()=>{
            status.Text=profileFault?"Monitor unavailable":!Active?"Monitoring paused":!configured?"Choose your apps":profileStatus.Active.Length==0?"Waiting for a trigger":$"{profileStatus.Active.Length} active   ·   {profileStatus.Changed} {(profileStatus.Changed==1?"process":"processes")} adjusted";
            summary.Text=profileFault?"Check local access and retry.":!Active?"Resume to run automatic rules.":!configured?"Choose apps for automatic rules or accept a one-time suggestion. No changes without your approval.":
                $"{ProfilesConfig.Count(r=>r.Enabled)} automatic   ·   {profileStatus.Skipped} skipped   ·   {profileStatus.Restored} restored this run"+
                (profileStatus.EcoFallback>0?$"   ·   {profileStatus.EcoFallback} without EcoQoS":"");
            retry.Visibility=VisibleIf(profileFault);
            foreach(var update in labels)update();
        };
        repaintProfiles();
    }

    void EditProfile(AutomationRule rule) {
        repaintProfiles=null;Other.Children.Clear();Scroll.ScrollToHome();
        var preset=ProfileRules.Defaults().Any(x=>x.Id==rule.Id);
        TitleText.Text=preset?rule.Name:"Custom rule";
        Subtitle.Text="Settings apply after saving. Select specific applications by their EXE path.";
        var card=ReportCard(Other);
        var nav=new DockPanel();

        var back=Segment("‹  Cancel",ShowProfiles);back.Margin=new(0,0,12,0);RightSide(nav,back);
        nav.Children.Add(IconLine(BoltGlyph,"Activation",Accent,17));card.Children.Add(nav);
        var warning=Text("",13,Alert);card.Children.Add(warning);
        var editor=new StackPanel();card.Children.Add(editor);
        var auto=new CheckBox{IsChecked=rule.Enabled,Content=Text("Run automatically when the condition is met",14,Ink,true),Margin=new(0,15,0,0),VerticalContentAlignment=VerticalAlignment.Center};
        card.Children.Add(auto);
        TextBox Input(string text,double width,string hint) {
            var field=new TextBox{Text=text,Width=width,ToolTip=hint,Padding=new(9,6,9,6),FontSize=14,Background=chartWell,Foreground=Ink,CaretBrush=Accent,BorderBrush=tint,HorizontalAlignment=HorizontalAlignment.Left,Margin=new(0,6,8,4)};
            AutomationProperties.SetName(field,hint);return field;
        }
        var name=Input(rule.Name,320,"Rule name");name.MaxLength=42;
        string Time(int m)=>$"{m/60:00}:{m%60:00}";
        var start=Input(Time(rule.Start),85,"Start HH:mm");var end=Input(Time(rule.End),85,"End HH:mm");
        string? source=rule.Source;
        var targets=rule.Targets.ToList();
        var trigger=rule.Trigger;var policy=rule.Action;
        void Choices(Panel parent,(string title,bool selected,Action choose)[] items) {
            var options=new WrapPanel{Margin=new(0,6,0,0)};
            foreach(var (caption,selected,choose) in items) {
                var b=Segment(caption,choose);b.Margin=new(0,3,5,2);Highlight(b,selected,true);
                options.Children.Add(b);
            }
            parent.Children.Add(options);
        }
        string? Pick(bool target) {
            var dialog=new Microsoft.Win32.OpenFileDialog{Title=target?"Choose a background application":"Choose the trigger application",Filter="Windows application (*.exe)|*.exe",CheckFileExists=true};
            if(dialog.ShowDialog(this)!=true)return null;
            if(!ProfileRules.Allowed(dialog.FileName)||targets.Contains(dialog.FileName,ProfileRules.Paths)||target&&ProfileRules.Paths.Equals(dialog.FileName,source)){
                warning.Text="Choose a different local, non-system EXE. The trigger cannot also be a target.";return null;
            }
            warning.Text="";return dialog.FileName;
        }
        var save=ActionButton("Save profile",Save,true);DockPanel.SetDock(save,Dock.Right);nav.Children.Insert(0,save);
        void TriggerControls() {
            editor.Children.Clear();
            if(!preset) {
                editor.Children.Add(Text("Rule name",13,Slate));editor.Children.Add(name);
                (ProfileTrigger id,string title)[] options=[(ProfileTrigger.Running,"App open"),(ProfileTrigger.Foreground,"App focused"),(ProfileTrigger.Game,"Game"),(ProfileTrigger.Render,"Blender render"),(ProfileTrigger.Battery,"On battery"),(ProfileTrigger.Schedule,"Schedule")];
                Choices(editor,options.Select(o=>(o.title,trigger==o.id,(Action)(()=>{trigger=o.id;TriggerControls();}))).ToArray());
            }
            if(trigger is ProfileTrigger.Foreground or ProfileTrigger.Running) {
                var select=Across();select.Margin=new(0,9,0,0);
                select.Children.Add(ActionButton("Choose trigger EXE",()=>{if(Pick(false) is {} exe){source=exe;TriggerControls();}}));
                var current=Text(source==null?"No trigger selected":GameDetector.ShortName(Path.GetFileName(source)),13,Slate);
                current.ToolTip=source;current.Margin=new(10,0,0,0);select.Children.Add(current);editor.Children.Add(select);
            }else if(trigger==ProfileTrigger.Schedule) {
                var time=Across();time.Children.Add(start);time.Children.Add(end);time.Children.Add(Text("Start and end in local time (24 h)",13,Slate));editor.Children.Add(time);
            }else {
                var hint=Text(trigger==ProfileTrigger.Game?"Uses game detection and your Manage games rules, even with reports disabled.":
                    trigger==ProfileTrigger.Battery?"Runs on battery and restores settings when AC power returns.":"Connect once and restart Blender. Only actual renders trigger this mode.",13,Slate);
                hint.Margin=new(0,9,0,0);editor.Children.Add(hint);
                if(trigger==ProfileTrigger.Render)BlenderButtons(editor);
            }
        }
        TriggerControls();
        var background=ReportCard(Other);
        var header=new DockPanel();
        var pick=ActionButton("+  Add EXE",()=>{});
        var open=Segment("Running apps",()=>{});open.Margin=new(0,0,8,0);open.Foreground=Accent;
        RightSide(header,pick);RightSide(header,open);
        header.Children.Add(IconLine(ScreenGlyph,"Background apps",pingBlue,17));background.Children.Add(header);
        var running=new WrapPanel();background.Children.Add(running);
        var apps=new StackPanel{Margin=new(0,8,0,0)};background.Children.Add(apps);
        pick.Click+=(_,_)=>{if(Pick(true) is {} path){targets.Add(path);TargetList();}};
        open.Click+=async (_,_)=>{
            if(running.Children.Count>0){running.Children.Clear();return;}
            open.IsEnabled=false;open.Content="Scanning…";
            try {
                var options=await Task.Run(ProfileEngine.VisibleApps);
                foreach(string path in options.Where(p=>!targets.Contains(p,ProfileRules.Paths)&&!ProfileRules.Paths.Equals(source,p))) {
                    var add=Segment("+  "+GameDetector.ShortName(Path.GetFileName(path)),()=>{
                        if(targets.Count<24&&!targets.Contains(path,ProfileRules.Paths)&&!ProfileRules.Paths.Equals(source,path))targets.Add(path);
                        TargetList();
                    });
                    add.ToolTip=path;add.Margin=new(0,5,5,0);running.Children.Add(add);
                }
                if(running.Children.Count==0)running.Children.Add(Text("No other visible apps found. Use Add EXE for background processes.",13,Slate));
            }catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException){warning.Text="Unable to list windows. Use Add EXE.";}
            finally {open.IsEnabled=targets.Count<24;open.Content="Running apps";}
        };
        void TargetList() {
            running.Children.Clear();apps.Children.Clear();open.IsEnabled=pick.IsEnabled=targets.Count<24;
            if(targets.Count==0)apps.Children.Add(Text("Select apps to slow down, such as a browser or a sync client. All matching background processes are included.",13,Slate));
            foreach(string path in targets) {
                var row=new DockPanel();
                RightSide(row,Segment("Remove",()=>{targets.Remove(path);TargetList();}));
                var item=Text(path,13,Ink);item.ToolTip=path;item.TextWrapping=TextWrapping.NoWrap;item.TextTrimming=TextTrimming.CharacterEllipsis;
                row.Children.Add(item);apps.Children.Add(row);
            }
        }
        TargetList();
        var limits=ReportCard(Other);
        limits.Children.Add(IconLine(PulseGlyph,"CPU priority",gatewayGold,16));
        var choose=new StackPanel();limits.Children.Add(choose);
        void Policies() {
            choose.Children.Clear();
            Choices(choose,Enum.GetValues<ProfileAction>().Select(p=>((rule with {Action=p}).Policy,p==policy,(Action)(()=>{policy=p;Policies();}))).ToArray());
            var help=Text(policy==ProfileAction.Efficiency?"Uses Low priority and requests EcoQoS. If unavailable, Low priority still applies. Fan curves and Windows power plans stay unchanged.":"This reduces competition for CPU time under load. It does not cap CPU usage.",13,Slate);
            help.Margin=new(0,7,0,0);choose.Children.Add(help);
        }
        Policies();
        if(!preset&&ProfilesConfig.Any(r=>r.Id==rule.Id)) {
            var delete=Segment("Delete rule",()=>{
                if(SaveProfiles(ProfilesConfig.Where(r=>r.Id!=rule.Id).ToArray())){manualModes.Remove(rule.Id);ShowProfiles();}
                else warning.Text=profileMessage;
            });
            delete.Foreground=Alert;delete.HorizontalAlignment=HorizontalAlignment.Left;Other.Children.Add(delete);
        }
        void Save() {
            Scroll.ScrollToHome();
            if(targets.Count==0&&auto.IsChecked==true){warning.Text="Add at least one background EXE to enable automation.";return;}
            if(trigger is ProfileTrigger.Running or ProfileTrigger.Foreground&&source==null){warning.Text="Choose a trigger application first.";return;}
            if(string.IsNullOrWhiteSpace(name.Text)){warning.Text="Give this rule a name.";return;}
            if(!TimeOnly.TryParseExact(start.Text,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var from)||
               !TimeOnly.TryParseExact(end.Text,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out var to)||from==to) {
                if(trigger==ProfileTrigger.Schedule){warning.Text="Enter two different times in HH:mm format.";return;}
                from=new(22,0);to=new(8,0);
            }
            var updated=rule with {Name=name.Text.Trim(),Trigger=trigger,Action=policy,Targets=targets.ToArray(),Enabled=auto.IsChecked==true,
                Start=from.Hour*60+from.Minute,End=to.Hour*60+to.Minute,Source=trigger is ProfileTrigger.Foreground or ProfileTrigger.Running?source:null};
            var rules=ProfilesConfig.ToList();
            int i=rules.FindIndex(r=>r.Id==rule.Id);
            if(i<0)rules.Add(updated);else rules[i]=updated;
            bool running=manualModes.Remove(rule.Id);
            if(SaveProfiles(rules.ToArray()))ShowProfiles();
            else {if(running)manualModes.Add(rule.Id);warning.Text=profileMessage;}
        }
    }
    void BlenderButtons(Panel parent) {
        var group=new StackPanel();parent.Children.Add(group);
        var message=Text("Connect adds a local startup script that signals render start, finish and cancellation. Connection changes take effect on Blender restart, independently of Save profile.",12,Slate);
        message.Margin=new(0,8,0,0);parent.Children.Add(message);
        void Draw() {
            group.Children.Clear();
            try {
                foreach(string fileName in BlenderLink.Locations()) {
                    bool installed=File.Exists(fileName);
                    var version=new FileInfo(fileName).Directory!.Parent!.Parent!.Name;
                    var btn=Segment((installed?"Disconnect Blender ":"Connect Blender ")+version,()=>{
                        try {
                            if(installed)BlenderLink.Disconnect(fileName);else BlenderLink.Connect(fileName);
                            message.Text="Restart Blender to apply the connection change.";Draw();
                        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){message.Text="Cannot change the link. Check permissions or an edited startup script.";message.Foreground=Alert;}
                    });
                    btn.ToolTip=fileName;btn.HorizontalAlignment=HorizontalAlignment.Left;btn.Foreground=installed?gatewayGold:Accent;group.Children.Add(btn);
                }
                if(group.Children.Count==0)message.Text="No Blender user folder found. Start Blender once and reopen this page.";
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException){message.Text="Could not read Blender user folders.";}
        }
        Draw();
    }
}
