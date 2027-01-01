namespace LagTrace;

internal record FrameClue(string Name,string Evidence,string Tip,int At,int Hits,int Samples);
internal record FrameReview(double? Baseline,int SlowSeconds,int? Worst,FrameClue[] Clues) {
    public string Headline=>Baseline==null?"More frame data needed":SlowSeconds==0?"No major dips":
        Clues.Length==0?"No clear bottleneck":Clues[0].Name;
}

// Compare one-second bins to the same session. Count each hardware sample once,
// including when both neighbouring seconds were slow. Never interpolate gaps.
internal static class PerformanceReview {
    static double? Median(IEnumerable<double?> values,int minimum=1) {
        var a=values.Where(x=>x.HasValue&&double.IsFinite(x.Value)).Select(x=>x!.Value).Order().ToArray();
        return a.Length<minimum?null:(a[a.Length/2]+a[(a.Length-1)/2])/2;
    }
    internal static FrameReview Frames(GameReport r) {
        var points=r.Points;
        var baseline=Median(points.Where(p=>p.Fps is >0 and <10000).Select(p=>p.Fps),10);
        if(baseline==null||r.Frames<30)return new(null,0,null,[]);
        bool Dip(GamePoint p)=>p.Hitches>0||p.Fps>0&&p.Fps<=baseline*.8;
        var dips=points.Where(Dip).ToArray();
        if(dips.Length==0)return new(baseline,0,null,[]);
        var evidence=new List<(double Score,FrameClue Item)>();
        void Score(string name,string tip,int at,int hits,int sampled,int normalHits,int normal,string detail,int weight) {
            if(hits==0||sampled==0)return;
            double rate=(double)hits/sampled;
            // A condition just as common in smooth play is weak evidence.
            if(normal>=4&&rate<=normalHits/(double)normal+.10||rate<.2)return;
            double score=(rate-(normal==0?0:normalHits/(double)normal))*weight*Math.Min(hits,3);
            evidence.Add((score,new(name,detail,tip,at,hits,sampled)));
        }
        void Host(string label,string tip,Func<GamePoint,double?> read,int threshold,int weight) {
            int hit=0,total=0,other=0,baseHits=0;
            GamePoint? peak=null;
            foreach(var p in points) {
                if(p.Count==0||read(p) is not double v)continue;
                if(!Dip(p)){other++;if(v>=threshold)baseHits++;continue;}
                total++;
                if(v>=threshold){hit++;if(peak==null||v>read(peak))peak=p;}
            }
            if(peak!=null)Score(label,tip,peak.Second,hit,total,baseHits,other,$"{read(peak):0.#}% peak",weight);
        }
        Host("Driver activity · DPC","Compare with overlays and optional devices off. Use a Windows trace to identify a driver.",p=>p.Dpc,6,4);
        Host("Hardware interrupts","Check recent device changes. This measures interrupt CPU time.",p=>p.Interrupt,5,4);
        Host("CPU saturation","Close a busy background app and repeat the same scene.",p=>p.Cpu,92,3);
        Host("Memory pressure","Close memory-heavy apps and repeat the same scene.",p=>p.Memory,92,2);
        Host("Disk activity","Compare a second run after assets finish loading.",p=>p.Disk,95,2);
        var near=new List<(ThermalSample s,int at)>();
        var smooth=new List<ThermalSample>();
        foreach(var s in r.Thermals) {
            int i=s.Second;
            int at=Dip(points[i])?i:i>0&&Dip(points[i-1])?i-1:i+1<points.Length&&Dip(points[i+1])?i+1:-1;
            if(at>=0)near.Add((s,at));
            else if(points[i].Count>0)smooth.Add(s);
        }
        void Sensor(string label,string tip,Func<ThermalSample,bool?> flag,Func<ThermalSample,string> detail,int weight) {
            int total=0,hits=0,normal=0,baseHits=0,at=0;ThermalSample? first=null;
            foreach(var (s,i) in near)if(flag(s) is bool found) {
                total++;
                if(found){if(first==null){first=s;at=i;}hits++;}
            }
            if(first==null)return;
            foreach(var s in smooth)if(flag(s) is bool found){normal++;if(found)baseHits++;}
            Score(label,tip,at,hits,total,baseHits,normal,detail(first),weight);
        }
        static bool? High(double? n,double threshold)=>n.HasValue?n>=threshold:null;
        static string Heat(double? n)=>n.HasValue?$"Limit flag · {n:0.#} °C":"Limit flag";
        Sensor("GPU thermal limit","Check airflow and compare clock speeds at the same GPU load.",s=>s.GpuLoad>=20?s.GpuLimited:null,s=>Heat(s.GpuHot??s.GpuC),6);
        Sensor("CPU thermal limit","Check cooling and compare the hottest core at a similar load.",s=>s.CpuLimited,s=>Heat(s.CoreMax??s.CpuC),6);
        Sensor("GPU power limit","Compare plugged-in and battery sessions with the same graphics settings.",s=>s.GpuLoad>=20?s.GpuPowerCap:null,s=>Signals.Power(s.Supply),4);
        Sensor("CPU power limit","Compare Windows power modes under the same load.",s=>s.CpuPowerCap,s=>Signals.Power(s.Supply),4);
        Sensor("VRAM pressure","Lower texture quality one step and replay this scene.",s=>High(s.Vram,92),s=>$"{s.Vram:0}% allocated",4);
        Sensor("One busy CPU thread","Lower draw distance or simulation detail and compare.",s=>s.BusyCore==null||s.GpuLoad==null||points[s.Second].Cpu==null?null:s.BusyCore>=95&&points[s.Second].Cpu<80&&s.GpuLoad<90,
            s=>$"Logical CPU {s.CoreIndex} · {s.BusyCore:0}%",3);
        Sensor("GPU saturation","Reduce render resolution and compare frame times.",s=>High(s.GpuLoad,97),s=>$"{s.GpuLoad:0}% GPU",3);
        Sensor("Battery or energy saver","Compare on AC with the same settings.",s=>s.Supply==0?null:s.Supply==2||s.Saver==true,
            s=>s.Saver==true?"Energy saver":Signals.Power(s.Supply),2);
        return new(baseline,dips.Length,dips.MaxBy(p=>p.Peak??0)!.Second,
            evidence.OrderByDescending(e=>e.Score).Select(e=>e.Item).Take(4).ToArray());
    }

    internal static string[] Changes(MatchReport current,IEnumerable<MatchReport> history,IEnumerable<SoftwareChange> changes) {
        var prior=history.Where(h=>h.Id!=current.Id&&h.Started<current.Started&&
            h.GameName.Equals(current.GameName,StringComparison.OrdinalIgnoreCase)).OrderByDescending(h=>h.Started).ToArray();
        if(prior.Length==0)return [];
        var rows=new List<string>();
        var prev=prior[0];
        var a=current.Result.Thermals;var b=prev.Result.Thermals;
        static int Source(ThermalSample[] samples)=>samples.Where(t=>t.Supply!=0).Select(t=>t.Supply).Distinct().Take(2).ToArray() is [var single]?single:0;
        int source=Source(a),oldSource=Source(b);
        if(source!=0&&oldSource!=0&&source!=oldSource)rows.Add($"{Signals.Power(oldSource)} → {Signals.Power(source)}");
        if(current.Result.Driver!=null&&prev.Result.Driver!=null&&current.Result.Driver!=prev.Result.Driver)
            rows.Add($"NVIDIA driver   {prev.Result.Driver} → {current.Result.Driver}");
        if(current.Result.Adapter!=null&&prev.Result.Adapter!=null&&current.Result.Adapter!=prev.Result.Adapter)
            rows.Add("GPU changed");
        var apps=changes.Where(c=>c.Previous>=prev.Started.AddSeconds(prev.Result.Points.Length)&&c.Detected<=current.Started)
            .OrderByDescending(c=>c.Detected).Take(2);
        foreach(var change in apps)rows.Add($"{change.Product} · {change.Kind}");
        if(source==oldSource) {
            var cpuWatts=Median(a.Select(t=>t.CpuW),10);
            if(cpuWatts>=10) {
                bool MatchCpu(ThermalSample t)=>Math.Abs((t.CpuW??-999)-cpuWatts.Value)<=cpuWatts*.1;
                var x=a.Where(MatchCpu).ToArray();var y=b.Where(MatchCpu).ToArray();
                var heat=Median(x.Select(t=>t.CpuC),5)-Median(y.Select(t=>t.CpuC),5);
                var rpm=Median(x.Select(t=>t.CpuRpm),5)-Median(y.Select(t=>t.CpuRpm),5);
                if(heat!=null)rows.Add($"CPU at ~{cpuWatts:0} W   {heat:+0.#;-0.#;0} °C"+(rpm==null?"":$" · {rpm:+0;-0;0} rpm"));
            }
        }
        if(current.Result.Adapter==prev.Result.Adapter&&source==oldSource) {
            var load=Median(a.Select(s=>s.GpuLoad),10);
            if(load>=30) {
                // Match the same load band and power draw before comparing cooling.
                var x=a.Where(t=>Math.Abs((t.GpuLoad??-100)-load.Value)<=5).ToArray();
                var y=b.Where(t=>Math.Abs((t.GpuLoad??-100)-load.Value)<=5).ToArray();
                var watts=Median(x.Select(t=>t.GpuW),5);
                if(watts>0) {
                    bool Similar(ThermalSample t)=>Math.Abs((t.GpuW??-999)-watts.Value)<=watts*.1;
                    var now=x.Where(Similar).ToArray();var then=y.Where(Similar).ToArray();
                    var diff=Median(now.Select(t=>t.GpuC),5)-Median(then.Select(t=>t.GpuC),5);
                    var fan=Median(now.Select(t=>t.GpuRpm),5)-Median(then.Select(t=>t.GpuRpm),5);
                    var gap=Median(now.Select(t=>t.Spread),5)-Median(then.Select(t=>t.Spread),5);
                    if(Math.Abs(gap??0)>=3)rows.Add($"Hot spot gap   {gap:+0.#;-0.#;0} °C at similar power");
                    if(diff!=null)rows.Add($"GPU at ~{watts:0} W   {diff:+0.#;-0.#;0} °C"+(fan==null?"":$" · {fan:+0;-0;0} rpm"));
                }
            }
        }
        static double? Typical(GameReport r)=>Median(r.Points.Where(p=>p.Fps>0).Select(p=>p.Fps),60);
        var recent=prior.Where(h=>h.Result.Adapter==current.Result.Adapter&&Source(h.Result.Thermals)==source)
            .Select(h=>(h.Started,Fps:Typical(h.Result))).Where(h=>h.Fps>0).Take(6).ToArray();
        var reference=Median(recent.Select(h=>h.Fps),3);
        if(reference>0&&Typical(current.Result) is double fps) {
            var days=(current.Started-recent[^1].Started).TotalDays;
            rows.Add($"Median FPS   {100*(fps/reference-1):+0.#;-0.#;0}% vs {recent.Length} runs"+(days>=1?$" · {days:0} days":""));
        }
        return rows.ToArray();
    }
}
