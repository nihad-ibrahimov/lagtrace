using LagTrace;
using System.Windows.Controls.Primitives;

internal static partial class GameAutoChecks {
    // Only --cpu-ui exercises the installed reader. No elevation or driver setup here.
    internal static void ThermalUi(string mode) {
        Exception? failure=null;
        var thread=new Thread(()=>{
            try { RunThermalWindow(mode); }
            catch(Exception e) { failure=e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if(failure!=null) {
            Console.Error.WriteLine($"{mode} failed: {failure}");
            Environment.ExitCode=1;
        }
    }

    static void RunThermalWindow(string mode) {
        bool cpu=mode=="--cpu-ui",sim=mode=="--radeon-sim";
        static bool ServiceActive() {
            var processes=Process.GetProcessesByName("LagTraceCpu");
            foreach(var process in processes)process.Dispose();
            return processes.Length!=0;
        }
        if(cpu)Check(CpuReader.Installed&&CpuService.Installed&&!ServiceActive(),
            "Requires PawnIO and an idle LagTrace CPU service for this account.");
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var folder=Directory.CreateTempSubdirectory("LagTraceThermal");
        int phase=0;
        ThermalSensors? sensors=null;
        ThermalSample? last=null;
        ThermalSample Probe(int sec) {
            var sample=sim?Volatile.Read(ref phase) switch {
                0=>DirectChecks.RxSample(sec),
                1=>DirectChecks.RxSample(sec,71,null),
                2=>DirectChecks.RxSample(sec,72,55),
                _=>DirectChecks.RxSample(sec,69,83)
            }:(sensors??=new ThermalSensors()).Read(sec,false);
            Volatile.Write(ref last,sample);
            return sample;
        }
        var w=new MainWindow(Path.Combine(folder.FullName,"history.json")){
            SensorProbe=Probe,SimulateLimitedAccess=!cpu,ShowActivated=false,
            Opacity=0,HiddenTestPopup=true,ShowInTaskbar=false
        };
        void Click(Button b){b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));w.UpdateLayout();}
        string[] Labels()=>Children<TextBlock>(w.Other).Select(t=>t.Text).ToArray();
        string Field(string name,int offset=0) {
            var labels=Labels();
            int i=Array.IndexOf(labels,name);
            if(offset>0&&i>=0)i=Array.IndexOf(labels,name,i+1);
            return i<0||i+1>=labels.Length?"":labels[i+1];
        }
        async Task Until(Func<bool> condition,string why,int timeout=13000) {
            await WaitUntil(()=>{w.UpdateLayout();return condition();},timeout);
            Check(condition(),why+" | "+string.Join(" / ",Labels().Take(38)));
        }
        Exception? failure=null;
        app.Startup+=async (_,_)=>{
            try {
                w.Show();w.UpdateLayout();Click(w.Thermal);
                if(cpu) {
                    for(int pass=1;pass<=2;pass++) {
                        await Until(()=>Labels().Contains("CPU automatic  ·  On demand")&&
                            Field("Current temp").EndsWith(" °C")&&Field("Hottest core").EndsWith(" °C"),
                            "No automatic temperatures");
                        Check(ServiceActive()&&Volatile.Read(ref last) is {SharedLive:false,CpuC:null,CoreMax:null},
                            "Expected direct CPU service, no shared temperatures");
                        Console.WriteLine($"Open {pass}: package {Field("Current temp")}, hottest {Field("Hottest core")}");
                        Snap(w,"cpu-live-"+pass);
                        Click(w.Home);
                        await Until(()=>!ServiceActive(),"CPU service remained active",17000);
                        if(pass==1)Click(w.Thermal);
                    }
                } else if(sim) {
                    foreach(var (step,edge,hot,gap) in new[]{(0,"65 °C","82 °C","17 °C"),
                            (1,"71 °C","—","—"),(2,"72 °C","—","—"),(3,"69 °C","83 °C","14 °C")}) {
                        Volatile.Write(ref phase,step);
                        await Until(()=>Labels().Contains("GPU · Radeon")&&Field("Current temp",1)==edge&&
                            Field("Hot spot")==hot&&Field("Hot spot Δ")==gap,"Radeon UI, step "+step);
                        Console.WriteLine($"Simulated Radeon: {edge}, {hot}, {gap}");
                        Snap(w,"radeon-sim-"+step);
                    }
                } else {
                    await Until(()=>Volatile.Read(ref last)!=null,"Sensor probe did not start");
                    if(Volatile.Read(ref last) is not {Radeon:true}) {
                        Console.Error.WriteLine("No direct Radeon adapter selected. Physical Radeon check unavailable.");
                        Environment.ExitCode=2;
                        return;
                    }
                    for(int i=0;i<3;i++) {
                        var before=Volatile.Read(ref last);
                        await Until(()=>Volatile.Read(ref last) is {} sample&&
                            !ReferenceEquals(before,sample)&&sample is {Radeon:true,NativeHot:true,SharedLive:false,Spread:not null}&&
                            Labels().Contains("GPU · Radeon")&&Field("Current temp",1)==$"{sample.GpuC:0.#} °C"&&
                            Field("Hot spot")==$"{sample.GpuHot:0.#} °C"&&Field("Hot spot Δ")==$"{sample.Spread:0.#} °C",
                            "A physical Radeon with direct core and junction readings is required");
                        Console.WriteLine($"Radeon: {Field("Current temp",1)}, {Field("Hot spot")}, {Field("Hot spot Δ")}");
                    }
                    Snap(w,"radeon-live");
                }
            } catch(Exception e){failure=e;}
            finally {w.Close();app.Shutdown();}
        };
        app.Run();
        sensors?.Dispose();
        folder.Delete(true);
        if(failure!=null)throw failure;
        if(Environment.ExitCode==0)Console.WriteLine(mode+" passed.");
    }
}
