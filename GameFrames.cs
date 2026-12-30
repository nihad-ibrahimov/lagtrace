using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace LagTrace;

// The optional elevated process accepts only a recognized game PID and creation time in this Windows session.
// No paths, shell commands, other process names or arbitrary PresentMon arguments cross this pipe.
internal sealed class GameFrames : IDisposable {
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
    readonly NamedPipeServerStream pipe;
    readonly StreamReader input;
    readonly StreamWriter output;
    readonly Process child;
    GameFrames(NamedPipeServerStream server,Process process) {
        pipe=server;child=process;input=new(pipe);output=new(pipe){AutoFlush=true};
    }
    public static bool HasTraceAccess {
        get {
            using var identity=WindowsIdentity.GetCurrent();
            var p=new WindowsPrincipal(identity);
            return p.IsInRole(WindowsBuiltInRole.Administrator)||p.IsInRole(new SecurityIdentifier("S-1-5-32-559"));
        }
    }
    // Resolve the process independently. The caller cannot supply an executable,
    // path or command line, and a recycled process ID cannot match the start time.
    static bool Matches(int pid,long born) {
        try {
            var candidate=GameDetector.Inspect(pid,GameRules.Load(GameRules.UserFile));
            return candidate!=null&&candidate.Born==born;
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException){return false;}
    }
    public bool Ready=>pipe.IsConnected&&!child.HasExited;
    public static async Task<GameFrames> Open(bool elevate=true) {
        if(elevate)GameCapture.Prepare();
        var name="LagTrace-"+Guid.NewGuid().ToString("N");
        // Limit the pipe to this account across UAC integrity levels. Also verify both process IDs.
        using var user=WindowsIdentity.GetCurrent();
        var security=new PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new PipeAccessRule(user.User!,PipeAccessRights.ReadWrite,System.Security.AccessControl.AccessControlType.Allow));
        var server=NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,4096,65536,security);
        Process? process=null;
        try {
            process=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,$"--game-fps {name} {Environment.ProcessId}") {
                UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,Verb=elevate?"runas":"open",WorkingDirectory=Environment.SystemDirectory
            })??throw new InvalidOperationException();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await server.WaitForConnectionAsync(timeout.Token);
            if(!GetNamedPipeClientProcessId(server.SafePipeHandle,out uint pid)||pid!=process.Id)
                throw new UnauthorizedAccessException();
            return new(server,process);
        }catch{server.Dispose();process?.Dispose();throw;}
    }
    public async Task<string> Capture(GameTarget target,GameData data,CancellationToken token) {
        try {
            var csv=new PresentCsv();
            await output.WriteLineAsync(FormattableString.Invariant($"{target.Pid} {target.Born}"));
            using var deadline=new CancellationTokenSource();
            using var stop=token.Register(()=>deadline.CancelAfter(TimeSpan.FromSeconds(4)));
            var read=input.ReadLineAsync(deadline.Token).AsTask();
            var cancel=Task.Delay(Timeout.Infinite,token);
            bool stopped=false;
            while(true) {
                if(!stopped&&await Task.WhenAny(read,cancel)==cancel) {
                    await output.WriteLineAsync("stop");stopped=true;
                }
                string? line=await read;
                if(line==null)throw new IOException();
                if(line.StartsWith("end ",StringComparison.Ordinal))return line[4..];
                csv.Read(line,data,true);
                read=input.ReadLineAsync(deadline.Token).AsTask();
            }
        }catch(Exception e) when(e is IOException or InvalidDataException or ObjectDisposedException or OperationCanceledException or InvalidOperationException) {
            pipe.Dispose();
            return "FPS helper disconnected. Other measurements continued.";
        }
    }
    public void Dispose(){pipe.Dispose();child.Dispose();}
    public static async Task Serve(string name,string parent) {
        if(!name.StartsWith("LagTrace-",StringComparison.Ordinal)||!Guid.TryParseExact(name[9..],"N",out _)||
            !int.TryParse(parent,out int id))return;
        try {
            using var host=Process.GetProcessById(id);
            using var self=Process.GetCurrentProcess();
            if(host.SessionId!=self.SessionId||!string.Equals(host.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return;
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
            await client.ConnectAsync(5000);
            if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out uint owner)||owner!=id)return;
            using var reader=new StreamReader(client);
            using var writer=new StreamWriter(client){AutoFlush=true};
            Task<string?> next=reader.ReadLineAsync();
            while(await next is {} command) {
                next=reader.ReadLineAsync();
                if(command=="stop")continue;
                var parts=command.Split(' ');
                if(parts.Length!=2||!int.TryParse(parts[0],out int pid)||!long.TryParse(parts[1],out long born)||!Matches(pid,born)) {
                    await writer.WriteLineAsync("end Selected game was not running or recognized.");
                    continue;
                }
                using var stop=new CancellationTokenSource();
                var capture=GameCapture.Trace(pid,null,stop.Token,writer);
                if(await Task.WhenAny((Task)next,capture)==next)stop.Cancel();
                var notice=await capture;
                await writer.WriteLineAsync("end "+notice);
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception){}
    }
}
