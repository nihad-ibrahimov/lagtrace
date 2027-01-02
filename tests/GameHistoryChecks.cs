using LagTrace;

internal static class GameHistoryChecks {
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    public static async Task Run() {
        string dir=Directory.CreateTempSubdirectory("LagTraceArchive").FullName;
        string path=Path.Combine(dir,"game-sessions");
        var data=GameData.ExampleReport(GameData.Example());
        var fallback=new GameData(true);fallback.SystemSample(0,54);
        fallback.AddThermal(new CpuHeat(52,57).Apply(DirectChecks.RxSample(0)));
        var store=new GameHistory(dir);
        var start=DateTimeOffset.Now.AddDays(-2);
        MatchReport Sample(int i)=>new("Test "+i,i==24?fallback.Report():data,"",false,i%2==0?"CS2":"Other"){Started=start.AddMinutes(i*10)};
        for(int i=0;i<25;i++)store.Add(Sample(i));
        Check(!Directory.Exists(path)&&store.Entries.Count==20,"memory only, bounded to 20 sessions");
        store.SetKeep(true);await store.Pending;
        Check(Directory.GetFiles(path,"*.json.gz").Length==20,"saved on opt in");
        var loaded=new GameHistory(dir);loaded.Load();
        Check(loaded.Warning==""&&loaded.Keep&&loaded.Latest?.Label=="Test 24","load most recent");
        Check(loaded.Latest!.Result.Points[0].Cpu==54&&double.IsPositiveInfinity(loaded.Latest.Result.Threshold),"no FPS round trip");
        Check(loaded.Latest.Result.Thermals.Single() is {CpuC:52,CoreMax:57,DirectPackage:true,DirectCore:true,
            Radeon:true,GpuC:65,GpuHot:82,Spread:17,NativeHot:true},"direct CPU and Radeon history");
        var csv=loaded.Latest.Result.Export().Take(2).Select(line=>line.Split(',')).ToArray();
        foreach(var (key,expected) in new[]{("CpuTempC","52"),("HottestCoreC","57"),("GpuTempC","65"),
            ("GpuHotspotC","82"),("GpuDeltaC","17")})
            Check(csv[1][Array.IndexOf(csv[0],key)]==expected,"saved sensor CSV "+key);
        var previous=loaded.Previous(loaded.Latest);
        Check(previous?.Label=="Test 22"&&previous.Result.Export().SequenceEqual(data.Export()),"same game only and full CSV round trip");
        Check(previous!.Result.Thermals.Length==45&&previous.Result.Thermals.SequenceEqual(data.Thermals),"thermal samples persisted");
        Check(previous!.Result.Points[51] is {Memory:68,Disk:79},"autopsy counters persisted");
        Check(previous!.Result.Background!.Signals.SequenceEqual(data.Background!.Signals),"activity history round trip");
        Check(previous.Result.Background.Context.SequenceEqual(data.Background.Context)&&data.Background.Context.Length>0,"host load round trip");
        loaded.Remove(previous!.Id);loaded.Add(Sample(25));loaded.Add(Sample(26));await loaded.Pending;
        var check=new GameHistory(dir);check.Load();
        Check(check.Latest!.Label=="Test 26"&&check.Entries.Count==20&&!check.Entries.Any(r=>r.Id==previous.Id),"delete and rotate");
        string corrupt=Path.Combine(path,check.Latest.Id.ToString("N")+".json.gz");
        File.WriteAllText(corrupt,"invalid");
        var partial=new GameHistory(dir);partial.Load();
        Check(partial.Warning!=""&&partial.Entries.Count==19,"invalid report isolated");
        partial.SetKeep(false);
        Check(!Directory.EnumerateFiles(path).Any()&&partial.Entries.Count==19,"remove saved copies only");
        partial.SetKeep(true);partial.Add(Sample(27));partial.Clear();
        Check(partial.Entries.Count==0&&!Directory.EnumerateFiles(path,"*.json.gz").Any(),"clear waits for queued writes");
        partial.SetKeep(false);
        Directory.Delete(path);Directory.Delete(dir);
        Console.WriteLine("Game sessions: 20-report cap, opt-in, CSV fidelity, comparison, corrupt file, deletion and opt-out passed.");
    }
}
