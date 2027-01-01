using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.ServiceProcess;
using LagTrace;

// Only the SCM command line has the owner SID. Ignore all StartService arguments.
if(System.Diagnostics.Process.GetCurrentProcess().SessionId!=0||args.Length!=1||!CpuProtocol.UserSid(args[0]))return;
using var service=new TemperatureService(new SecurityIdentifier(args[0]));
ServiceBase.Run(service);

sealed class TemperatureService:ServiceBase {
    readonly SecurityIdentifier owner;
    readonly CancellationTokenSource shutdown=new();
    Task? loop;
    public TemperatureService(SecurityIdentifier owner) {
        this.owner=owner;
        ServiceName=CpuProtocol.Service;
        AutoLog=false;
    }
    protected override void OnStart(string[] args) {
        loop=Task.Run(Serve);
        _=loop.ContinueWith(t=>{if(!shutdown.IsCancellationRequested)Stop();},TaskScheduler.Default);
    }
    protected override void OnStop() {
        shutdown.Cancel();
        loop?.Wait(TimeSpan.FromSeconds(4));
    }
    async Task Serve() {
        try {
            var acl=new PipeSecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(owner,PipeAccessRights.ReadWrite,AccessControlType.Allow));
            using var server=NamedPipeServerStreamAcl.Create(CpuProtocol.Pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous|PipeOptions.FirstPipeInstance,512,512,acl);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(shutdown.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            await server.WaitForConnectionAsync(deadline.Token);
            await CpuProtocol.Respond(server,shutdown.Token,15);
        }catch(OperationCanceledException){}catch(IOException){}catch(Exception){ExitCode=1;}
    }
}
