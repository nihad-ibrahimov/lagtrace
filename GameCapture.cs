using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace LagTrace;

internal sealed class PresentCsv {
    int time=-1,ms=-1,pid=-1,chain=-1,qpc=-1;
    double? first;
    static bool Number(string[] row,int index,out double value) {
        value=0;
        return index>=0&&index<row.Length&&double.TryParse(row[index],NumberStyles.Float,
            CultureInfo.InvariantCulture,out value)&&double.IsFinite(value);
    }
    public void Read(string line,GameData data,bool live=false) {
        if(line.Length>16384)throw new InvalidDataException("Invalid CSV line.");
        var row=line.Split(',');
        for(int i=0;i<row.Length;i++)row[i]=row[i].Trim().Trim('"');
        if(ms<0) {
            int Find(params string[] names)=>Array.FindIndex(row,x=>names.Contains(x,StringComparer.OrdinalIgnoreCase));
            ms=Find("msBetweenPresents","FrameTime","MsBetweenAppStart");
            time=Find("TimeInSeconds","CPUStartTime","CPUStartTimeInSeconds");
            qpc=Find("QPCTime");pid=Find("ProcessID");chain=Find("SwapChainAddress");
            if(ms<0||(live?qpc:time)<0)throw new InvalidDataException("Choose a PresentMon CSV with a relative time in seconds and frame durations in ms.");
            return;
        }
        if(!Number(row,live?qpc:time,out double stamp)||!Number(row,ms,out double duration)||stamp<0)return;
        first??=stamp;
        double seconds=live?(stamp-data.Started)/Stopwatch.Frequency:stamp-first.Value;
        string Field(int i)=>i>=0&&i<row.Length?row[i]:"";
        data.Add(Field(pid)+"/"+Field(chain),seconds,duration);
    }
    public static GameData Import(string file) {
        using var input=new StreamReader(file);
        if(input.BaseStream.Length>128*1024*1024)throw new InvalidDataException("Choose a CSV smaller than 128 MB.");
        var csv=new PresentCsv();
        var data=new GameData();
        while(input.ReadLine() is {} line)if(!string.IsNullOrWhiteSpace(line))csv.Read(line,data);
        if(data.Report().Frames==0)throw new InvalidDataException("No usable frames in this capture.");
        return data;
    }
}
internal static class GameProbe {
    static readonly IPAddress Target=IPAddress.Parse("1.1.1.1");
    [DllImport("iphlpapi.dll")]
    static extern uint GetBestInterface(uint destination,out uint index);
    static IPAddress? Gateway() {
        try {
            if(GetBestInterface(BitConverter.ToUInt32(Target.GetAddressBytes()),out uint index)!=0)return null;
            foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()) {
                if(adapter.OperationalStatus!=OperationalStatus.Up||!adapter.Supports(NetworkInterfaceComponent.IPv4))continue;
                var props=adapter.GetIPProperties();
                if(props.GetIPv4Properties()?.Index==index)
                    return props.GatewayAddresses.Select(g=>g.Address).FirstOrDefault(ip=>ip.AddressFamily==AddressFamily.InterNetwork&&
                        !ip.Equals(IPAddress.Any)&&!ip.Equals(Target)&&!IPAddress.IsLoopback(ip));
            }
        }catch(NetworkInformationException){}
        return null;
    }
    internal static async Task<double> Echo(IPAddress address,CancellationToken token) {
        try {
            using var ping=new Ping();
            var result=await ping.SendPingAsync(address,TimeSpan.FromMilliseconds(800),cancellationToken:token).ConfigureAwait(false);
            return result.Status switch { IPStatus.Success=>result.RoundtripTime,IPStatus.TimedOut=>-1,_=>-2 };
        }catch(Exception ex) when(ex is PingException or SocketException or InvalidOperationException){return -2;}
    }
    public static async Task Monitor(GameData data,CancellationToken token,int? seconds=null,IProgress<int>? progress=null) {
        var gateway=Gateway();
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(1));
        do {
            int time=data.Elapsed;
            if(time>=(seconds??data.Capacity)||token.IsCancellationRequested)break;
            var remote=Echo(Target,token);
            var local=gateway==null?null:Echo(gateway,token);
            await Task.WhenAll(remote,local??Task.FromResult(0d)).ConfigureAwait(false);
            data.Ping(time,local?.Result,remote.Result);
            progress?.Report(time+1);
        }while(await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
    }
}

internal static class GameCapture {
    const string Sha="809C339627136CB618B1C702A330045614D90BED42A9A4C74F0D817D8142845A";
    internal static bool Bundled=>typeof(GameCapture).Assembly.GetManifestResourceNames().Contains("LagTrace.PresentMon.exe");
    internal static string Prepare(bool extract=true) {
        var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LagTrace","PresentMon-2.6.1");
        if(!extract)return Path.Combine(path,"PresentMon.exe");
        Directory.CreateDirectory(path);
        foreach(string part in new[]{"LICENSE.txt","THIRD_PARTY.txt","exe"}) {
            string file=Path.Combine(path,part=="exe"?"PresentMon.exe":part);
            if(File.Exists(file))continue;
            using var source=typeof(GameCapture).Assembly.GetManifestResourceStream("LagTrace.PresentMon."+part)
                ??throw new InvalidDataException("PresentMon was not included. Import a CSV instead.");
            using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            source.CopyTo(output);
        }
        return Path.Combine(path,"PresentMon.exe");
    }
    static Process Launch(string file,string args)=>Process.Start(new ProcessStartInfo(file,args) {
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
        WorkingDirectory=Environment.SystemDirectory
    })??throw new InvalidOperationException();
    internal static async Task<string> Trace(int pid,GameData? data,CancellationToken token,TextWriter? forward=null) {
        try {
            if(!Bundled)return "This build supports CSV import only. Run prepare-presentmon.ps1 before building for live FPS.";
            string file=Prepare(forward==null);
            using var guard=File.OpenRead(file);
            if(Convert.ToHexString(SHA256.HashData(guard))!=Sha)return "PresentMon integrity check failed. Live FPS disabled.";
            string session="--session_name LagTrace_"+Guid.NewGuid().ToString("N");
            var csv=new PresentCsv();
            token.ThrowIfCancellationRequested();
            using var proc=Launch(file,$"{session} --process_id {pid} --output_stdout --no_console_stats --v1_metrics --qpc_time --no_track_input --no_track_gpu --no_track_display --terminate_on_proc_exit --timed {data?.Capacity??GameData.MatchLimit} --terminate_after_timed");
            var stderr=proc.StandardError.ReadToEndAsync();
            try {
                while(await proc.StandardOutput.ReadLineAsync(token).ConfigureAwait(false) is {} line) {
                    token.ThrowIfCancellationRequested();
                    if(string.IsNullOrWhiteSpace(line))continue;
                    if(forward!=null)await forward.WriteLineAsync(line).ConfigureAwait(false);
                    else csv.Read(line,data!,true);
                }
                await proc.WaitForExitAsync(token).ConfigureAwait(false);
                string error=await stderr.ConfigureAwait(false);
                if(proc.ExitCode==6||error.Contains("access denied",StringComparison.OrdinalIgnoreCase))
                    return "Windows denied frame tracing. Use an account with Performance Log Users access, or import a PresentMon CSV.";
                if(proc.ExitCode!=0)return $"PresentMon stopped (code {proc.ExitCode}). Check the selected process and tracing access.";
                return data!=null&&data.Report().Frames==0?"No frames captured. Check the game process.":"Frame capture finished.";
            }finally {
                if(!proc.HasExited) {
                    try {
                        using var stop=Launch(file,session+" --terminate_existing_session");
                        if(!stop.WaitForExit(1200))stop.Kill();
                    }finally {
                        if(!proc.WaitForExit(1000))proc.Kill();
                    }
                }
            }
        }catch(OperationCanceledException){return "";}
        catch(InvalidDataException e){return e.Message;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) {
            return "Cannot start frame recording. Check local file access or import a PresentMon CSV.";
        }
    }
}
internal sealed class GameRun {
    public GameData Data {get;}
    public GameTarget? Target {get;}
    public Guid SessionId {get;}=Guid.NewGuid();
    internal GameTarget? ObservedTarget {get;}
    public GameActivity? Activity {get;}
    public GameReport FinalReport(){var report=Data.Report() with {CaptureClock=TracksHardware?Data.Started:0};return Activity?.Attach(report)??report;}
    public bool PingEnabled {get;}
    public bool TracksHardware {get;}
    public bool IsMatch=>Target!=null;
    public DateTimeOffset Since {get;}=DateTimeOffset.Now;
    readonly CancellationTokenSource stop;
    public Task Finished {get;}
    public volatile string Notice="";
    public GameRun(int pid,bool ping,GameTarget? target=null,GameFrames? helper=null,bool frameAccess=true) {
        TracksHardware=pid>0;
        Target=target;PingEnabled=ping;
        ObservedTarget=target??GameDetector.ManualTarget(pid);
        bool match=target!=null;
        Data=new(match);
        if(pid>0&&GameCapture.Bundled&&(!match||frameAccess||helper!=null))Activity=new GameActivity(pid,Data.Started);
        stop=new(TimeSpan.FromSeconds(Data.Capacity));
        var token=stop.Token;
        Finished=Task.Run(async ()=>{
            async Task Frames() {
                if(pid==0)return;
                if(match) {
                    if(helper!=null)Notice=await helper.Capture(target!,Data,token);
                    else if(frameAccess)Notice=await GameCapture.Trace(pid,Data,token);
                    else Notice="FPS permission unavailable. CPU and any enabled ping measurements continue.";
                    return;
                }
                Notice=await GameCapture.Trace(pid,Data,token);
                if(!ping||Notice=="Frame capture finished.")stop.Cancel();
            }
            async Task Link() {
                if(!ping)return;
                try {await GameProbe.Monitor(Data,token);}
                catch(OperationCanceledException) when(token.IsCancellationRequested){}
            }
            async Task UntilExit() {
                if(!match)return;
                try {await Task.Delay(Timeout.Infinite,token);}
                catch(OperationCanceledException) when(token.IsCancellationRequested){}
            }
            try {await Task.WhenAll(Frames(),Link(),UntilExit());}
            catch(Exception){Notice="Recording interrupted. Check access to the selected process and network.";}
            finally {lock(stop) {disposed=true;stop.Dispose();}}
        });
    }
    bool disposed;
    public void Stop(){lock(stop)if(!disposed)stop.Cancel();}
}
