using LagTrace;
using System.IO.Pipes;
using System.Security.Principal;

internal static class ServiceChecks {
    static void Expect(bool ok,string reason) {if(!ok)throw new Exception("CPU service: "+reason);}
    public static async Task Run() {
        using var identity=WindowsIdentity.GetCurrent();
        Expect(CpuProtocol.UserSid(identity.User?.Value),"current account SID");
        foreach(var bad in new[]{"","S-1-5-18","S-1-1-0","S-1-5-32-544","S-1-5-21-1-2-3-1001 extra","../cpu"})
            Expect(!CpuProtocol.UserSid(bad),"reject non-account: "+bad);
        Expect(CpuService.Configure("other","invalid")==2,"reject unknown setup request");
        string channel="LagTrace-Test-"+Guid.NewGuid().ToString("N");
        using var end=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var server=new NamedPipeServerStream(channel,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
        using var client=new NamedPipeClientStream(".",channel,PipeDirection.InOut,PipeOptions.Asynchronous);
        var wait=server.WaitForConnectionAsync(end.Token);
        await client.ConnectAsync(end.Token);await wait;
        int samples=0;
        var loop=CpuProtocol.Respond(server,end.Token,2,()=>{samples++;return new CpuHeat(67,70);});
        using var reader=new CpuReader(client);
        var heat=await reader.Read(end.Token);
        Expect(heat is {Package:67,Hottest:70},"bounded temperature frame");
        await client.WriteAsync(new byte[]{4},end.Token);
        await loop.WaitAsync(end.Token);
        Expect(samples==1,"unsupported request ignored");
        var idle=CpuProtocol.Respond(server,end.Token,1,()=>throw new Exception("unexpected sampling"));
        try{await idle;throw new Exception("no idle timeout");}catch(OperationCanceledException) when(!end.IsCancellationRequested){}
        Console.WriteLine("CPU service account, protocol, disconnect and idle checks passed.");
    }
    public static async Task Live() {
        Expect(CpuService.Installed,"not installed for current account");
        using var identity=WindowsIdentity.GetCurrent();
        Expect(!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator),"test must be unelevated");
        for(int round=1;round<=2;round++) {
            using(var reader=await CpuService.Connect(default)) {
                for(int sample=0;sample<3;sample++) {
                    if(sample!=0)await Task.Delay(2000);
                    var v=await reader.Read(default);
                    Console.WriteLine($"Session {round}: {v}");
                    Expect(v.Package!=null&&v.Hottest!=null,"package and hottest core required");
                }
            }
            for(int i=0;i<20&&System.Diagnostics.Process.GetProcessesByName("LagTraceCpu").Length!=0;i++)await Task.Delay(300);
            Expect(System.Diagnostics.Process.GetProcessesByName("LagTraceCpu").Length==0,"idle service still running");
        }
        Console.WriteLine("Two ordinary user sessions, six samples, two clean stops.");
    }
}
