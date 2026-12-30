using LagTrace;

internal static class InternetChecks {
    static void Check(bool ok,string name) {if(!ok)throw new InvalidOperationException("Internet Detective: "+name);}
    public static void Run() {
        static InternetDetective Probe(params (double? Local,double Remote)[] samples) {
            var data=new GameData();
            for(int i=0;i<20;i++)data.Ping(i,2,20);
            int second=20;
            foreach(var p in samples)data.Ping(second++,p.Local,p.Remote);
            return InternetDetective.Analyze(data.Report());
        }
        Check(!InternetDetective.Available(new GameData().Report()),"offline report");
        Check(Probe((31,49)).Finding==PathFinding.Stable,"below threshold");
        Check(Probe((32,50)).Finding==PathFinding.Shared,"inclusive thresholds");
        Check(Probe((2,110)).Finding==PathFinding.BeyondGateway,"remote");
        Check(Probe((-1,20)).Finding==PathFinding.GatewayOnly,"router only");
        Check(Probe((null,99),(-2,99)).Finding==PathFinding.Unpaired,"no gateway reading");
        var mixed=Probe((50,130),(3,-1),(2,-1),(4,-2),(4,-1),(null,80),(3,300));
        Check(mixed is {Shared:1,Beyond:4,Unknown:1,Worst:22,LongestTimeout:2,Finding:PathFinding.Mixed},"overlap and error gap");
        Check(mixed.Remote.Stats is {Sent:26,Errors:1,Lost:3},"errors excluded");
        var small=LinkStats.Measure([10,11,12,13,-1,-2]);
        Check(!small.HasBaseline&&LinkStats.Measure([10,11,12,13,-1,-2,14]).HasBaseline,"comparison requires five replies");
        var few=new GameData();
        for(int i=0;i<10;i++)few.Ping(i,null,-1);
        var result=InternetDetective.Analyze(few.Report());
        Check(result.Finding==PathFinding.Incomplete&&result.Remote.Spikes==0&&result.LongestTimeout==10,"ICMP silence");
        var high=new GameData();
        for(int i=0;i<19;i++)high.Ping(i,null,130+i);
        var baseline=InternetDetective.Analyze(high.Report());
        Check(baseline.Finding==PathFinding.HighLatency&&baseline.Remote.P95==null,"short sample");
        high.Ping(19,4,222);
        var partial=InternetDetective.Analyze(high.Report());
        Check(partial.Remote.P95==148&&partial.Finding==PathFinding.Unpaired,"nearest rank and short local baseline");
        Console.WriteLine("Internet Detective: baselines, P95, paired spikes, missing paths, timeout streaks and errors passed.");
    }
    public static async Task Device() {
        var data=new GameData();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(37));
        await GameProbe.Monitor(data,timeout.Token,30);
        var result=InternetDetective.Analyze(data.Report());
        foreach(var s in new[]{result.Local,result.Remote})
            Console.WriteLine($"Sent {s.Stats.Sent}, timeouts {s.Stats.Lost}, errors {s.Stats.Errors}, median {s.Stats.Median}, P95 {s.P95}, jitter {s.Stats.Jitter:0.0}, spikes {s.Spikes}");
        Console.WriteLine($"{data.Elapsed} s, {result.Finding}");
        Check(result.Remote.Stats.Sent+result.Remote.Stats.Errors is >=25 and <=30,"device check");
    }
}
