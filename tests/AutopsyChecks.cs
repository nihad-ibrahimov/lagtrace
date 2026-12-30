using LagTrace;
using Frame=LagTrace.Frame;

internal static class AutopsyChecks {
    static void Check(bool ok,string name) {if(!ok)throw new InvalidOperationException("Freeze Autopsy: "+name);}
    internal static void Run() {
        var d=new GameData();
        for(int i=0;i<25;i++) {
            if(i==12)continue;
            for(int j=0;j<50;j++)d.Add("s",i,j==0&&i is 0 or 6 or 7 or 9 or 13 or 24?i==7?800:150:10);
            d.Ping(i,1,i==6?-1:i==7?110:20);
            d.SystemSample(i,i==6?92:20,72,i==6?95:2);
        }
        var report=d.Report();
        var group=HitchBurst.Group(report);
        Check(group.Length==5&&group[1]==new HitchBurst(6,7,7,2),"group adjacent seconds");
        var inspect=FreezeAutopsy.Game(report,group[1]);
        Check(inspect is {Before:5,During:2,After:1}&&inspect.Evidence.Contains("90%")&&inspect.Evidence.Contains("2 s"),"nearby bursts and co-occurrence");
        Check(inspect.Rows.Single(x=>x.Label=="Internet") is {During:110,Before:20,After:20},"skip timeout in latency");
        Check(FreezeAutopsy.Game(report,group[0]).Before==0&&FreezeAutopsy.Game(report,group[^1]).After==0,"edges");
        Check(FreezeAutopsy.Game(report,group[3]) is {Before:0,After:5},"do not cross gaps");
        Check(HitchBurst.Group(new GameData().Report()).Length==0,"network only");
        Check(inspect.Rows.Single(x=>x.Label=="Disk busy") is {Before:2,During:95,After:2}&&inspect.Rows.Single(x=>x.Label=="RAM used").During==72,"system readings");
        var noPing=new GameData();
        for(int i=0;i<100;i++)noPing.Add("s",1,i==0?118:10);
        var frames=noPing.Report();
        Check(FreezeAutopsy.Game(frames,HitchBurst.Group(frames).Single()).Rows.Length==1,"frame-only imports");
        var origin=DateTimeOffset.UtcNow;
        Frame Sample(int second,int cpu)=>new(origin.AddSeconds(second),cpu,45,null,"private-app",1,
            second==0?Response.Timeout:Response.Ready,[new("private-sync",cpu,17)]);
        var peak=Sample(0,95) with {Delays=new(58,null,null,null,null)};
        var item=new Incident(peak,2,new("private-label","private-text"),false){
            Replay=new(origin,origin,[Sample(-2,2),Sample(-1,10),Sample(1,7),Sample(2,10)],Profile.Empty)
        };
        FreezeAutopsy? Read(Incident input)=>FreezeAutopsy.Desktop(input,Explanation.For(input));
        var result=Read(item)!;
        Check(result.Rows[0] is {Before:6,During:95,After:8.5}&&result.Rows.Last().During==58,"peek at missing peak, medians and delay counters");
        Check(result.Evidence.Contains("private-sync"),"retained app");
        var reportText=Explanation.Report(item);
        Check(reportText.Contains("Freeze Autopsy")&&!reportText.Contains("private"),"redacted export");
        Check(Read(item with {Manual=true})==null&&Read(item with {Replay=null})==null,"marks and snapshots");
        Check(Read(item with {Replay=item.Replay with {Samples=[Sample(-6,61),peak,Sample(1,10) with {State=Response.Unknown},Sample(2,5)]}}) is {Before:0,After:0},"missing and interrupted checks");
        Console.WriteLine("Freeze Autopsy: grouping, edges, gaps, context, missing pings, redaction, imports and recovery passed.");
    }
}
