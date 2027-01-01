using System.Text;

namespace LagTrace;

// NVML only defines GPU die temperature. These optional NVAPI channels follow
// the NVIDIA sensor layout used by LibreHardwareMonitor 0.9.6. Reject unknown layouts.
internal sealed class NvidiaThermals : IDisposable {
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("nvapi64.dll",EntryPoint="nvapi_QueryInterface",CallingConvention=CallingConvention.Cdecl)]
    static extern nint Query(uint id);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Status();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Cards([Out] nint[] devices,out int count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Name(nint device,[Out] byte[] text);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Channels(nint device,[In,Out] int[] data);
    static T? Function<T>(uint id) where T:Delegate=>Query(id) is var ptr&&ptr!=0?Marshal.GetDelegateForFunctionPointer<T>(ptr):null;
    readonly int[] buffer=new int[2+8+32];
    Status? unload;
    Channels? channels;
    nint device;
    int failures;

    internal static bool Supported(string? name)=>name!=null&&System.Text.RegularExpressions.Regex.IsMatch(
        name,@"^(?:nvidia )?geforce rtx (?:20|30|40)[0-9]{2}(?:\b|ti\b)",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    static string Model(string name)=>name.ToLowerInvariant().Replace("nvidia ","").Trim();

    public NvidiaThermals(string? model) {
        if(!Supported(model))return;
        try {
            var done=Function<Status>(0xd22bdd7e);
            var enumerate=Function<Cards>(0xe5ac921f);
            var name=Function<Name>(0xceee8e9f);
            var read=Function<Channels>(0x65fe3aad);
            if(done==null||enumerate==null||name==null||read==null||Function<Status>(0x0150e828)?.Invoke()!=0)return;
            unload=done;
            var cards=new nint[64];
            if(enumerate(cards,out int count)!=0||count is <1 or >64)return;
            var text=new byte[64];
            for(int i=0;i<count;i++) {
                Array.Clear(text);
                if(name(cards[i],text)!=0||Model(Encoding.ASCII.GetString(text).TrimEnd('\0'))!=Model(model!))continue;
                if(device!=0){device=0;return;}
                device=cards[i];
            }
            if(device!=0)channels=read;
        }catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException){}
    }
    internal static (double Die,double Hot)? Pair(int die,int hot,double? reference) {
        double core=die/256d,peak=hot/256d;
        if(core is <=0 or >150||peak<core||peak>150||reference is double r&&Math.Abs(core-r)>8)return null;
        return (Math.Round(core,1),Math.Round(peak,1));
    }
    public ThermalSample Read(ThermalSample s) {
        if(channels==null||failures>=3)return s;
        Array.Clear(buffer);
        buffer[0]=(2<<16)|buffer.Length*sizeof(int);
        buffer[1]=3; // die + hotspot, never memory junction
        if(channels(device,buffer)!=0||Pair(buffer[10],buffer[11],s.GpuC) is not {} pair) {
            failures++;
            return s;
        }
        failures=0;
        return s with {GpuC=pair.Die,GpuHot=pair.Hot,NativeHot=true};
    }
    public void Dispose() {
        channels=null;
        unload?.Invoke();unload=null;
    }
}
