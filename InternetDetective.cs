namespace LagTrace;

internal enum PathFinding { Incomplete, Shared, BeyondGateway, Mixed, Unpaired, GatewayOnly, HighLatency, Stable }
internal record ProbeSummary(LinkStats Stats,double? P95,int Spikes) {
    internal bool Ready=>Stats.HasBaseline;
    public static ProbeSummary From(double?[] readings) {
        var stats=LinkStats.Measure(readings);
        var replies=readings.Where(v=>v>=0).Order().ToArray();
        return new(stats,replies.Length<20?null:replies[(int)Math.Ceiling(replies.Length*.95)-1],readings.Count(stats.Spike));
    }
}

internal record InternetDetective(ProbeSummary Local,ProbeSummary Remote,int Shared,int Beyond,int Unknown,
    int LocalOnly,int LongestTimeout,int? Worst,PathFinding Finding) {
    public static bool Available(GameReport r)=>r.Points.Any(p=>p.Internet.HasValue||p.Gateway.HasValue);
    public static InternetDetective Analyze(GameReport r) {
        var local=ProbeSummary.From(r.Points.Select(p=>p.Gateway).ToArray());
        var remote=ProbeSummary.From(r.Points.Select(p=>p.Internet).ToArray());
        int shared=0,beyond=0,unknown=0,localOnly=0,streak=0,longest=0;
        int? worst=null;
        double severity=0;
        foreach(var p in r.Points) {
            bool a=local.Stats.Spike(p.Gateway),b=remote.Stats.Spike(p.Internet);
            if(b) {
                if(a)shared++;
                else if(local.Ready&&p.Gateway>=0)beyond++;
                else unknown++;
            } else if(a&&remote.Ready&&p.Internet>=0)localOnly++;
            streak=p.Internet==-1?streak+1:0;
            longest=Math.Max(streak,longest);
            // Prioritize consecutive internet timeouts, then remote spikes, then local events.
            double score=streak>0?10000+streak:b?2000+Math.Min(1000,p.Internet??0):
                a?p.Gateway==-1?1001:Math.Min(1000,p.Gateway??0):0;
            if(score>severity){severity=score;worst=p.Second;}
        }
        var finding=!remote.Ready?PathFinding.Incomplete:
            shared>0&&beyond>0?PathFinding.Mixed:
            shared>0?PathFinding.Shared:
            beyond>0?PathFinding.BeyondGateway:
            unknown>0?PathFinding.Unpaired:
            localOnly>0?PathFinding.GatewayOnly:
            remote.Stats.Median>120?PathFinding.HighLatency:PathFinding.Stable;
        return new(local,remote,shared,beyond,unknown,localOnly,longest,worst,finding);
    }

    public (string Title,string Tip) Explanation=>Finding switch {
        PathFinding.Incomplete when Remote.Stats.Errors>0&&Remote.Stats.Sent==0=>
            ("Internet probes failed","Check your connection and retry. Probe errors are excluded from timeouts."),
        PathFinding.Incomplete when Remote.Stats.Sent>=5=>
            ("Too few internet replies","Check normal browsing first. ICMP may be blocked or limited on this path."),
        PathFinding.Incomplete=>("More samples needed","Collect at least five internet replies before comparing spikes."),
        PathFinding.Shared=>("Both paths spiked together","Check the local link first. Try Ethernet or move closer to the router and repeat."),
        PathFinding.BeyondGateway=>("Internet spikes with a steady gateway","Pause large transfers and repeat. Compare with in-game ping before blaming the provider."),
        PathFinding.Mixed=>("Two different spike patterns","Retest on Ethernet. If only internet spikes remain, check other traffic and the route beyond the router."),
        PathFinding.Unpaired=>("Internet spikes without a gateway comparison","Check whether the router replies to ping. Missing gateway data cannot locate the delay."),
        PathFinding.GatewayOnly=>("Gateway spikes with steady internet replies","Routers may give their own ping replies low priority. Compare with actual game latency."),
        PathFinding.HighLatency=>("High baseline latency","Median internet ping exceeded 120 ms. Compare with the game region and check if a VPN is active."),
        _=>("No internet spikes detected","If the game still lags, compare frame times and the game's own latency readings.")
    };
}
