using LagTrace;
using Frame=LagTrace.Frame;
using Activity=LagTrace.Activity;

internal static class FeatureChecks {
    static void Check(bool condition,string reason) {
        if(!condition)throw new Exception(reason);
    }
    public static void Run() {
        var now=DateTimeOffset.UtcNow.AddMinutes(-5);
        Frame Point(int i,Response state=Response.Ready,double cpu=15,double mem=45,double? disk=10) =>
            new(now.AddSeconds(i),cpu,mem,disk,"SECRET_USER",454545,state,
                [new Activity("SECRET_PROCESS",cpu/2,i>=77?24:0)]);
        Engine Sample(double cpu,double mem,double? disk,bool common=false,int length=4) {
            var e=new Engine(new());
            for(int i=0;i<80;i++)e.Add(common?Point(i,Response.Ready,cpu,mem,disk):Point(i));
            for(int i=80;i<80+length;i++)e.Add(Point(i,Response.Timeout,cpu,mem,disk));
            e.EndStall(length+.25);
            for(int i=80+length;i<90+length;i++)e.Add(Point(i));
            return e;
        }
        foreach(var (cpu,mem,disk,expected) in new[]{(95,50,10,"CPU"),(10,96,10,"Memory"),(15,50,99,"Disk")}) {
            var incident=Sample(cpu,mem,disk).Data.Events.Single();
            var why=Explanation.For(incident);
            var finding=why.Ranked.Single();
            Check(finding.Resource==expected&&finding.Confidence=="Strong","Sustained "+expected);
            if(expected=="Disk")Check(finding.Activity.Contains("3 s before")&&finding.Activity.Contains("network"),"I/O qualification");
            Check(incident.Replay!.Samples.Length==29&&incident.Replay.Samples[0].At==Point(65).At&&
                incident.Replay.Samples[^1].At==Point(93).At,"Replay boundaries");
        }
        var combined=Sample(92,95,98);
        var stall=combined.Data.Events.Single();
        Check(Explanation.For(stall).Ranked.Length==3,"Multi-pressure");
        Check(Explanation.For(Sample(94,50,10,true).Data.Events.Single()).Ranked.Single().Confidence=="Limited","Already busy");
        Check(Explanation.For(Sample(8,55,null).Data.Events.Single()).Ranked.Length==0,"No bottleneck");
        var single=Sample(6,60,0).Data.Events.Single();
        Check(Explanation.For(single).Scope.Contains("Peak readings"),"Missing negative evidence");
        var alreadyHigh=Sample(95,60,0).Data.Events.Single();
        var warm=alreadyHigh.Replay!;
        var warmData=warm.Samples.Select(f=>f.At<warm.First?f with {Cpu=95}:f).ToArray();
        Check(Explanation.For(alreadyHigh with {Replay=warm with {Samples=warmData}}).Ranked.Single().Confidence=="Limited","Local load ignored");
        var points=single.Replay!.Samples.ToArray();
        points[15]=points[15] with {Cpu=99};
        Check(Explanation.For(single with {Replay=single.Replay with {Samples=points}}).Ranked.Single().Confidence=="Limited","Single spike blamed");
        var legacy=stall with {Replay=null,Note=new("SECRET_NOTE","SECRET_1")};
        Check(Explanation.For(legacy).Ranked.All(x=>x.Confidence=="Limited"),"Legacy overconfidence");
        foreach(var i in new[]{legacy,stall}) {
            var report=Explanation.Report(i);
            Check(!report.Contains("SECRET")&&!report.Contains("454545")&&!report.Contains(now.ToString("yyyy-MM-dd"))&&report.Contains("Disk"),"Redaction");
        }
        var normal=combined.Data.Fingerprint();
        Check(normal is {Count:90,Cpu:15,Memory:45,Disk:10},"Healthy profile");
        var usage=combined.Data.Reliability()["SECRET_USER"];
        Check(usage is {Stalls:1,Checks:94,Wait:4.25}&&usage.Rate>0,"App rate");
        combined.Add(Point(94,Response.Unknown));Check(combined.Data.Reliability()["SECRET_USER"].Checks==94,"Unknown counted");
        Check(combined.Data.Lost(now.AddSeconds(100),false)==4.25,"Weekly wait");
        var daily=new History{Buckets=[new(){At=DateTimeOffset.Now.Date.AddHours(-2),Wait=4},new(){At=DateTimeOffset.Now,Wait=3}]};
        Check(daily.Lost(DateTimeOffset.Now,true)==3&&daily.Lost(DateTimeOffset.Now,false)==7,"Daily boundaries");
        var longStall=Sample(92,40,15,false,150);
        var trace=longStall.Data.Events[0].Replay!;
        var mid=Point(140,Response.Timeout,95,94,100);
        var longPeak=longStall.Data.Events[0] with {Snapshot=mid};
        Check(Explanation.For(longPeak).Ranked.Length==3&&Explanation.For(longPeak).Scope.Contains("gaps")&&
            Explanation.Report(longPeak).Contains("100.0"),"Dropped middle peak");
        Check(trace.Samples.Length<=56&&trace.Samples[^1].At==Point(239).At&&trace.Samples[0].At==Point(65).At,"Long stall size");
        var many=new Engine(new());
        for(int i=0;i<350;i++) {
            many.Add(Point(4*i,Response.Timeout));
            many.Add(Point(4*i+1,Response.Timeout));
            many.Add(Point(4*i+2));many.Add(Point(4*i+3));
        }
        Check(many.Data.Events.Count==300&&many.Data.Events.Count(i=>i.Replay!=null)==50,"Replay cap");
        Check(many.Data.Reliability()["SECRET_USER"].Stalls==350,"Aggregate survived pruning");
        var file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".json");
        try {
            combined.Data.Snapshot().Write(file);
            var restored=History.Read(file);
            Check(restored.Events.Single().Replay?.Samples.Length==29&&restored.Fingerprint()==normal,"Reloaded replay");
            many.Data.Snapshot().Write(file);
            Console.WriteLine($"350-stall stress fixture stored {new FileInfo(file).Length/1024} KiB");
        } finally {File.Delete(file);}
        var data=new History();
        data.RecordInventory(new(now.AddHours(-2),new(){{"Editor","1"},{"Music","1"}}));
        Check(data.Changes.Count==0,"Initial inventory invented changes");
        data.RecordInventory(new(now.AddHours(-1),new(){{"Editor","2"},{"Photos","1"}}));
        Check(data.Changes.Select(c=>c.Kind).Order().SequenceEqual(new[]{"Added","Removed","Version changed"}),"Change type");
        data.Buckets.AddRange([new(){At=now.AddHours(-3),Checked=100,Stalls=1},new(){At=now.AddMinutes(-90),Checked=100,Stalls=42},
            new(){At=now,Checked=200,Stalls=3}]);
        var delta=data.CompareChange(data.Changes.First());
        Check(delta.Before.Stalls==1&&delta.After.Stalls==3,"Ambiguous interval included");
        data.Prune(now.AddDays(9));Check(data.Changes.Count==0&&data.Inventory==null,"Change retention");
        combined.Clear();Check(combined.Data.Reliability().Count==0&&combined.Data.Fingerprint().Count==0,"Reset");
        Console.WriteLine("Replay, explanations, timing, redaction, hourly rates, software changes, retention and profile passed.");
    }
}
