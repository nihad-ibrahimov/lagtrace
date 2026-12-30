using System.Windows.Automation;
using System.Windows.Interop;

namespace LagTrace;

internal sealed record ProfileSignals(GameTarget? Game=null,string? Render=null,bool OnBattery=false,int? Percent=null,int Minute=720) {
    internal static string? Blender() {
        string? unlinked=null;bool rendering=false;
        using var me=Process.GetCurrentProcess();
        foreach(var process in Process.GetProcessesByName("blender"))using(process) {
            try {
                if(process.SessionId!=me.SessionId)continue;
                if(ProfileEngine.Rendering(process.Id)){rendering=true;continue;}
                if(process.MainWindowHandle==0||process.MainModule?.FileVersionInfo is not {} version)continue;
                string script=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Blender Foundation","Blender",$"{version.FileMajorPart}.{version.FileMinorPart}","scripts","startup","lagtrace_render_signal.py");
                if(!File.Exists(script))unlinked="app";
            }catch(Exception e) when(e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException){}
        }
        return rendering?"render":unlinked;
    }
}
public partial class MainWindow {
    readonly HashSet<string> quickModes=[];
    readonly HashSet<string> suggested=[];
    readonly DispatcherTimer suggestionTimer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer suggestionTimeout=new(){Interval=TimeSpan.FromSeconds(18)};
    string SuggestionsFile=>Path.Combine(Path.GetDirectoryName(ProfileFile)!,"mute-profile-tips");
    bool tipsEnabled=true,scanningTips,quietNow;
    bool? previousQuiet;
    int tipGeneration;
    string? displayedTip;
    ProfileSignals observed=new();
    internal Window? SuggestionAlert {get;private set;}
    internal bool QuickActive(string id)=>quickModes.Contains(id);
    void LoadSuggestions() {
        tipsEnabled=!File.Exists(SuggestionsFile);
        suggestionTimer.Tick+=(_,_)=>CheckSuggestions();
        suggestionTimeout.Tick+=(_,_)=>DismissSuggestion();
    }
    void StartSuggestions() {
        if(Active&&gamesReady&&!preview&&DetectGame==null&&!profileLocked&&(tipsEnabled||quickModes.Count!=0))suggestionTimer.Start();
    }
    void StopSuggestions() {
        suggestionTimer.Stop();tipGeneration++;DismissSuggestion();
    }
    void SetTips(bool enabled) {
        try {
            if(enabled)File.Delete(SuggestionsFile);
            else {
                Directory.CreateDirectory(Path.GetDirectoryName(ProfileFile)!);
                File.WriteAllText(SuggestionsFile,"off");
            }
            tipsEnabled=enabled;profileMessage="";
            if(!enabled)DismissSuggestion();
            if(!enabled&&quickModes.Count==0)StopSuggestions();else StartSuggestions();
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){profileMessage="Could not save the notification setting.";}
        ShowProfiles();
    }
    async void CheckSuggestions() {
        if(!suggestionTimer.IsEnabled||!Active||scanningTips)return;
        scanningTips=true;
        int version=tipGeneration;
        try {
            var known=gameRun?.Target??skipGame;
            bool useDetector=!autoGames;
            var previous=observed.Game;
            var signals=await Task.Run(()=>{
                GameTarget? game=known!=null&&GameDetector.Alive(known)?known:null;
                if(game==null&&useDetector) {
                    if(previous!=null&&GameDetector.Alive(previous))game=previous;
                    else {
                        try {game=GameDetector.Find(GameRules.Load(RulesFile),null);}
                        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){}
                    }
                }
                var power=Hardware.BatteryStatus();
                var now=DateTime.Now;
                return new ProfileSignals(game,ProfileSignals.Blender(),power.Battery,power.Percent,now.Hour*60+now.Minute);
            });
            if(version==tipGeneration&&Active)ObserveSuggestions(signals);
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidDataException or InvalidOperationException) {
            // A failed scan must not leave a temporary adjustment running indefinitely.
            if(version==tipGeneration)ObserveSuggestions(new());
        }finally{scanningTips=false;}
    }
    internal void ObserveSuggestions(ProfileSignals next) {
        if(!Active||preview||profileLocked)return;
        bool changed=false;
        void End(string id) {
            if(displayedTip==id)DismissSuggestion();
            suggested.Remove(id);
            if(quickModes.Remove(id))changed=true;
        }
        if(next.Game!=observed.Game)End("gaming");
        if(next.Render!=observed.Render)End("render");
        if(!next.OnBattery)End("battery");
        var quiet=ProfilesConfig.FirstOrDefault(r=>r.Id=="quiet");
        quietNow=quiet?.Matches(false,false,false,next.Minute,[],null)==true;
        if(!quietNow)End("quiet");
        bool quietStart=previousQuiet==false&&quietNow;
        previousQuiet=quietNow;
        observed=next;
        if(changed)RefreshQuick();
        if(!tipsEnabled||SuggestionAlert!=null||MatchAlert!=null||alert!=null||profileFault)return;
        bool Offer(string id) {
            if(suggested.Contains(id)||quickModes.Contains(id))return false;
            var rule=ProfilesConfig.FirstOrDefault(r=>r.Id==id);
            if(rule==null)return false;
            suggested.Add(id);
            if(rule.Enabled||manualModes.Contains(id)||ProfilesConfig.Any(r=>r.Enabled&&r.Trigger==rule.Trigger))return false;
            Suggest(rule,next);return true;
        }
        if(next.OnBattery&&next.Percent is >=0 and <=25&&Offer("battery"))return;
        if(next.Game!=null&&Offer("gaming"))return;
        if(next.Render!=null&&Offer("render"))return;
        if(quietStart&&next.Game==null&&next.Render==null)Offer("quiet");
    }
    void RefreshQuick() {
        UpdateProfiles();
        if(currentPage==Profiles&&section==Section.Main&&repaintProfiles!=null)ShowProfiles();
        if(!tipsEnabled&&quickModes.Count==0)StopSuggestions();
    }
    void DismissSuggestion() {
        suggestionTimeout.Stop();
        displayedTip=null;
        SuggestionAlert?.Close();
    }
    void Suggest(AutomationRule rule,ProfileSignals signal) {
        var id=rule.Id;
        var (headline,until)=id switch {
            "gaming"=>(signal.Game!.Name+" detected","until the game closes"),
            "battery"=>($"Battery at {signal.Percent}%","until you plug in"),
            "render" when signal.Render=="render"=>("Blender is rendering","until rendering stops"),
            "render"=>("Blender is open","until Blender closes"),
            _=>("Quiet hours started",$"until {rule.End/60:00}:{rule.End%60:00}")
        };
        void Accept() {
            if(!Active||displayedTip!=id)return;
            DismissSuggestion();
            if(!tipsEnabled||profileFault||rule.Enabled||manualModes.Contains(id))return;
            quickModes.Add(id);RefreshQuick();
        }
        var body=new StackPanel();
        var top=new DockPanel();
        var close=Segment("×",DismissSuggestion);close.Padding=new(8,0,8,3);
        AutomationProperties.SetName(close,"Dismiss suggestion");RightSide(top,close);
        top.Children.Add(IconLine(BoltGlyph,"LagTrace   ·   Smart Profiles",Accent,14));body.Children.Add(top);
        var heading=Text(headline,17,Ink,true);heading.Margin=new(0,4,0,4);
        heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;body.Children.Add(heading);
        var scope=rule.Targets.Length==0?"background browsers and sync apps":"your selected background apps";
        var detail=Text($"Lower priority for {scope} {until}.",13,Slate);
        detail.Margin=new(0,0,0,12);body.Children.Add(detail);
        var actions=Across();
        var run=ActionButton("Start "+rule.Name,Accept,true);
        run.Padding=new(13,6,13,6);actions.Children.Add(run);
        var later=Segment("Not now",DismissSuggestion);later.Margin=new(9,0,0,0);actions.Children.Add(later);
        body.Children.Add(actions);
        var card=new Border{Background=(Brush)Resources["Surface"],BorderBrush=Accent,BorderThickness=new(3,0,0,0),
            Padding=new(16,12,16,14),Cursor=Cursors.Hand,Child=body};
        card.MouseLeftButtonUp+=(_,e)=>{if(!e.Handled)Accept();};
        var work=SystemParameters.WorkArea;
        double width=Math.Min(396,work.Width-32);
        var popup=new Window{Title="LagTrace profile suggestion",ShowActivated=false,ShowInTaskbar=false,
            Topmost=true,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,WindowStartupLocation=WindowStartupLocation.Manual,
            Width=width,SizeToContent=SizeToContent.Height,Left=work.Right-width-16,Top=work.Bottom-200,Content=card,FontFamily=FontFamily};
        AutomationProperties.SetAutomationId(popup,"LagTraceProfileSuggestion");
        popup.SourceInitialized+=(_,_)=>{
            // MA_NOACTIVATE accepts the click without stealing focus from the game.
            HwndSource.FromHwnd(new WindowInteropHelper(popup).Handle)?.AddHook(NoProfileFocus);
        };
        popup.SizeChanged+=(_,_)=>popup.Top=work.Bottom-popup.ActualHeight-16;
        popup.Closed+=(_,_)=>{suggestionTimeout.Stop();SuggestionAlert=null;displayedTip=null;};
        if(HiddenTestPopup)popup.Opacity=0;
        displayedTip=id;SuggestionAlert=popup;popup.Show();suggestionTimeout.Start();
    }
    static nint NoProfileFocus(nint hwnd,int msg,nint wParam,nint lParam,ref bool handled) {
        if(msg!=0x21)return 0;
        handled=true;return 3;
    }
}
