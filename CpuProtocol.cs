using System.Diagnostics;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
namespace LagTrace;

internal static class CpuProtocol {
    internal const string Service="LagTraceCpu";
    internal const string Pipe="LagTrace-Cpu-Read-v1";
    internal static bool UserSid(string? value) {
        if(string.IsNullOrEmpty(value)||value.Length>184)return false;
        try {
            var sid=new SecurityIdentifier(value);
            return sid.Value==value&&(sid.IsAccountSid()||sid.Value.StartsWith("S-1-12-1-",StringComparison.Ordinal));
        }catch(ArgumentException){return false;}
    }

    // Single, fixed operation. Only a four-byte temperature pair crosses the pipe.
    internal static async Task Respond(Stream pipe,CancellationToken token,int idleSeconds,Func<CpuHeat>? sample=null) {
        Computer? computer=null;
        try {
            var request=new byte[1];
            long last=0;
            while(!token.IsCancellationRequested) {
                using var idle=CancellationTokenSource.CreateLinkedTokenSource(token);
                idle.CancelAfter(TimeSpan.FromSeconds(idleSeconds));
                if(await pipe.ReadAsync(request,idle.Token)!=1||request[0]!=1)break;
                if(last!=0&&Stopwatch.GetElapsedTime(last).TotalMilliseconds<500)break;
                last=Stopwatch.GetTimestamp();
                CpuHeat heat=default;
                if(sample!=null)heat=sample();
                else {
                    if(computer==null) {
                        computer=new Computer{IsCpuEnabled=true};
                        computer.Open();
                    }
                    var cpu=computer.Hardware.FirstOrDefault(h=>h.HardwareType==HardwareType.Cpu);
                    if(cpu!=null) {
                        cpu.Update();
                        heat=CpuHeat.Select(cpu.Sensors.Where(s=>s.SensorType==SensorType.Temperature).Select(s=>(s.Name,(double?)s.Value)));
                    }
                }
                await pipe.WriteAsync(heat.Encode(),idle.Token);
            }
        }finally{computer?.Close();}
    }
}
