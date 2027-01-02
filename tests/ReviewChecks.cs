using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LagTrace;

internal static class ReviewChecks {
    static void Check(bool ok,string label){if(!ok)throw new Exception("Review: "+label);}
    static async Task Reject(Func<Task> f,string label) {
        try{await f();}catch(Exception e) when(e is InvalidDataException or IOException or OperationCanceledException){return;}
        throw new Exception("Unexpected success: "+label);
    }
    static GameReport Fixture() {
        var data=new GameData(true);
        for(int i=0;i<90;i++) {
            var fps=i is >=30 and <36?50:100;
            for(int j=0;j<fps;j++)data.Add("test",i,1000d/fps);
            data.SystemSample(i,43,65,20,new(3,1,1,0,0));
            if(i%2==0)data.AddThermal(new(i,CpuC:65,CpuW:40,CpuRpm:2900,CpuLimited:false,GpuC:72,GpuW:100,GpuRpm:2200,
                GpuLimited:false,GpuLoad:76,CoreMax:71,GpuHot:82,BusyCore:58,CoreIndex:7,VramMiB:3200,CapacityMiB:8192,
                GpuPowerCap:false,CpuPowerCap:false,Supply:1,Saver:false),"610.78","test");
        }
        return data.Report();
    }
    public static async Task Run() {
        var r=Fixture();
        GameReport Signal(Func<ThermalSample,ThermalSample> f)=>r with {Thermals=r.Thermals.Select(s=>s.Second is >=30 and <36?f(s):s).ToArray()};
        void Expect(GameReport g,string label) {
            var verdict=PerformanceReview.Frames(g);
            Check(verdict is {SlowSeconds:6,Baseline:100}&&verdict.Headline==label,label+" saw "+verdict.Headline);
            if(verdict.Clues.Length>0)Check(verdict.Clues[0].At is >=30 and <36,"jump to a dip");
        }
        Expect(r,"No clear bottleneck");
        Expect(Signal(s=>s with {GpuLimited=true}),"GPU thermal limit");
        Expect(Signal(s=>s with {GpuPowerCap=true}),"GPU power limit");
        Expect(Signal(s=>s with {CpuPowerCap=true}),"CPU power limit");
        Expect(Signal(s=>s with {CpuLimited=true}),"CPU thermal limit");
        Expect(Signal(s=>s with {Supply=2}),"Battery or energy saver");
        Expect(Signal(s=>s with {BusyCore=99}),"One busy CPU thread");
        Expect(Signal(s=>s with {VramMiB=8000}),"VRAM pressure");
        Expect(Signal(s=>s with {GpuLoad=99}),"GPU saturation");
        Expect(Signal(s=>s with {GpuHot=113,CoreMax=97}),"No clear bottleneck");
        Expect(Signal(s=>s with {GpuLoad=0,GpuLimited=true,GpuPowerCap=true}),"No clear bottleneck");
        Expect(r with {Thermals=r.Thermals.Select(t=>t with {GpuPowerCap=true}).ToArray()},"No clear bottleneck");
        Expect(r with {Thermals=[]},"No clear bottleneck");
        Expect(r with {Points=r.Points.Select(p=>p.Second is >=30 and <36?p with {Dpc=17}:p).ToArray()},"Driver activity · DPC");
        Expect(r with {Points=r.Points.Select(p=>p.Second is >=30 and <36?p with {Interrupt=11}:p).ToArray()},"Hardware interrupts");
        Check(PerformanceReview.Frames(new GameData().Report()).Baseline==null,"absent FPS");
        Check(new ThermalSample(0,GpuHot:75,GpuC:80).Spread==null&&new ThermalSample(0,GpuHot:82,GpuC:66).Spread==16,"valid simultaneous delta");
        Check(!new ThermalSample(0,GpuHot:double.NaN).Valid(1)&&!new ThermalSample(0,VramMiB:8000,CapacityMiB:4000).Valid(1),"corrupt samples");
        var now=DateTimeOffset.UtcNow;
        var current=new MatchReport("test",r,"",false,"Test"){Started=now};
        var prev=r with {Driver="600",Thermals=r.Thermals.Select(s=>s with {GpuC=65,GpuHot=80,CpuC=60}).ToArray(),
            Points=r.Points.Select(p=>p with {TotalMs=p.TotalMs*.8}).ToArray()};
        var prior=Enumerable.Range(1,4).Select(i=>new MatchReport("old",prev,"",false,"Test"){Started=now.AddDays(-i*4)}).ToArray();
        var rows=PerformanceReview.Changes(current,prior,[new(now.AddDays(-2),now.AddDays(-1),"Windows build","Version changed","X")]);
        foreach(string key in new[]{"Median FPS","CPU at","GPU at","NVIDIA driver","Windows build","Hot spot gap"})
            Check(rows.Any(s=>s.Contains(key)),"comparison "+key);
        Check(PerformanceReview.Changes(current with {GameName="Another"},prior,[]).Length==0,"cross-game");
        var different=r with {Thermals=r.Thermals.Select(s=>s with {Supply=2}).ToArray()};
        Check(!PerformanceReview.Changes(current with {Result=different},prior,[]).Any(s=>s.StartsWith("GPU at")||s.StartsWith("Median FPS")),"power mismatch");
        var sid=System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        Check(FpsSetup.Command(sid,true).Contains("Add-LocalGroupMember -SID 'S-1-5-32-559'")&&
            FpsSetup.Command(sid,false).Contains("Remove-LocalGroupMember"),"scoped action");
        await Updates();
        Console.WriteLine("Review: thermal vs power, per-thread, load, VRAM, DPC, interrupts, missing data, changes, FPS permissions and updates passed.");
    }
    public static async Task Portable(string oldPath,string newPath) {
        var dir=Directory.CreateTempSubdirectory("LagTraceSwap-");
        var target=Path.Combine(dir.FullName,"LagTrace.exe");
        File.Copy(oldPath,target);
        string stage=target+".download";
        static Process Start(string path)=>Process.Start(new ProcessStartInfo(path,"--profile-worker"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        })!;
        static async Task Probe(Process p) {
            await p.StandardInput.WriteLineAsync("{\"Rules\":[],\"Manual\":[],\"Suggested\":[]}");
            var answer=await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
            Check(answer?.Contains("\"Changed\":0")==true,"worker handshake");
        }
        using var first=Start(target);
        Process? second=null;
        try {
            await Probe(first);
            using var file=File.OpenRead(newPath);
            var release=new Release(Release.Current,new(Release.Site),Convert.ToHexString(await SHA256.HashDataAsync(file)),file.Length);
            file.Position=0;
            await release.VerifyCopy(file,stage,default);
            await release.Replace(target,stage,path=>second=Start(path),()=>false,default);
            Check(!first.HasExited&&second!=null,"replace active file");
            await Probe(second!);
            Check(Release.BinaryVersion(FileVersionInfo.GetVersionInfo(target))==Release.Current,"new version");
            Check(File.Exists(target+".previous"),"old version");
            Console.WriteLine("PASS: swapped a running isolated EXE, started new package, checked version, worker and backup.");
        } finally {
            foreach(var p in new[]{first,second})if(p!=null) {
                p.StandardInput.Close();
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));p.Dispose();
            }
            dir.Delete(true);
        }
    }
    static async Task Updates() {
        byte[] bytes=Encoding.ASCII.GetBytes("simulated replacement");
        string hash=Convert.ToHexString(SHA256.HashData(bytes));
        var version=new Version(0,17,0);
        string json=JsonSerializer.Serialize(new{tag_name="v0.18.0",prerelease=false,draft=false,assets=new[]{
            new{name="LagTrace.exe",browser_download_url=Release.Site+"/download/v0.18.0/LagTrace.exe",size=bytes.Length,digest="sha256:"+hash}}});
        var next=Release.Parse(json,version)!;
        var fix=json.Replace("v0.18.0","v0.17.3.1");
        var patch=new Version(0,17,3,1);
        Check(Release.Parse(fix,new Version(0,17,3))?.Version==patch&&
            Release.Parse(fix,patch)==null&&Release.Parse(fix,new Version(0,17,4))==null&&
            Release.Parse(json,patch)?.Version==next.Version,"four-part update ordering");
        Check(Release.Parse(fix.Replace("3.1","3.0"),version)==null&&
            Release.Parse(fix.Replace("3.1","3.01"),version)==null&&
            Release.Canonical(new Version(0,17,3,0))==new Version(0,17,3),"canonical version tags");
        Check(next.Version==new Version(0,18,0)&&Release.Parse(json,next.Version)==null&&Release.Parse(json,new Version(0,20,0))==null,"version guard");
        Check(Release.Parse(json.Replace("false","true"),version)==null,"preview guard");
        Check(!Release.TrustedRedirect(new("https://release-assets.githubusercontent.com.example.com/"))&&
            !Release.TrustedRedirect(new("http://objects.githubusercontent.com/"))&&Release.TrustedRedirect(new("https://release-assets.githubusercontent.com/")),"host guard");
        await Reject(()=>Task.FromResult(Release.Parse(json.Replace("github.com","example.com"),version)),"URL");
        await Reject(()=>Task.FromResult(Release.Parse(json.Replace(hash,"bad"),version)),"bad digest");
        var prefs=new UpdatePrefs();var now=DateTimeOffset.UtcNow;
        Check(prefs.Due(now)&&!(prefs with {Enabled=false}).Due(now)&&!(prefs with {Last=now}).Due(now.AddHours(23))&&
            !(prefs with {Skip="0.18.0"}).Show(next.Version,now)&&!(prefs with {Snooze=now.AddHours(1)}).Show(next.Version,now),"notification rules");
        var root=Directory.CreateTempSubdirectory("LagTraceUpdateTest");
        try {
            var current=Path.Combine(root.FullName,"LagTrace.exe");var stage=current+".download";
            File.WriteAllText(current,"old");
            await Reject(()=>next.VerifyCopy(new MemoryStream([0,1]),stage,default),"short");
            await Reject(()=>next.Replace(current,stage,_=>{},()=>false,default),"tampering");
            File.Delete(stage);
            await Reject(()=>next.VerifyCopy(new MemoryStream(new byte[bytes.Length]),stage,default),"checksum");
            File.Delete(stage);
            await next.VerifyCopy(new MemoryStream(bytes),stage,default);
            await Reject(()=>next.Replace(current,stage,_=>{},()=>true,default),"recording");
            await Reject(()=>next.Replace(current,stage,_=>throw new IOException(),()=>false,default),"restart failed");
            Check(File.ReadAllText(current)=="old","rollback");
            await next.Replace(current,stage,p=>Check(File.ReadAllBytes(p).SequenceEqual(bytes),"new bytes"),()=>false,default);
            Check(File.ReadAllText(current+".previous")=="old","backup");
        }finally {root.Delete(true);}
    }
}
