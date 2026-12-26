using LagTrace;
internal static class Footprint {
    [DllImport("kernel32")]static extern bool K32GetProcessMemoryInfo(nint handle,[Out] ulong[] values,uint size);
    public static void Run(bool software) {
        var ui=new Thread(()=>{
            if(software)RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            var app=new Application();
            var dir=Directory.CreateTempSubdirectory("LagTrace-Memory-");
            var file=Path.Combine(dir.FullName,"history.json");
            var w=new MainWindow(file){ShowActivated=false,ShowInTaskbar=false,Left=-5000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual};
            void Log(string label) {
                var p=Process.GetCurrentProcess();
                ulong[] values=new ulong[12];
                K32GetProcessMemoryInfo(p.Handle,values,96);
                Console.WriteLine($"Software {software} {label}   working {p.WorkingSet64/1048576d:0.0}   private {values[10]/1048576d:0.0}   commit {p.PrivateMemorySize64/1048576d:0.0}   managed {GC.GetTotalMemory(false)/1048576d:0.0}");
            }
            app.Startup+=async (_,_)=>{
                await Task.Delay(3200);Log("visible");
                w.Tray.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(4600);Log("hidden");
                w.Close();
            };
            app.Run(w);
            File.Delete(file);dir.Delete();
        });
        ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();
    }
}
