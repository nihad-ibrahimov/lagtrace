using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
namespace LagTrace;

internal static class DriverScan {
    [DllImport("kernel32")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
    public static async Task<DriverReport> Start(CancellationToken token,Action started,bool elevate=true) {
        string name="LagTrace-Dpc-"+Guid.NewGuid().ToString("N");
        using var user=WindowsIdentity.GetCurrent();
        var security=new PipeSecurity();
        security.SetAccessRuleProtection(true,false);
        security.AddAccessRule(new PipeAccessRule(user.User!,PipeAccessRights.ReadWrite,System.Security.AccessControl.AccessControlType.Allow));
        using var pipe=NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,4096,4096,security);
        using var worker=await Task.Run(()=>Process.Start(new ProcessStartInfo(Environment.ProcessPath!,
            $"--driver-scan {name} {Environment.ProcessId}") {
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=true,Verb=elevate?"runas":"open",
            WindowStyle=ProcessWindowStyle.Hidden
        }),token)??throw new IOException();
        using var guard=CancellationTokenSource.CreateLinkedTokenSource(token);
        guard.CancelAfter(TimeSpan.FromSeconds(18));
        await pipe.WaitForConnectionAsync(guard.Token);
        if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid)||pid!=worker.Id)throw new UnauthorizedAccessException();
        started();
        guard.CancelAfter(TimeSpan.FromSeconds(DriverTiming.Seconds+15));
        using var input=new StreamReader(pipe);
        var line=await input.ReadLineAsync(guard.Token);
        return line!=null&&line.Length<=131072?JsonSerializer.Deserialize<DriverReport>(line)??throw new IOException():throw new IOException();
    }
    // The elevated worker only accepts its own parent. No filenames, options or
    // addresses cross the pipe. EOF cancels the short capture on app exit.
    public static async Task Serve(string name,string parent) {
        const string prefix="LagTrace-Dpc-";
        if(!name.StartsWith(prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name[prefix.Length..],"N",out _)||
            !int.TryParse(parent,out int id)||id<=0)return;
        try {
            using var host=Process.GetProcessById(id);
            using var self=Process.GetCurrentProcess();
            if(host.SessionId!=self.SessionId||!string.Equals(host.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return;
            using var pipe=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
            await pipe.ConnectAsync(5000);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint pid)||pid!=id)return;
            using var token=new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var closed=pipe.ReadAsync(new byte[1],token.Token).AsTask();
            var task=Task.Run(()=>DriverTiming.Measure(token.Token));
            if(await Task.WhenAny(task,closed)==closed)token.Cancel();
            var report=await task;
            using var writer=new StreamWriter(pipe){AutoFlush=true};
            await writer.WriteLineAsync(JsonSerializer.Serialize(report));
            token.Cancel();
        }catch(Exception){Environment.ExitCode=1;}
    }
}
