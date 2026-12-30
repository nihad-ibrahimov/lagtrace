using LagTrace;
using System.Windows.Controls.Primitives;

internal static class GameDetectionChecks {
    static void Check(bool ok,string message) {if(!ok)throw new InvalidOperationException(message);}
    [DllImport("user32.dll")] static extern nint SendMessage(nint hwnd,int msg,nint w,nint l);
    internal static void TestWindow() {
        var thread=new Thread(()=>{
            var app=new Application();
            var w=new Window{Width=160,Height=100,ShowInTaskbar=false,ShowActivated=false,Opacity=0};
            app.Startup+=async(_,_)=>{
                w.Show();
                await Task.Delay(3200);w.Hide();
                if(Environment.GetCommandLineArgs().Contains("--exception-code"))Environment.Exit(unchecked((int)0xC0000005));
                await Task.Delay(Environment.GetCommandLineArgs().Contains("--long-test")?15500:2500);w.Close();app.Shutdown();
            };
            app.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    }
    internal static async Task Run(string folder) {
        var rules=new GameRules();
        string? Id(string path)=>GameDetector.Identify(path,rules);
        Check(Id(@"D:\CS2.EXE")=="Counter-Strike 2"&&Id(@"D:\LoL\League of Legends.exe")=="League of Legends","known games");
        Check(Id(@"D:\Riot Games\VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe")=="VALORANT","shipping game");
        Check(Id(@"D:\SteamLibrary\SteamApps\common\Mystery\bin\Mystery64.exe")=="Mystery","steam library");
        Check(Id(@"E:\XboxGames\Winter\Content\winter.exe")=="Winter"&&Id(@"D:\Epic Games\summer\main.exe")=="summer","other stores");
        Check(Id(@"E:\Downloads\Adventure-Win64-Shipping.exe")=="Adventure","standalone UE");
        foreach(string name in new[]{"launcher","CrashReportClient","steam","EpicGamesLauncher","obs64","Discord","msedge","chrome","wallpaper32","LeagueClientUx","EasyAntiCheat_EOS","RiotClientServices","FortniteClient-Win64-Shipping_BE"})
            Check(Id(@"D:\SteamApps\common\Other\"+name+".exe")==null,"unexpected capture "+name);
        Check(GameDetector.Identify(@"D:\Misc\indie.exe",rules,true)=="indie","standalone engine");
        Check(Id(@"D:\Misc\utility.exe")==null,"unrelated app");
        Check(rules.Set(@"D:\CS2.exe",false)&&Id(@"D:\cs2.exe")==null,"ignore wins");
        var file=Path.Combine(folder,"game-rules.txt");
        var exe=Environment.ProcessPath!;
        Check(rules.Set(exe,true),"add custom");
        rules.Save(file);rules=GameRules.Load(file);
        Check(Id(exe)!=null&&Id(@"D:\CS2.exe")==null,"reload rules");
        Check(rules.Set(@"D:\CS2.exe",null)&&Id(@"D:\cs2.exe")!=null,"reset rules");
        File.WriteAllText(Path.Combine(folder,"cs2-mode.txt"),"cs2");
        new GameHistory(folder).SetKeep(true);
        var w=new MainWindow(Path.Combine(folder,"game-test-history.json")){SimulateLimitedAccess=true,ShowActivated=false,Opacity=0,HiddenTestPopup=true,ShowInTaskbar=false};
        w.Show();w.SetupGames(false);w.UpdateLayout();
        Check(w.Other.IsVisible&&w.TitleText.Text=="Game & ping","upgrade UI");
        var button=Find(w.Other,"Enable all games")!;
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(File.ReadAllText(Path.Combine(folder,"game-mode.txt"))=="games","upgrade keeps ping off");
        bool live=Environment.GetCommandLineArgs().Contains("--internet-live");
        bool standalone=live&&!Environment.GetCommandLineArgs().Contains("--skip-standalone");
        static void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Button Named(string text)=>Find(w.Other,text)??throw new InvalidOperationException("Missing "+text);
        if(live){w.UpdateLayout();Click(Named("Enable ping"));}
        Click(w.Internet);w.UpdateLayout();
        if(standalone) {
            Click(Named("Run 30 s test"));await Task.Delay(2800);
            GameAutoChecks.Snap(w,"internet-live-progress");
            for(int i=0;i<350&&Find(w.Other,"Cancel test")!=null;i++)await Task.Delay(100);
            w.UpdateLayout();Check(Find(w.Other,"Export CSV")!=null,"live UI test result");
            GameAutoChecks.Snap(w,"internet-live-complete");
        }
        var began=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        w.ProbePath=async (data,token,limit,progress)=>{
            using var reg=token.Register(()=>canceled.TrySetResult());
            began.SetResult();await Task.Delay(-1,token);
        };
        Click(Named("Run 30 s test"));await began.Task.WaitAsync(TimeSpan.FromSeconds(3));
        SendMessage(new System.Windows.Interop.WindowInteropHelper(w).Handle,0x0112,0xF060,0);
        Check(!w.IsVisible,"close to tray");
        using var process=Process.Start(new ProcessStartInfo(exe,live?"--test-game-window --long-test":"--test-game-window"){UseShellExecute=false,CreateNoWindow=true})!;
        for(int i=0;i<30&&!w.MatchRunning;i++)await Task.Delay(100);
        Check(w.MatchRunning,"detect a real child window on timer");
        Check(canceled.Task.IsCompleted,"game preempts active standalone test");
        var target=GameDetector.Inspect(process.Id,rules);
        Check(target!=null&&GameDetector.Alive(target)&&!GameDetector.Alive(target with {Born=target.Born-1}),"PID lifetime");
        await Task.Delay(2300);
        Check(!process.HasExited&&w.MatchRunning&&w.MatchAlert==null,"recording survives hidden window");
        if(!live)Check(w.SuggestionAlert is {ShowActivated:false,IsVisible:true},"automatic mode suggestion on real process");
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(live?24:8));
        for(int i=0;i<35&&w.MatchAlert==null;i++)await Task.Delay(100);
        Check(!w.MatchRunning&&w.MatchAlert!=null&&w.LastMatch?.GameName==Path.GetFileNameWithoutExtension(exe),"exit detection and actual name");
        Check(w.SuggestionAlert==null,"game report replaces suggestion");
        var r=w.LastMatch!.Result;
        Check(r.Frames==0&&InternetDetective.Available(r)==live,"limited FPS access respects ping setting");
        if(live) {
            Check(r.Internet.Sent+r.Internet.Errors>=12,"automatic game ping count");
            File.WriteAllLines("artifacts/internet-game-live.csv",r.Export());
            Check(r.Export().Count()==r.Points.Length+1,"game timeline CSV length");
            w.Restore();w.UpdateLayout();
            if(standalone)Check(Find(w.Other,"Export CSV")!=null,"cancel preserved completed standalone test");
            Click(Named("Latest game ping  ›"));w.UpdateLayout();
            Check(Find(w.Other,"Internet Detective  ↓")!=null,"open ping report without FPS");
            GameAutoChecks.Snap(w,"internet-game-live");
            Console.WriteLine($"Limited FPS access, automatic capture: {r.Internet.Sent} pings, {r.Internet.Lost} timeouts, {r.Internet.Errors} errors. CSV and report opened.");
        }
        await w.recorder!.Store.Pending;
        Check(!w.recorder.Store.Reports.Any(t=>t.Kind==BoxKind.Exit),"normal game exit has no failure report");
        await CrashAndReopen(w,folder,exe);
        Console.WriteLine("Standalone check preempted by game while hidden. Ping setting respected.");
        Console.WriteLine("Store detection, launchers, custom rules, upgrade, real process, hidden game and exit alert passed.");
        File.Delete(file);File.Delete(Path.Combine(folder,"cs2-mode.txt"));File.Delete(Path.Combine(folder,"game-test-history.json"));
    }
    static async Task CrashAndReopen(MainWindow w,string folder,string exe) {
        static void Click(DependencyObject root,string title) {
            var b=Find(root,title)??throw new InvalidOperationException("Missing "+title);
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        static bool Shown(Window w,string title)=>Find(w,title)?.IsVisible==true;
        var cleanId=w.LastMatch!.Id;
        w.Game.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        w.UpdateLayout();Click(w,"Open latest");w.UpdateLayout();
        Check(!Shown(w,"Open Black Box"),"normal game report does not link to a failure");
        w.DismissGameAlert();
        w.Tray.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        using var failed=Process.Start(new ProcessStartInfo(exe,"--test-game-window --exception-code") {UseShellExecute=false,CreateNoWindow=true})!;
        for(int i=0;i<30&&!w.MatchRunning;i++)await Task.Delay(100);
        Check(w.MatchRunning,"second real game launch");
        await failed.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(9));
        Check(failed.ExitCode==unchecked((int)0xC0000005),"exception status test fixture");
        for(int i=0;i<50&&w.MatchAlert==null;i++)await Task.Delay(100);
        Check(w.MatchAlert!=null&&w.LastMatch?.Id!=cleanId,"new popup after nonzero exit");
        Click(w.MatchAlert!,"Open report  →");
        await w.recorder!.Store.Pending;
        await w.Dispatcher.InvokeAsync(()=>w.UpdateLayout(),DispatcherPriority.Background);
        var trace=w.recorder.Store.Reports.Single(t=>t.Kind==BoxKind.Exit);
        Check(trace.Id==w.LastMatch!.Id&&Shown(w,"Open Black Box"),"game report linked by session");
        if(w.LastMatch.Result.Internet.Sent<5)Check(Find(w,"Open previous  ›")==null,"no premature ping comparison");
        GameAutoChecks.Snap(w,"game-exit-linked");
        Click(w,"Open Black Box");w.UpdateLayout();
        Check(w.TitleText.Text=="Black Box"&&Shown(w,"Open game report")&&Shown(w,"Export redacted CSV"),"open linked trace");
        GameAutoChecks.Snap(w,"black-box-exit");
        Click(w,"Open game report");w.UpdateLayout();
        Check(Shown(w,"Open Black Box"),"return to exact report");
        w.Close();

        var reopened=new MainWindow(Path.Combine(folder,"game-test-history.json")) {
            SimulateLimitedAccess=true,ShowActivated=false,Opacity=0,HiddenTestPopup=true,ShowInTaskbar=false
        };
        reopened.Show();reopened.SetupGames(false);
        await reopened.recorder!.Store.Pending;
        reopened.Game.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));reopened.UpdateLayout();
        Click(reopened,"Open latest");reopened.UpdateLayout();
        Check(reopened.recorder.Store.Reports.Count(t=>t.Kind==BoxKind.Exit)==1&&reopened.recorder.Store.Reports.All(t=>t.Kind!=BoxKind.Interrupted),"one exit and no false interruption");
        Check(reopened.LastMatch?.Id==trace.Id&&Shown(reopened,"Open Black Box"),"reload linked game and trace from disk");
        Click(reopened,"Open Black Box");reopened.UpdateLayout();
        Check(Shown(reopened,"Open game report"),"reverse link survives relaunch");
        reopened.ClearHistory();reopened.Close();
        var stored=new GameHistory(folder);stored.Load();
        Check(stored.Latest==null&&!Directory.Exists(Path.Combine(folder,"black-box")),"no residual recordings after clear");
        stored.SetKeep(false);Directory.Delete(Path.Combine(folder,"game-sessions"));
        Console.WriteLine("Real process nonzero exit, notification, linked reports, reopen and wipe passed.");
    }
    static Button? Find(DependencyObject root,string name) {
        if(root is Button b&&b.Content as string==name)return b;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
            if(Find(VisualTreeHelper.GetChild(root,i),name) is {} match)return match;
        }
        return null;
    }
}
