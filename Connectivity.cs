using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
namespace LagTrace;

public record LocalNetwork(bool Connected,int? Wifi,double? Down,double? Up,Dictionary<string,int> Owners);
public record PathProbe(int Success,double? Ping,double? Dns);
public static class Connectivity {
    [DllImport("iphlpapi")]static extern uint GetExtendedTcpTable(nint data,ref int size,bool sort,int family,int kind,uint reserved);
    [DllImport("wlanapi")]static extern uint WlanOpenHandle(uint version,nint reserved,out uint negotiated,out nint client);
    [DllImport("wlanapi")]static extern uint WlanCloseHandle(nint client,nint reserved);
    [DllImport("wlanapi")]static extern uint WlanEnumInterfaces(nint client,nint reserved,out nint list);
    [DllImport("wlanapi")]static extern uint WlanQueryInterface(nint client,ref Guid guid,int op,nint reserved,out uint size,out nint data,nint type);
    [DllImport("wlanapi")]static extern void WlanFreeMemory(nint buffer);
    static int? Wifi() {
        try {
            if(WlanOpenHandle(2,0,out _,out var handle)!=0)return null;
            try {
                if(WlanEnumInterfaces(handle,0,out var list)!=0)return null;
                try {
                    // WLAN_INTERFACE_INFO entries contain a GUID, 256 WCHARs and state.
                    for(int i=0;i<Math.Min(32,Marshal.ReadInt32(list));i++) {
                        nint entry=list+8+i*532;
                        if(Marshal.ReadInt32(entry,528)!=1)continue;
                        var guid=Marshal.PtrToStructure<Guid>(entry);
                        if(WlanQueryInterface(handle,ref guid,7,0,out var size,out var data,0)!=0)continue;
                        try {
                            // WLAN_CONNECTION_ATTRIBUTES. Read only wlanSignalQuality.
                            if(size>=580&&Marshal.ReadInt32(data,576) is int v&&v is >=0 and <=100)return v;
                        } finally{WlanFreeMemory(data);}
                    }
                } finally{WlanFreeMemory(list);}
            } finally{WlanCloseHandle(handle,0);}
        } catch(DllNotFoundException){}
        return null;
    }
    static Dictionary<string,int> Owners() {
        Dictionary<int,int> counts=new();
        foreach(int af in new[]{2,23}) {
            int size=0;
            GetExtendedTcpTable(0,ref size,false,af,5,0);
            if(size is <4 or >8388608)continue;
            var data=Marshal.AllocHGlobal(size);
            try {
                if(GetExtendedTcpTable(data,ref size,false,af,5,0)!=0)continue;
                int stride=af==2?24:56;
                int n=Math.Min((size-4)/stride,Marshal.ReadInt32(data));
                for(int i=0;i<n;i++) {
                    nint ptr=data+4+i*stride;
                    if(Marshal.ReadInt32(ptr,af==2?0:48)!=5)continue;
                    int pid=Marshal.ReadInt32(ptr,stride-4);
                    counts[pid]=counts.GetValueOrDefault(pid)+1;
                }
            } finally {Marshal.FreeHGlobal(data);}
        }
        var apps=new Dictionary<string,int>();
        foreach(var (pid,n) in counts) {
            try {
                using var process=Process.GetProcessById(pid);
                string name=process.ProcessName;
                apps[name]=apps.GetValueOrDefault(name)+n;
            } catch(Exception e) when(e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){}
        }
        return apps;
    }
    public static LocalNetwork Local() {
        try {
            var active=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up&&
                n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211).ToArray();
            if(active.Length==0)return new(false,null,null,null,new());
            var wifi=active.Any(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)?Wifi():null;
            (long rx,long tx) Bytes(){
                var stats=active.Select(x=>x.GetIPStatistics()).ToArray();
                return (stats.Sum(x=>x.BytesReceived),stats.Sum(x=>x.BytesSent));
            }
            var start=Bytes();var timer=Stopwatch.StartNew();
            var owners=Owners();Thread.Sleep(850);
            var end=Bytes();double scale=8e-6/timer.Elapsed.TotalSeconds;
            return new(true,wifi,Math.Max(0,end.rx-start.rx)*scale,Math.Max(0,end.tx-start.tx)*scale,owners);
        } catch(NetworkInformationException){return new(false,null,null,null,new());}
    }
    public static async Task<PathProbe> Online(bool loopback=false) {
        var timer=Stopwatch.StartNew();
        double? dns=null;
        try {
            await Dns.GetHostAddressesAsync(loopback?"localhost":"example.com").WaitAsync(TimeSpan.FromSeconds(3));
            dns=timer.Elapsed.TotalMilliseconds;
        } catch(Exception e) when(e is SocketException or TimeoutException){}
        var rtts=new List<long>();
        using var ping=new Ping();
        for(int i=0;i<5;i++){
            try {
                var response=await ping.SendPingAsync(loopback?IPAddress.Loopback:IPAddress.Parse("1.1.1.1"),850);
                if(response.Status==IPStatus.Success)rtts.Add(response.RoundtripTime);
            } catch(PingException){}
            if(i<4)await Task.Delay(150);
        }
        return new(rtts.Count,rtts.Count>0?rtts.Average():null,dns);
    }
    public static string Explain(PathProbe p)=>p.Success==0?"No ping replies. ICMP may be blocked.":p.Success<5?
        "Some pings went unanswered. Retest before inferring packet loss.":p.Ping>120?"High round-trip time on this path.":
        p.Dns==null?"Ping succeeded but DNS lookup failed.":p.Dns>500?"DNS lookup was slow.":"No clear delay in this short sample.";
}
