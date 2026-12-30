using LagTrace;

internal static class GameActivityChecks {
    static void Check(bool ok,string msg) {if(!ok)throw new InvalidOperationException(msg);}
    internal static GameReport Fixture(GameReport report) {
        var activity=new GameActivity(23,0);
        for(int i=0;i<report.Points.Length;i++) {
            activity.Begin();
            activity.Add(23,777,"cs2",i==75?85:20,0,2048);
            activity.Add(33,111,"obs64",i is 75 or 848?18.5:3.3,0,345);
            activity.Add(55,222,"OneDrive",1,i is 75 or 67?42.6:1.3,92);
            activity.Add(77,333,"chrome",.2,2,i is 75 or 92?933:680);
            activity.End(i,"cs2",62,27.8);
        }
        return activity.Attach(report);
    }
    public static void Run() {
        var t=new GameActivity(12,500);
        var f=Stopwatch.Frequency;
        Check(t.Bin(499,499+f)==-1&&t.Bin(500,500+f*2)==-1&&t.Bin(500+f*3,500+f*4)==3,"midpoint alignment");
        var data=new GameData(true);
        for(int i=0;i<24;i++){
            bool spike=i is 3 or 7 or 14 or 23;
            for(int j=0;j<60;j++)data.Add("main",i,j==0&&i!=14?120:10);
            t.Begin();
            double cpu=spike?22:1;
            t.Add(12,345,"ExampleGame",cpu,0,100);
            t.Add(13,344,"ExampleGame",cpu,0,100);
            t.Add(14,345,"foreground",cpu,0,100);
            t.Add(15,36,"LagTrace",cpu,0,100);
            t.Add(16,345,"PresentMon",cpu,0,100);
            t.Add(17,i<7?100:200,"restarted",i==7?50:1,0,100);
            t.Add(18,3,"steady",33,50,500);
            t.Add(19,4,"cpu",cpu,0,100);
            t.Add(20,1,"cpu",1,0,100);
            t.Add(21,345,"sync",1,i==7?34:1,100);
            t.Add(22,345,"browser",1,0,i==7?465:350);
            if(i!=20)t.End(i,"foreground");
        }
        var report=t.Attach(data.Report());
        var result=report.Background!;
        Check(result.Valid(report)&&result.MatchedSeconds==1&&result.Signals.Length==3,"hitch matching, omitted warmup, non-hitch, gap");
        Check(result.Signals.Single(s=>s.Metric==AppMetric.Cpu) is {App:"cpu",Second:7,Value:23},"exclude monitor, foreground and same name, PID reuse");
        Check(result.Signals.Single(s=>s.Metric==AppMetric.Memory) is {App:"browser",Before:350,Value:465},"working set");
        Check(result.Signals.Single(s=>s.Metric==AppMetric.Io) is {App:"sync",Before:1,Value:34},"I/O");
        Check(!report.Export().Any(s=>s.Contains("browser")||s.Contains("sync")),"private CSV");
        Check(t.Attach(new GameData().Report()).Background==null,"no data");
        Console.WriteLine("Hitch alignment, missing samples, stable groups, restart, foreground exclusions, resource deltas and CSV privacy passed.");
    }
}
