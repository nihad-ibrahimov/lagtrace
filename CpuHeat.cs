namespace LagTrace;

internal readonly partial record struct CpuHeat(double? Package,double? Hottest) {
    internal static double? Valid(double? value)=>value is >0 and <=150?Math.Round(value.Value,1):null;
    public bool Any=>Package!=null||Hottest!=null;
    internal static CpuHeat Select(IEnumerable<(string Label,double? Value)> values) {
        double? package=null,core=null,max=null;
        bool hasCores=false;
        foreach(var (label,t) in values) {
            double? c=Valid(t);
            if(label is "CPU Package" or "Core (Tctl/Tdie)" or "CPU (Tctl/Tdie)" or "CPU Die (average)")package??=c;
            if(label=="Core Max")max=c;
            if(System.Text.RegularExpressions.Regex.IsMatch(label,@"^(?:(?:P-|E-|CPU )?Core)(?: #?[0-9]+)?$",System.Text.RegularExpressions.RegexOptions.CultureInvariant)) {
                hasCores=true;
                if(c!=null)core=Math.Max(core??0,c.Value);
            }
        }
        // Core Max may hold the last known value when all individual probes fail.
        return new(package,hasCores?core:max);
    }
    public byte[] Encode() {
        byte[] frame=new byte[4];
        BitConverter.TryWriteBytes(frame.AsSpan(),(ushort)Math.Round((Valid(Package)??0)*10));
        BitConverter.TryWriteBytes(frame.AsSpan(2),(ushort)Math.Round((Valid(Hottest)??0)*10));
        return frame;
    }
    public static CpuHeat Decode(ReadOnlySpan<byte> frame)=>frame.Length!=4?default:
        new(Valid(BitConverter.ToUInt16(frame)/10d),Valid(BitConverter.ToUInt16(frame[2..])/10d));
}
