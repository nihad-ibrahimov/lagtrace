using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace LagTrace;

internal readonly partial record struct CpuHeat {
    public ThermalSample Apply(ThermalSample sample)=>sample with {
        CpuC=Package??sample.CpuC,CoreMax=Hottest??sample.CoreMax,
        DirectPackage=Package!=null,DirectCore=Hottest!=null
    };
}

// The UI never runs elevated. The only supported request is a CPU temperature sample.
// No filenames, sensor identifiers or hardware commands can be supplied by clients.
internal interface ICpuReader : IDisposable {
    Task<CpuHeat> Read(CancellationToken token);
}

internal sealed class CpuReader : ICpuReader {
    const string Prefix="LagTrace-Cpu-";
    [DllImport("kernel32")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
    readonly PipeStream pipe;
    internal CpuReader(PipeStream endpoint)=>pipe=endpoint;
    public static bool Installed {
        get {
            try {
                using var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO");
                return key!=null;
            }catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.Security.SecurityException){return false;}
        }
    }
    public static async Task<CpuReader> Start(CancellationToken token,bool elevate=true) {
        string name=Prefix+Guid.NewGuid().ToString("N");
        using var user=WindowsIdentity.GetCurrent();
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(user.User!,PipeAccessRights.ReadWrite,System.Security.AccessControl.AccessControlType.Allow));
        var endpoint=NamedPipeServerStreamAcl.Create(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,512,512,acl);
        try {
            using var worker=await Task.Run(()=>Process.Start(new ProcessStartInfo(Environment.ProcessPath!,
                $"--cpu-temperatures {name} {Environment.ProcessId}"){
                UseShellExecute=true,Verb=elevate?"runas":"open",WorkingDirectory=Environment.SystemDirectory,
                WindowStyle=ProcessWindowStyle.Hidden
            }),token)??throw new IOException();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            await endpoint.WaitForConnectionAsync(timeout.Token);
            if(!GetNamedPipeClientProcessId(endpoint.SafePipeHandle,out uint pid)||pid!=worker.Id)throw new UnauthorizedAccessException();
            return new(endpoint);
        }catch{endpoint.Dispose();throw;}
    }
    public async Task<CpuHeat> Read(CancellationToken token) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        await pipe.WriteAsync(new byte[]{1},timeout.Token);
        var frame=new byte[4];
        await pipe.ReadExactlyAsync(frame,timeout.Token);
        return CpuHeat.Decode(frame);
    }
    public void Dispose()=>pipe.Dispose();

    public static async Task Serve(string name,string parent) {
        if(!name.StartsWith(Prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name[Prefix.Length..],"N",out _)||
            !int.TryParse(parent,out int id)||id<=0)return;
        try {
            using var owner=Process.GetProcessById(id);
            using var self=Process.GetCurrentProcess();
            if(owner.SessionId!=self.SessionId||!string.Equals(owner.MainModule?.FileName,Environment.ProcessPath,StringComparison.OrdinalIgnoreCase))return;
            using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous);
            await client.ConnectAsync(5000);
            if(!GetNamedPipeServerProcessId(client.SafePipeHandle,out uint pid)||pid!=id)return;
            await CpuProtocol.Respond(client,CancellationToken.None,75);
        }catch(OperationCanceledException){}catch(Exception){Environment.ExitCode=1;}
    }
}
