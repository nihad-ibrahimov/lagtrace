using LagTrace;
using Forms=System.Windows.Forms;

internal static class StallIntegration
{
    public static void Run() {
        var got=new TaskCompletionSource<Forms.Form>();
        var worker=new Thread(()=>{
            using var sample=new Forms.Form{ShowInTaskbar=false};
            _=sample.Handle;
            got.SetResult(sample);
            Forms.Application.Run();
        }){IsBackground=true};
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        var target=got.Task.GetAwaiter().GetResult();
        var ui=new Thread(()=>Exercise(target));
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();ui.Join();
        target.BeginInvoke(()=>Forms.Application.ExitThread());
        worker.Join(1500);
    }

    static void Exercise(Forms.Form target) {
        var app=new Application();
        var folder=Directory.CreateTempSubdirectory("LagTraceIntegration-").FullName;
        var path=Path.Combine(folder,"history.json");
        var window=new MainWindow(path){ShowActivated=false,ShowInTaskbar=false,Opacity=0,ProbeTarget=target.Handle};
        app.Startup+=async (_,_)=>{
            await Task.Delay(1400);
            foreach(var ms in new[]{460, 2840, 4160}) {
                bool trayMode=ms==4160;
                if(trayMode) {
                    window.Tray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    if(window.IsVisible)throw new Exception("Window not hidden for tray test");
                }
                int count=History.Read(path).Events.Count;
                var previous=window.CurrentAlert;
                var wait=new Stopwatch();
                var budget=Stopwatch.StartNew();
                target.BeginInvoke(()=>{wait.Start();Thread.Sleep(ms);wait.Stop();});
                var alerts=new HashSet<Window>();
                bool done=false;
                while(budget.ElapsedMilliseconds<ms+1400) {
                    await Task.Delay(40);
                    if(window.CurrentAlert is Window toast&&!ReferenceEquals(toast,previous))alerts.Add(toast);
                    if(ms<1000||wait.IsRunning||wait.ElapsedMilliseconds==0||(!trayMode&&window.Status.Text!="Live"))continue;
                    var saved=History.Read(path);
                    if(saved.Events.Count!=count+1)continue;
                    var final=saved.Events.Last();
                    if(Math.Abs(final.Seconds-wait.Elapsed.TotalSeconds)>.24)continue;
                    Console.WriteLine($"Recovery persisted (tray={trayMode}): {wait.Elapsed.TotalSeconds:F3} s actual, {final.Seconds:F3} s recorded, observed file after {budget.ElapsedMilliseconds-wait.ElapsedMilliseconds} ms, alerts {alerts.Count}");
                    done=true;break;
                }
                if(ms<1000) {
                    if(alerts.Count!=0||History.Read(path).Events.Count!=count)throw new Exception("False positive");
                } else if(!done||alerts.Count!=1)throw new Exception("Stall, notification or final write missing");
                if(trayMode) {
                    if(window.IsVisible)throw new Exception("Alert restored the dashboard unexpectedly");
                    window.Restore();
                    if(!window.Week.Text.StartsWith("2 stalls"))throw new Exception("Missing tray incident after restore");
                }
                await Task.Delay(1600);
            }
            await Task.Delay(10500);
            if(window.CurrentAlert!=null)throw new Exception("Stale notification");
            foreach(var incident in History.Read(path).Events) {
                var replay=incident.Replay??throw new Exception("Missing replay on reload");
                if(replay.Samples.Count(f=>f.At>replay.Last)!=10)throw new Exception("Recovery tail missing");
                if(replay.Samples.Count(f=>f.At>=replay.First&&f.At<=replay.Last&&f.State==Response.Timeout)<2)
                    throw new Exception("Missing actual missed checks");
            }
            Console.WriteLine("Both live replays persisted with ten follow-up samples.");
            window.Close();
        };
        app.Run(window);
        if(History.Read(path).Events.Count!=2)throw new Exception("Incorrect persisted event count");
        var store=new BlackBoxStore(folder,Hardware.Boot);store.Pending.GetAwaiter().GetResult();
        if(store.Reports.Length!=2||store.Reports.Any(x=>x.Kind!=BoxKind.Stall||x.Recovered==null||
           !History.Read(path).Events.Any(i=>i.Replay?.First==x.At)))throw new Exception("Black Box live replay association");
        store.Clear();
        File.Delete(path);Directory.Delete(folder);
        Console.WriteLine("Isolated end-to-end probe passed.");
    }
}
