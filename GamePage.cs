namespace LagTrace;

public partial class MainWindow {
    volatile GameRun? gameRun;
    bool finishingMatch;
    MatchReport? viewingMatch;
    GameData? gameData;
    GameReport? gameResult;
    Task pendingStop=Task.CompletedTask;
    readonly DispatcherTimer gameTick=new(){Interval=TimeSpan.FromSeconds(1)};
    string gameLabel="",gameNotice="";
    int gamePid;
    bool gamePing,gameBusy,importing;
    int importVersion;
    StackPanel? gameView;

    void ResetGame() {
        importVersion++;importing=false;
        gameResult=null;gameData=null;gameLabel="";gameNotice="";gamePing=false;gamePid=0;
    }
    void StopGame(bool notify=false,bool limited=false) {
        if(gameRun is {} run) {
            if(run.IsMatch)skipGame=run.Target;
            recorder?.EndGame(run,notify&&!limited||!run.IsMatch&&run.Finished.IsCompleted);
            gameRun=null;
            gameTick.Stop();gameTick.Tick-=GameUpdate;
            run.Stop();
            gameNotice=run.Notice;
            pendingStop=run.Finished;
            if(!closing) {
                finishingMatch=notify;
                _=FinishGame(run,notify,limited);
            }
        }
        if(closing)pendingStop.Wait(TimeSpan.FromSeconds(3));
    }
    async Task FinishGame(GameRun run,bool notify,bool limited) {
        try {
            await run.Finished;
            if(closing||gameRun!=null||run.Data!=gameData)return;
            var result=await Task.Run(run.FinalReport);
            if(closing||run.Data!=gameData)return;
            gameNotice=run.Notice;
            gameResult=result;
            if(run.IsMatch) {
                gameLabel=$"{run.Target!.Name}  ·  {run.Since:MMM d, HH:mm}";
                if(result.Frames==0)gameNotice="No FPS samples. "+(CanTrace?"Check Windows trace access and the game process.":"Allow FPS before the next session.");
                if(notify)Announce(new(gameLabel,result,gameNotice,limited,run.Target.Name){Started=run.Since,Id=run.SessionId});
            }
        }finally{
            if(notify)finishingMatch=false;
            if(!closing&&gameRun==null) {
                if(currentPage==Game&&viewingMatch==null)ShowGame();
                if(currentPage==Internet)ShowInternet();
                RefreshStatus();
            }
        }
    }
    async void GameUpdate(object? sender,EventArgs args) {
        if(gameRun is not {} run)return;
        if(run.Target is {} tracked&&!IsGameAlive(tracked)){EndMatch(false);return;}
        if(run.Finished.IsCompleted||run.Data.Elapsed>=run.Data.Capacity) {
            if(run.IsMatch){EndMatch(true);return;}
            StopGame();if(currentPage==Game&&viewingMatch==null)ShowGame();RefreshStatus();return;
        }
        if(gameBusy||BackgroundOnly||currentPage!=Game||viewingMatch!=null)return;
        gameBusy=true;
        try {
            var report=await Task.Run(run.Data.Report);
            if(gameRun!=run)return;
            gameNotice=run.Notice;gameResult=report;
            if(currentPage==Game&&viewingMatch==null)GameResults();
        }finally{gameBusy=false;}
    }
    static List<(int id,string name)> GameWindows() {
        var apps=new List<(int id,string name)>();
        foreach(var process in Process.GetProcesses())using(process) {
            try {
                if(process.Id!=Environment.ProcessId&&process.MainWindowHandle!=0)
                    apps.Add((process.Id,$"{process.ProcessName}  ·  {process.Id}"));
            }catch(Exception ex) when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException){}
        }
        apps.Sort((a,b)=>StringComparer.OrdinalIgnoreCase.Compare(a.name,b.name));
        apps.Insert(0,(0,"Network only"));
        return apps;
    }
    void ExportGame() {
        if(gameResult is {} report)SaveTimeline(report);
    }
    void SaveTimeline(GameReport report) {
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Timeline (*.csv)|*.csv",FileName=$"LagTrace-{DateTime.Now:yyyyMMdd-HHmmss}.csv"};
        if(dialog.ShowDialog(this)!=true)return;
        try {File.WriteAllLines(dialog.FileName,report.Export());}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {MessageBox.Show(this,"Cannot write that file. Choose another location.","LagTrace");}
    }
    async void LoadFrames() {
        var open=new Microsoft.Win32.OpenFileDialog{Filter="PresentMon capture (*.csv)|*.csv",CheckFileExists=true};
        if(open.ShowDialog(this)!=true)return;
        var id=++importVersion;
        importing=true;ShowGame();
        try {
            var data=await Task.Run(()=>PresentCsv.Import(open.FileName));
            if(id!=importVersion||closing)return;
            gameData=data;gameResult=data.Report();gameNotice="";
            gameLabel="Imported CSV  ·  first 10 min  ·  busiest swap chain";
        }catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException) {
            if(id==importVersion)gameNotice=ex is InvalidDataException?ex.Message:"Cannot read that file. Check access and try again.";
        }finally {
            if(id==importVersion){importing=false;if(!closing&&currentPage==Game)ShowGame();}
        }
    }
    internal void GameExample() {
        if(gameRun!=null||importing)return;
        gameData=GameData.Example();gameResult=GameData.ExampleReport(gameData);
        gameLabel="Example  ·  simulated data";gameNotice="";
        ShowPage(Game);
    }
    void ShowGame() {
        viewingMatch=null;ReportActions.Children.Clear();
        TitleText.Text="Game & ping";
        Subtitle.Text="Track frame times, CPU load and network latency together.";
        Other.Children.Clear();
        if(latestMatch!=null)GameSessions();
        AutomaticControls();
        if(latestMatch==null)GameSessions();
        if(gameRun==null) {
            var setup=Card(finishingMatch?"Preparing game report…":importing?"Reading frames…":"Manual recording");
            if(!importing&&!finishingMatch) {
                var apps=GameWindows();
                if(!apps.Any(p=>p.id==gamePid))gamePid=0;
                var row=new WrapPanel{Margin=new(0,12,0,8)};
                var select=ActionButton((gamePid==0?"Select game  /  Network only":apps.First(p=>p.id==gamePid).name)+"  ▾",()=>{});
                select.MaxWidth=240;select.Margin=new(0,3,0,3);
                select.ToolTip="Choose a running game or test the network alone";
                select.Click+=(_,_)=>{
                    var popup=new ContextMenu{Background=chartWell,Foreground=Ink,BorderBrush=tint,PlacementTarget=select,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
                    foreach(var p in GameWindows()) {
                        var option=new MenuItem{Header=p.name,Foreground=Ink,Background=chartWell,IsChecked=p.id==gamePid};
                        option.Click+=(_,_)=>{gamePid=p.id;ShowGame();};
                        popup.Items.Add(option);
                    }
                    popup.IsOpen=true;
                };
                row.Children.Add(select);
                void Add(string name,Action go,bool primary=false) {
                    var btn=ActionButton(name,go,primary);
                    btn.Margin=new(8,3,0,3);row.Children.Add(btn);
                }
                bool network=gamePing||gamePid==0;
                if(Active&&pendingStop.IsCompleted) Add(gamePid==0?"Start ping test":"Start recording",()=>{
                    gameLabel=apps.First(p=>p.id==gamePid).name;
                    if(gamePid!=0&&!GameWindows().Any(p=>p.id==gamePid&&p.name==gameLabel)) {
                        gameNotice="The selected window is no longer available. Choose a running game.";
                        gamePid=0;ShowGame();return;
                    }
                    if(gamePid!=0&&GameDetector.Inspect(gamePid,rules) is {} match)BeginGame(new GameRun(gamePid,network,match,fpsHelper?.Ready==true?fpsHelper:null,LocalAccess),match.Name);
                    else BeginGame(new GameRun(gamePid,network),gameLabel);
                },true);
                Add("Import CSV",LoadFrames);Add("Example",GameExample);
                if(gameResult!=null&&!ReferenceEquals(latestMatch?.Result,gameResult)) {
                    Add("Export timeline",ExportGame);
                    Add("Clear",()=>{ResetGame();ShowGame();});
                }
                setup.Children.Add(row);
                if(!Active)setup.Children.Add(Text("Resume monitoring to start a recording.",13,Alert));
                if(!pendingStop.IsCompleted)setup.Children.Add(Text("Finishing capture…",13,Slate));
                string info="Ping your gateway and 1.1.1.1 once a second for up to 10 minutes.";
                if(gamePid==0)setup.Children.Add(Text(info+" Choose a game from the menu for FPS.",13,Slate));
                else {
                    if(GameDetector.Inspect(gamePid,rules)!=null)info="Ping your gateway and 1.1.1.1 every second until exit (up to 6 hours).";
                    var check=new CheckBox{IsChecked=network,Content=Text(info,13,Slate),VerticalContentAlignment=VerticalAlignment.Center};
                    check.Click+=(_,_)=>{gamePing=check.IsChecked==true;ShowGame();};
                    setup.Children.Add(check);
                }
            }
        }else {
            var current=Card("Recording  ·  "+gameLabel);
            Item(current,MatchRunning?"Report when the game exits  ·  up to 6 hours":"Stops after 10 minutes","Continues in the tray. Pause or lock the PC to stop.","Stop",()=>{
                StopGame();ShowGame();RefreshStatus();
            },Accent);
        }
        if(gameRun is {TracksHardware:true})DriverControls(Other);
        if(latestMatch!=null&&ReferenceEquals(latestMatch.Result,gameResult)&&gameRun==null){gameView=null;return;}
        gameView=new StackPanel();
        Other.Children.Add(gameView);
        GameResults();
    }
    void GameResults() {
        if(gameView==null)return;
        DrawReport(gameView,gameResult,gameLabel,gameNotice,gameRun);
    }
}
