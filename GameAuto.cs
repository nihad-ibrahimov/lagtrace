using System.Windows.Automation;
using System.ComponentModel;

namespace LagTrace;

public partial class MainWindow {
    string GamesFile=>Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!,"game-mode.txt");
    readonly DispatcherTimer gameWatch=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer matchTimeout=new(){Interval=TimeSpan.FromSeconds(20)};
    bool autoGames,autoPing=true,gamesConfigured,requesting,gamesReady;
    GameTarget? skipGame;
    bool legacyCs,askAtSignIn;
    string GameMode=>(legacyCs?"cs2":"games")+(autoPing?"+ping":"")+(askAtSignIn?"+ask":"");
    GameRules rules=new();
    string RulesFile=>Path.Combine(Path.GetDirectoryName(GamesFile)!,"game-rules.txt");
    string accessHint="";
    GameFrames? fpsHelper;

    internal bool HiddenTestPopup {get;init;}
    internal Window? MatchAlert {get;private set;}
    internal Func<GameTarget?>? DetectGame {get;init;}
    internal Func<GameTarget,bool> IsGameAlive {get;init;}=GameDetector.Alive;
    internal bool SimulateLimitedAccess {get;init;}
    internal bool MatchRunning=>gameRun?.IsMatch==true;
    internal MatchReport? LastMatch=>latestMatch;
    bool LocalAccess=>!SimulateLimitedAccess&&GameCapture.Bundled&&GameFrames.HasTraceAccess;
    bool CanTrace=>LocalAccess||fpsHelper?.Ready==true;
    internal void SetupGames(bool trayOnly) {
        if(gamesReady)return;
        gamesReady=true;
        StartSuggestions();
        if(!preview)matches.Load();
        try {
            var modeFile=File.Exists(GamesFile)?GamesFile:Path.Combine(Path.GetDirectoryName(GamesFile)!,"cs2-mode.txt");
            if(File.Exists(modeFile)) {
                string mode=File.ReadAllText(modeFile).Trim();
                askAtSignIn=mode is "games+ask" or "games+ping+ask";
                if(askAtSignIn)mode=mode[..^4];
                legacyCs=mode is "cs2" or "cs2+ping";
                autoGames=legacyCs||mode is "games" or "games+ping";
                gamesConfigured=autoGames||mode=="off";autoPing=mode is not ("games" or "cs2");
            }
            rules=GameRules.Load(RulesFile);
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidDataException){accessHint="Could not read game settings.";}
        gameWatch.Tick+=(_,_)=>PollGame();
        matchTimeout.Tick+=(_,_)=>DismissGameAlert();
        if((!gamesConfigured||legacyCs)&&!trayOnly)ShowPage(Game);
        if(!autoGames)return;
        if((!trayOnly||askAtSignIn)&&!LocalAccess&&GameCapture.Bundled&&!SimulateLimitedAccess)RequestFrames();
        else StartWatcher();
        RefreshStatus();
    }
    void ConfigureGames(bool enable) {
        autoGames=enable;legacyCs=false;gamesConfigured=true;accessHint="";
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(GamesFile)!);
            File.WriteAllText(GamesFile,enable?GameMode:"off");
        }catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
            accessHint="Could not save your choice for the next launch.";
        }
        if(!enable) {
            gameWatch.Stop();skipGame=null;
            if(MatchRunning)StopGame();
            fpsHelper?.Dispose();fpsHelper=null;
            DismissGameAlert();
        }else if(!CanTrace&&GameCapture.Bundled&&!SimulateLimitedAccess)RequestFrames();
        else StartWatcher();
        if(currentPage==Game)ShowGame();
        RefreshStatus();
    }
    async void RequestFrames() {
        if(requesting||CanTrace||!autoGames)return;
        requesting=true;
        if(currentPage==Game)ShowGame();
        try {
            fpsHelper?.Dispose();fpsHelper=null;
            var helper=await GameFrames.Open();
            if(closing||!autoGames)helper.Dispose();
            else {fpsHelper=helper;accessHint="";}
        }catch(Win32Exception ex) when(ex.NativeErrorCode==1223) {
            accessHint="Windows approval declined. FPS is off for this launch.";
        }catch(Exception ex) when(ex is Win32Exception or UnauthorizedAccessException or IOException or OperationCanceledException or InvalidOperationException) {
            accessHint="Unable to start the FPS helper. Retry access before playing.";
        }finally {
            requesting=false;
            if(!closing&&autoGames){StartWatcher();if(currentPage==Game)ShowGame();}
        }
    }
    void StartWatcher() {
        gameWatch.Start();PollGame();
    }
    void CloseGames() {
        gameWatch.Stop();DismissGameAlert();
        fpsHelper?.Dispose();fpsHelper=null;
    }
    internal void PollGame() {
        if(!autoGames||!Active||requesting||importing)return;
        if(gameRun!=null||!pendingStop.IsCompleted||finishingMatch)return;
        if(skipGame!=null&&!IsGameAlive(skipGame))skipGame=null;
        var match=DetectGame!=null?DetectGame():GameDetector.Find(rules,skipGame,legacyCs);
        if(match==null||match==skipGame||legacyCs&&match.Name!="Counter-Strike 2")return;
        BeginGame(new GameRun(match.Pid,autoPing,match,fpsHelper?.Ready==true?fpsHelper:null,LocalAccess),match.Name);
    }
    void BeginGame(GameRun run,string label) {
        CancelInternetCheck();
        recorder?.Track(run.ObservedTarget);
        gameLabel=label;gameRun=run;gameData=run.Data;gameResult=null;gameNotice="";
        gameTick.Tick+=GameUpdate;gameTick.Start();
        if(run.IsMatch)CheckSuggestions();
        if(currentPage==Internet)ShowInternet();
        if(currentPage==Game&&viewingMatch==null)ShowGame();
        RefreshStatus();
    }
    void EndMatch(bool limited) {
        if(gameRun is not {IsMatch:true} run)return;
        skipGame=run.Target;
        StopGame(true,limited);
        if(currentPage==Game&&viewingMatch==null)ShowGame();RefreshStatus();
    }
    void AutomaticControls() {
        if(!gamesReady||gameRun!=null)return;
        var card=ReportCard(Other,new(22,19,22,19));
        var border=(Border)card.Parent;
        border.Background=new LinearGradientBrush(Color.FromRgb(20,45,48),Color.FromRgb(20,26,36),18);
        border.BorderBrush=new SolidColorBrush(Color.FromRgb(39,73,78));
        var title=new DockPanel();
        RightSide(title,Bubble(requesting?"Awaiting approval":!autoGames?"Off":Active?"●  Automatic":"Paused",
            requesting||autoGames&&!Active?gatewayGold:autoGames?Accent:Slate));
        title.Children.Add(IconLine((string)Game.Tag,"Automatic game reports",Accent,19));card.Children.Add(title);
        void Note(string text,Brush? brush=null) {
            var desc=Text(text,14,brush??Ink);desc.Margin=new(0,9,0,0);card.Children.Add(desc);
        }
        if(requesting) {Note("Waiting for Windows approval. You can continue without FPS.");return;}
        var row=Across();row.Margin=new(0,16,0,0);
        if(!autoGames) {
            Note("Launch games normally. LagTrace records performance and available thermal sensors in the tray. Your report opens from the exit notification.");
            var ping=new CheckBox{IsChecked=autoPing,Content=Text("Track ping to your gateway and 1.1.1.1 every second during play",13,Ink),
                VerticalContentAlignment=VerticalAlignment.Center,Margin=new(0,13,0,0)};
            ping.Click+=(_,_)=>autoPing=ping.IsChecked==true;
            card.Children.Add(ping);
            var enable=ActionButton("Enable game reports",()=>ConfigureGames(true),true);
            enable.Tag="M5,3 L20,12 L5,21 Z";row.Children.Add(enable);
            if(!gamesConfigured) {
                var later=ActionButton("Manual only",()=>{ConfigureGames(false);ShowPage(Home);});
                later.Margin=new(8,0,0,0);row.Children.Add(later);
            }
            card.Children.Add(row);
            if(!CanTrace)Note("Windows may ask for FPS access when you open LagTrace.",Slate);
        }else {
            Note(!Active?"Resume monitoring to detect games.":legacyCs?"Currently watching CS2 only. Enable other games to expand automatic recording.":
                "Open a game normally. Keep LagTrace in the tray for a report when you quit.");
            var status=Across();status.Margin=new(0,12,0,0);
            void State(string text,Brush tone){
                var pill=Bubble(text,tone);pill.Margin=new(0,0,8,0);status.Children.Add(pill);
            }
            State(CanTrace?"FPS ready":"FPS unavailable",CanTrace?Accent:gatewayGold);
            State("CPU + sensors",Accent);State(autoPing?"Ping on":"Ping off",autoPing?pingBlue:Slate);
            card.Children.Add(status);
            if(!CanTrace&&GameCapture.Bundled&&!SimulateLimitedAccess){var fps=ActionButton("Allow FPS",RequestFrames,true);fps.Margin=new(0,0,8,0);row.Children.Add(fps);}
            if(legacyCs)row.Children.Add(ActionButton("Enable all games",()=>ConfigureGames(true),true));
            else {
                var add=ActionButton("Manage games",()=>{showRules=!showRules;ShowGame();});
                add.Margin=new(row.Children.Count>0?8:0,0,0,0);row.Children.Add(add);
            }
            var toggle=ActionButton(autoPing?"Disable ping":"Enable ping",()=>{autoPing=!autoPing;SavePing();});
            toggle.Margin=new(row.Children.Count>0?8:0,8,8,8);row.Children.Add(toggle);
            var disable=ActionButton("Disable",()=>ConfigureGames(false));
            disable.ToolTip="Disable automatic game reports";
            AutomationProperties.SetName(disable,"Disable automatic game reports");
            row.Children.Add(disable);
            row.Margin=new(0,7,0,-7);card.Children.Add(row);
            if(!legacyCs){
                Note("Close with × to keep tracking in the tray. Add a missing game in Manage games.",Slate);
                if(showRules)RuleControls(card);
            }
            if(!autoPing)Note("Ping tests the gateway and 1.1.1.1 once per second during play.",Slate);
        }
        if(accessHint!="")Note(accessHint,Alert);
    }
    void SavePing() {
        try {File.WriteAllText(GamesFile,GameMode);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){accessHint="This setting applies to this launch only.";}
        ShowGame();
    }
    internal void DismissGameAlert() {
        matchTimeout.Stop();MatchAlert?.Close();
    }
    void OpenMatch(MatchReport report,bool showInternet=false) {
        DismissGameAlert();Restore();
        section=Section.Main;ReleaseDetails();currentPage=Game;
        foreach(var button in new[]{Home,Logs,BlackBox,Compare,Game,Internet,Thermal,Profiles,Insights,Settings})Highlight(button,button==Game,true);
        Actions.Visibility=Overview.Visibility=Visibility.Collapsed;
        viewingMatch=report;
        TitleText.Text="Game session report";
        Subtitle.Text=report.Label+"    /    "+Duration(report.Result.Points.Length)+" duration";
        Other.Children.Clear();Scroll.ScrollToHome();ReportActions.Children.Clear();
        var back=ActionButton("Game & ping",()=>ShowPage(Game));
        back.Tag="M20,12 H4 M11,5 L4,12 L11,19";ReportActions.Children.Add(back);
        var export=ActionButton("Export CSV",()=>SaveTimeline(report.Result),true);
        export.Tag=SaveGlyph;export.Margin=new(9,0,0,0);ReportActions.Children.Add(export);
        var panel=new StackPanel();Other.Children.Add(panel);
        DrawReport(panel,report.Result,report.GameName,report.Note,null);
        AddExitLink(panel,report);
        if(showInternet){UpdateLayout();panel.Children.OfType<Border>().FirstOrDefault(b=>b.Name=="InternetPanel")?.BringIntoView();}
        RefreshStatus();
    }
    internal void Announce(MatchReport report) {
        matches.Add(report);
        if(closing||locked||paused)return;
        DismissSuggestion();DismissAlert();DismissGameAlert();
        var work=SystemParameters.WorkArea;
        double width=Math.Min(388,work.Width-32);
        var r=report.Result;
        var box=new StackPanel();
        var head=new DockPanel();
        var close=ActionButton("×",DismissGameAlert);
        close.Padding=new(8,1,8,3);DockPanel.SetDock(close,Dock.Right);
        AutomationProperties.SetName(close,"Dismiss game report");
        head.Children.Add(close);
        head.Children.Add(IconLine((string)Game.Tag,report.Limited?"Recording limit reached":"Game report ready",Accent,16));
        box.Children.Add(head);
        var game=Text(report.GameName,14,Accent,true);game.Margin=new(0,5,0,0);game.TextWrapping=TextWrapping.NoWrap;game.TextTrimming=TextTrimming.CharacterEllipsis;box.Children.Add(game);
        string fps=r.Fps.HasValue?$"{r.Fps:0.#} FPS":"FPS unavailable";
        string ping=r.Internet.Median.HasValue?$"  ·  {r.Internet.Median:0.#} ms ping":"";
        var values=Text($"{Duration(r.Points.Length)}  ·  {fps}{ping}",14,Ink,true);values.Margin=new(0,8,0,10);box.Children.Add(values);
        var open=ActionButton("Open report  →",()=>OpenMatch(report));
        open.Background=Accent;open.Foreground=chartWell;open.BorderBrush=Accent;
        open.Padding=new(10,5,10,5);open.HorizontalAlignment=HorizontalAlignment.Left;box.Children.Add(open);
        var border=new Border{Background=(Brush)Resources["Surface"],BorderBrush=Accent,BorderThickness=new(3,0,0,0),
            Child=box,Padding=new(16,12,16,12),Cursor=Cursors.Hand};
        border.MouseLeftButtonUp+=(_,e)=>{if(!e.Handled)OpenMatch(report);};
        var popup=new Window {
            Title="LagTrace game report",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,ShowActivated=false,Topmost=true,WindowStartupLocation=WindowStartupLocation.Manual,
            Width=width,Height=156,Left=work.Right-width-16,Top=work.Bottom-172,
            FontFamily=FontFamily,Content=border
        };
        MatchAlert=popup;AutomationProperties.SetAutomationId(popup,"LagTraceGameReport");
        popup.Closed+=(_,_)=>{matchTimeout.Stop();MatchAlert=null;};
        if(HiddenTestPopup)popup.Opacity=0;
        popup.Show();matchTimeout.Start();
    }
    static string Duration(int seconds)=>seconds>=3600?$"{seconds/3600}:{seconds/60%60:00}:{seconds%60:00}":$"{seconds/60:00}:{seconds%60:00}";
}
