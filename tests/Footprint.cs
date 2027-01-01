using LagTrace;
internal static class Footprint {
    [DllImport("kernel32")]static extern bool K32GetProcessMemoryInfo(nint handle,[Out] ulong[] values,uint size);
    public static void Run(bool software) {
        var ui=new Thread(()=>{
            if(software)RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            var app=new Application();
            var dir=Directory.CreateTempSubdirectory("LagTrace-Memory-");
            var file=Path.Combine(dir.FullName,"history.json");
            var w=new MainWindow(file){DetectGame=()=>{GameDetector.Find(new(),null);return null;},ShowActivated=false,ShowInTaskbar=false,Left=-5000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual};
            void Log(string label) {
                var p=Process.GetCurrentProcess();
                ulong[] values=new ulong[12];
                K32GetProcessMemoryInfo(p.Handle,values,96);
                Console.WriteLine($"Software {software} {label}   working {p.WorkingSet64/1048576d:0.0}   private {values[10]/1048576d:0.0}   commit {p.PrivateMemorySize64/1048576d:0.0}   managed {GC.GetTotalMemory(false)/1048576d:0.0}");
            }
            app.Startup+=async (_,_)=>{
                File.WriteAllText(Path.Combine(dir.FullName,"game-mode.txt"),"games+ping+ask");
                w.SetupGames(true);
                await Task.Delay(3200);Log("visible");
                w.Tray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(4600);Log("hidden");
                using var measured=Process.GetCurrentProcess();
                var start=measured.TotalProcessorTime;var watch=Stopwatch.StartNew();
                await Task.Delay(30000);measured.Refresh();Log("tray after 30 s");
                Console.WriteLine($"Tray CPU (machine) {(measured.TotalProcessorTime-start).TotalSeconds*100/watch.Elapsed.TotalSeconds/Environment.ProcessorCount:F3}%");
                w.Close();
            };
            app.Run(w);
            File.Delete(file);dir.Delete(true);
        });
        ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();
    }
}
