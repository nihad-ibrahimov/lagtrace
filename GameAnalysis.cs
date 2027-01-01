using System.Globalization;
namespace LagTrace;

// All live timestamps use the same monotonic clock as PresentMon's QPCTime.
internal struct FrameBin {
    public double Peak,Total;
    public int Count,Hitches;
}
internal record GamePoint(int Second,double? Peak,double? Gateway,double? Internet,double? Cpu,int Hitches,bool PingSpike,bool GatewaySpike) {
    public double? Dpc {get;init;}
    public double? Interrupt {get;init;}
    public double? Memory {get;init;}
    public double? Disk {get;init;}
    public int Count {get;init;}
    public double TotalMs {get;init;}
    public double? Fps=>Count>0?1000d*Count/TotalMs:null;
}
internal record LinkStats(double? Median,double? Jitter,int Sent,int Lost,int Errors) {
    public double? Loss=>Sent>0 ? 100d*Lost/Sent : null;
    public static LinkStats Measure(double?[] values) {
        double? previous=null;
        int pairs=0;
        double sum=0;
        foreach(var v in values) {
            if(v>=0&&previous>=0){sum+=Math.Abs(v.Value-previous.Value);pairs++;}
            previous=v;
        }
        var times=values.Where(v=>v>=0).Select(v=>v!.Value).Order().ToArray();
        int missed=values.Count(v=>v==-1);
        return new(times.Length==0?null:(times[(times.Length-1)/2]+times[times.Length/2])/2,pairs==0?null:sum/pairs,
            times.Length+missed,missed,values.Count(v=>v==-2));
    }
    internal bool HasBaseline=>Median!=null&&Sent-Lost>=5;
    public bool Spike(double? ms)=>HasBaseline&&(ms==-1||ms>=Median+30);
}
internal record GameReport(GamePoint[] Points,int Frames,double? Fps,double? Low1,double? Low01,
    double Threshold,LinkStats Gateway,LinkStats Internet,string Summary,string Detail) {
    [System.Text.Json.Serialization.JsonIgnore] public long CaptureClock {get;init;}
    public string? Driver {get;init;}
    public string? Adapter {get;init;}
    public ThermalSample[] Thermals {get;init;}=[];
    public HitchActivity? Background {get;init;}
    public IEnumerable<string> Export() {
        yield return "Second,Frames,AverageFPS,PeakFrameMs,Hitches,CpuPercent,GatewayMs,InternetMs,GatewaySpike,InternetSpike,MemoryPercent,DiskBusyPercent,DpcPercent,InterruptPercent"+(Thermals.Length>0?ThermalSample.Columns:"");
        static string Cell(double? ms)=>ms switch {null=>"", -1=>"timeout", -2=>"error", _=>ms.Value.ToString("0.###",CultureInfo.InvariantCulture)};
        int i=0;
        foreach(var p in Points) {
            string extra=Thermals.Length==0?"":i<Thermals.Length&&Thermals[i].Second==p.Second?","+Thermals[i++].Csv(Cell):ThermalSample.Blanks;
            yield return string.Join(",",p.Second,p.Count,Cell(p.Fps),Cell(p.Peak),p.Hitches,Cell(p.Cpu),Cell(p.Gateway),Cell(p.Internet),p.GatewaySpike,p.PingSpike,Cell(p.Memory),Cell(p.Disk),Cell(p.Dpc),Cell(p.Interrupt))+extra;
        }
    }
    public int Hitches=>Points.Sum(p=>p.Hitches);
    public int Overlap=>Points.Count(p=>p.Hitches>0&&p.PingSpike);
}
internal sealed class GameData {
    internal const int Limit=600;
    internal const int MatchLimit=6*3600;
    const int MaxRows=600000;
    // Keep interval counts and one summary per second instead of millions of per-frame objects.
    sealed class StreamStats {
        internal int Count;
        internal double SinceBox;
        internal readonly Dictionary<double,int> Times=new();
        internal readonly Dictionary<int,FrameBin> Bins=new();
        internal readonly Dictionary<(int second,double ms),int> Slow=new();
    }
    readonly object gate=new();
    readonly Dictionary<string,StreamStats> streams=new();
    readonly double?[] gateway,internet;
    readonly record struct HostSample(double? Cpu,double? Memory,double? Disk,double? Dpc,double? Interrupt);
    readonly HostSample[] host;
    public int Capacity {get;}
    public GameData(bool match=false) {
        Capacity=match?MatchLimit:Limit;
        gateway=new double?[Capacity];internet=new double?[Capacity];host=new HostSample[Capacity];
    }
    readonly List<ThermalSample> thermals=[];
    string? driver,adapter;
    public void AddThermal(ThermalSample sample,string? version=null,string? device=null) {
        if(!sample.Valid(Capacity))return;
        lock(gate) {
            if(thermals.Count>0&&sample.Second<=thermals[^1].Second)return;
            driver??=version;adapter??=device;thermals.Add(sample);last=Math.Max(last,sample.Second);
        }
    }
    int rows,last;
    public long Started {get;}=Stopwatch.GetTimestamp();
    public int Elapsed=>(int)Stopwatch.GetElapsedTime(Started).TotalSeconds;
    public void Add(string stream,double seconds,double ms) {
        if(!(seconds>=0&&seconds<Capacity&&ms>0&&ms<=Limit*1000))return;
        lock(gate) {
            if(Capacity==Limit&&rows>=MaxRows)throw new InvalidDataException("Frame limit reached. Use a shorter recording.");
            if(!streams.TryGetValue(stream,out var frames)) {
                if(streams.Count>=512)throw new InvalidDataException("Too many swap chains. Select one application.");
                streams[stream]=frames=new();
            }
            int second=(int)seconds;
            double key=Capacity==Limit?ms:Math.Max(.01,Math.Round(ms,2));
            frames.SinceBox=Math.Max(frames.SinceBox,ms);
            frames.Count++;
            frames.Times[key]=frames.Times.GetValueOrDefault(key)+1;
            var bin=frames.Bins.GetValueOrDefault(second);
            bin.Peak=Math.Max(bin.Peak,ms);bin.Total+=ms;bin.Count++;
            frames.Bins[second]=bin;
            if(key>33.33)frames.Slow[(second,key)]=frames.Slow.GetValueOrDefault((second,key))+1;
            rows++;last=Math.Max(last,second);
        }
    }
    public void SystemSample(int second,double value,double? memory=null,double? disk=null,Latency? delays=null) {
        if(second<0||second>=Capacity||!(value>=0&&value<=100))return;
        lock(gate){
            host[second]=new(value,memory is >=0 and <=100?Math.Round(memory.Value,2):null,
                disk is >=0 and <=100?Math.Round(disk.Value,2):null,
                delays?.Dpc is >=0 and <=100?Math.Round(delays.Dpc.Value,2):null,
                delays?.Interrupt is >=0 and <=100?Math.Round(delays.Interrupt.Value,2):null);
            last=Math.Max(last,second);
        }
    }
    // null = not sampled, -1 = no reply, -2 = local measurement error.
    int newPing=-1;
    public void Ping(int second,double? local,double remote) {
        if(second<0||second>=Capacity)return;
        lock(gate){newPing=second;gateway[second]=local;internet[second]=remote;last=Math.Max(last,second);}
    }
    internal BoxGame TakeBoxSample() {
        lock(gate) {
            var peak=streams.Values.MaxBy(s=>s.Count)?.SinceBox;
            foreach(var s in streams.Values)s.SinceBox=0;
            var t=thermals.LastOrDefault();
            if(t!=null&&Math.Abs(Elapsed-t.Second)>4)t=null;
            int i=newPing;newPing=-1;
            return new(peak>0?peak:null,t?.CpuLimited==true||t?.GpuLimited==true,t?.CpuC,t?.GpuC,
                i<0?null:gateway[i],i<0?null:internet[i],t?.CoreMax,t?.GpuHot,t?.SsdC);
        }
    }
    public GameReport Report() {
        double?[] lan,wan;
        HostSample[] usage;
        ThermalSample[] sensors;
        KeyValuePair<double,int>[] times;
        KeyValuePair<(int second,double ms),int>[] tails;
        FrameBin[] bins;
        int n;
        lock(gate) {
            sensors=thermals.ToArray();
            var frames=streams.Values.MaxBy(x=>x.Count);
            n=frames?.Count??0;
            times=frames?.Times.ToArray()??[];tails=frames?.Slow.ToArray()??[];
            bins=new FrameBin[last+1];
            if(frames!=null)foreach(var pair in frames.Bins)bins[pair.Key]=pair.Value;
            lan=gateway[..(last+1)];wan=internet[..(last+1)];usage=host[..(last+1)];
        }
        Array.Sort(times,(x,y)=>y.Key.CompareTo(x.Key));
        double? Low(int divisor) {
            if(n<divisor)return null;
            int count=(n+divisor-1)/divisor,remaining=count;
            double total=0;
            foreach(var (ms,num) in times){int take=Math.Min(num,remaining);total+=ms*take;remaining-=take;if(remaining==0)break;}
            return 1000d*count/total;
        }
        double At(int k){foreach(var (ms,num) in times)if((k-=num)<0)return ms;return 0;}
        double threshold=n<30?double.PositiveInfinity:Math.Max(33.33,2.5*(At((n-1)/2)+At(n/2))/2);
        foreach(var (key,count) in tails)if(key.ms>threshold)bins[key.second].Hitches+=count;
        var a=LinkStats.Measure(lan);var b=LinkStats.Measure(wan);
        var points=bins.Select((v,i)=>new GamePoint(i,v.Count==0?null:v.Peak,lan[i],wan[i],usage[i].Cpu,v.Hitches,b.Spike(wan[i]),a.Spike(lan[i])) { Count=v.Count,TotalMs=v.Total,Memory=usage[i].Memory,Disk=usage[i].Disk,Dpc=usage[i].Dpc,Interrupt=usage[i].Interrupt }).ToArray();
        int slow=points.Count(p=>p.Hitches>0),spikes=points.Count(p=>p.PingSpike);
        int overlap=points.Count(p=>p.Hitches>0&&p.PingSpike);
        int both=points.Count(p=>p.GatewaySpike&&p.PingSpike);
        int gatewaySpikes=points.Count(p=>p.GatewaySpike);
        int high=points.Count(p=>p.Hitches>0&&p.Cpu>=90);
        string summary=overlap>0?$"Frame and internet spikes overlapped in {overlap} s":
            slow>0&&spikes>0?"Frame and internet spikes occurred at different times":
            slow>0?"Frame hitches detected":spikes>0?"Internet ping spikes detected":
            gatewaySpikes>0?"Gateway ping spikes detected":
            n<30&&b.Sent-b.Lost<5?"Not enough samples yet":"No spikes in the available samples";
        if(n==0&&b.Sent+b.Errors==0&&usage.Any(x=>x.Cpu!=null))summary=usage.Any(x=>x.Memory!=null)?"System samples only":"CPU samples only";
        string detail=n==0?"":n<30?"Need 30 frames to detect hitches. ":$"{slow} s with slow frames. ";
        if(high>0)detail+=$"CPU reached 90% in {high} of those seconds. ";
        if(b.Sent+b.Errors==0)detail+="No network samples for comparison.";
        else if(b.Sent-b.Lost<5)detail+=b.Sent>=5?"Too few ping replies. ICMP may be blocked.":"Need five internet replies for comparison.";
        else {
            detail+=$"{spikes} s with internet spikes. ";
            if(gatewaySpikes>0&&spikes==0)detail+=$"Gateway spiked in {gatewaySpikes} s. ";
            if(spikes>0)detail+=a.Sent-a.Lost<5?"Gateway comparison unavailable.":
                both>0?$"Gateway also spiked in {both} s. Check the local link first.":"No matching gateway spike recorded.";
        }
        return new(points,n,n==0?null:1000d*n/bins.Sum(v=>v.Total),Low(100),Low(1000),threshold,a,b,summary,detail){Thermals=sensors,Driver=driver,Adapter=adapter};
    }
    public static GameReport ExampleReport(GameData data) {
        var test=new GameActivity(1,0);
        for(int i=0;i<90;i++){
            test.Begin();
            test.Add(1,1,"Game",21,0,1536);
            test.Add(2,2,"Recorder",i is 15 or 51?17.2:3.4,0,850);
            test.Add(3,3,"Sync",1,i==51?45.2:1.2,120);
            test.Add(4,4,"Browser",1,0,i>=76?860:688);
            test.End(i,"Game",68,i==51?79:9);
        }
        return test.Attach(data.Report());
    }
    public static GameData Example() {
        var data=new GameData();
        for(int i=0;i<90;i++) {
            data.Ping(i,i==51?66:2+i%3,i switch{22=>118,51=>143,70=>-1,_=>25+5*Math.Sin(i*.5)+i%4});
            if(i%2==0)data.AddThermal(new(i,65+i/9,3800,45,2200,false,68+i/5,i is >=50 and <=56?1300:1900,150,null,57,i is >=50 and <=56,90,
                CoreMax:69+i/9,GpuHot:78+i/5+(i is >=50 and <=56?8:0),BusyCore:74,CoreIndex:3,
                VramMiB:5400+i,CapacityMiB:8192,GpuPowerCap:false,Supply:1));
            data.SystemSample(i,i==51?98:37+i%15,68,i==51?79:9);
            double t=0;
            while(t<1000) {
                double ms=t==0&&i is 15 or 51 or 76?80+i*.4:12+Math.Sin(t+i)*2+i%4;
                data.Add("example",i,ms);t+=ms;
            }
        }
        return data;
    }
}
