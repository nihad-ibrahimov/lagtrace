namespace LagTrace;

// Compare a burst of adjacent slow-frame bins as one event. The width of the
// interval is not the time spent frozen. Each input bin spans a whole second.
internal record HitchBurst(int Start,int End,int Peak,int Hitches) {
    internal static HitchBurst[] Group(GameReport report) {
        var points=report.Points;
        var list=new List<HitchBurst>();
        for(int i=0;i<points.Length;i++) {
            if(points[i].Hitches==0)continue;
            int start=i,peak=i,count=points[i].Hitches;
            while(i+1<points.Length&&points[i+1].Hitches>0) {
                i++;count+=points[i].Hitches;
                if(points[i].Peak>points[peak].Peak)peak=i;
            }
            list.Add(new(start,i,peak,count));
        }
        return list.ToArray();
    }
}
internal record PhaseReading(string Label,string Unit,double? Before,double? During,double? After);
internal record FreezeAutopsy(int Before,int During,int After,PhaseReading[] Rows,string Status,string Evidence,string Next) {
    static double? Median(IEnumerable<double?> data) {
        var a=data.OfType<double>().Order().ToArray();
        return a.Length==0?null:(a[(a.Length-1)/2]+a[a.Length/2])/2;
    }
    static PhaseReading[] Measures<T>(T[] left,T[] middle,T[] right,
        params (string label,string unit,Func<T,double?> read)[] definitions) {
        return definitions.Select(d=>new PhaseReading(d.label,d.unit,Median(left.Select(d.read)),
            middle.Select(d.read).Max(),Median(right.Select(d.read))))
            .Where(x=>x.Before!=null||x.During!=null||x.After!=null).ToArray();
    }
    internal static FreezeAutopsy Game(GameReport r,HitchBurst burst) {
        var p=r.Points;
        int start=burst.Start,end=burst.End;
        // Never borrow a baseline or recovery across an unobserved second or another burst.
        bool Clean(int i)=>p[i].Peak.HasValue&&p[i].Hitches==0;
        int a=start,b=end;
        while(a>0&&start-a<5&&Clean(a-1))a--;
        while(b+1<p.Length&&b-end<5&&Clean(b+1))b++;
        var before=p[a..start];var during=p[start..(end+1)];var after=p[(end+1)..(b+1)];
        var rows=Measures(before,during,after,("Longest frame"," ms",x=>x.Peak),
            ("System CPU","%",x=>x.Cpu),("RAM used","%",x=>x.Memory),("Disk busy","%",x=>x.Disk),
            ("Internet"," ms",x=>x.Internet>=0?x.Internet:null),
            ("Gateway"," ms",x=>x.Gateway>=0?x.Gateway:null));
        int matched=during.Count(x=>x.PingSpike),local=during.Count(x=>x.GatewaySpike);
        int timeouts=during.Count(x=>x.Internet==-1);
        int full=during.Count(x=>x.Cpu>=90);
        bool busy=during.Any(x=>x.Disk>=90),memory=during.Any(x=>x.Memory>=93);
        var notes=new List<string>();
        if(busy)notes.Add("Disk busy reached 90% or more.");
        if(memory)notes.Add("RAM usage reached 93% or more.");
        if(full>0)notes.Add($"System CPU reached 90% or more in {full} s.");
        bool pingReady=r.Internet.Sent-r.Internet.Lost>=5;
        if(matched>0)notes.Add($"Internet spikes overlapped in {matched} s.");
        else if(pingReady&&during.All(x=>x.Internet>=0))notes.Add("No internet spike in this interval.");
        else notes.Add("Internet comparison incomplete.");
        if(timeouts>0)notes.Add($"Internet timeouts: {timeouts}.");
        if(local>0)notes.Add($"Gateway spikes in {local} s.");
        var signals=r.Background?.Signals.Where(x=>x.Second>=start&&x.Second<=end).ToArray()??[];
        if(signals.Length>0) {
            var apps=signals.Select(x=>x.App).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            notes.Add("Background activity rose in "+string.Join(", ",apps.Take(3))+
                (apps.Length>3?$" and {apps.Length-3} more.":"."));
        }
        string next=signals.Length>0?"Repeat the same scene with one nonessential background task paused.":
            busy?"Repeat after large transfers or installations finish.":
            memory?"Save your work and repeat with fewer apps open.":
            full>0?"Repeat with fewer CPU-heavy tasks and compare the longest frame.":
            matched>0||local>0?"Inspect the two paths in Internet Detective and compare with in-game ping.":
            "Repeat the same scene and check whether the hitch returns at the same point.";
        string status=after.Length>=2?$"{after.Length} s without another hitch":
            after.Length==1?"Only 1 clear second after":"Recovery unconfirmed";
        return new(before.Length,during.Length,after.Length,rows,status,string.Join(" ",notes),next);
    }

    internal static FreezeAutopsy? Desktop(Incident incident,Explanation analysis) {
        if(incident.Manual||incident.Replay is not {} t)return null;
        var samples=t.WithPeak(incident.Snapshot);
        var during=samples.Where(x=>x.At>=t.First&&x.At<=t.Last&&x.State==Response.Timeout).ToArray();
        if(during.Length==0)return null;
        Frame[] Nearby(bool earlier) {
            var set=earlier?samples.Where(x=>x.At<t.First).Reverse():samples.Where(x=>x.At>t.Last);
            var last=earlier?t.First:t.Last;
            var result=new List<Frame>();
            foreach(var x in set.Take(5)) {
                if(x.State!=Response.Ready||Math.Abs((x.At-last).TotalSeconds)>2.5)break;
                result.Add(x);last=x.At;
            }
            return result.ToArray();
        }
        var before=Nearby(true);var after=Nearby(false);
        var rows=Measures(before,during,after,("System CPU","%",x=>x.Cpu),("RAM used","%",x=>x.Memory),
            ("Disk busy","%",x=>x.Disk),("Disk latency"," ms",x=>x.Delays?.DiskMs),
            ("DPC time","%",x=>x.Delays?.Dpc),("Interrupts","%",x=>x.Delays?.Interrupt),
            ("CPU queue","",x=>x.Delays?.Queue),("Paging reads","/s",x=>x.Delays?.Reads));
        string status=after.Length==0?"No follow-up readings":
            after[0].App!=incident.Snapshot.App?"Foreground app changed":"App responded again";
        var notes=new List<string>();
        if(before.Length==0)notes.Add("No continuous baseline.");
        if(during.Zip(during.Skip(1),(l,r)=>(r.At-l.At).TotalSeconds).Any(s=>s>2.5))notes.Add("Gaps in the recording.");
        var cpu=during.SelectMany(x=>x.Top).MaxBy(v=>v.Cpu);
        var io=during.SelectMany(x=>x.Top).MaxBy(v=>v.Io);
        if(cpu?.Cpu>=5)notes.Add($"Highest sampled CPU share: {cpu.Name} ({cpu.Cpu:0.#}%).");
        if(io?.Io>=1)notes.Add($"Highest sampled I/O: {io.Name} ({io.Io:0.#} MiB/s, including network).");
        return new(before.Length,during.Length,after.Length,rows,status,string.Join(" ",notes),analysis.Next);
    }
}
