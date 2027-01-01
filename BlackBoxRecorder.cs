using Microsoft.Win32.SafeHandles;
namespace LagTrace;

internal sealed class BlackBoxRecorder {
    readonly List<BoxPoint> samples=[];
    public readonly BlackBoxStore Store;
    Guid session=Guid.NewGuid();
    BoxTrace? stall;
    DateTimeOffset? saved;
    SafeProcessHandle? game;
    ulong? lastAwake;
    [DllImport("kernel32.dll")] static extern bool QueryUnbiasedInterruptTime(out ulong time);
    public BlackBoxRecorder(BlackBoxStore store)=>Store=store;
    public void Track(GameTarget? target) {
        game?.Dispose();
        game=Store.Enabled&&target!=null?GameDetector.ObserveExit(target):null;
    }
    public void EndGame(GameRun run,bool exited) {
        using var handle=game;game=null;
        if(!exited||handle==null||run.ObservedTarget==null)return;
        GameExit(run.ObservedTarget.Name,GameDetector.ExitCode(handle),DateTimeOffset.Now,run.Data.TakeBoxSample(),run.SessionId);
    }
    internal void GameExit(string name,int? code,DateTimeOffset at,BoxGame extra=default,Guid? sessionId=null) {
        if(!Store.Enabled||code is null or 0 or 259)return;
        var recent=samples.Where(s=>s.At>=at.AddMinutes(-3)&&s.At<=at).ToArray();
        if(recent.Length==0)return;
        var p=recent[^1];
        if(extra!=default&&(at-p.At).TotalSeconds<=2)recent[^1]=p with {
            Game=name,SsdC=extra.SsdC??p.SsdC,CoreMax=extra.CoreMax??p.CoreMax,GpuHot=extra.GpuHot??p.GpuHot,CpuC=extra.CpuC??p.CpuC,GpuC=extra.GpuC??p.GpuC,Lan=extra.Lan??p.Lan,Wan=extra.Wan??p.Wan,
            Peak=extra.Peak>=(p.Peak??0)?extra.Peak:p.Peak,Thermal=extra.Thermal||p.Thermal
        };
        Store.Write(new(sessionId??Guid.NewGuid(),BoxKind.Exit,at,recent,name,ExitCode:code));
    }
    public void Capture(Frame frame,bool started,bool stalled,GameRun? run=null,ulong? awakeTicks=null) {
        if(!Store.Enabled)return;
        var at=frame.At;
        if(samples.Count>0&&at<samples[^1].At)Reset();
        var extra=run?.Data.TakeBoxSample()??default;
        var point=new BoxPoint(at,Math.Round(frame.Cpu,1),Math.Round(frame.Memory,1),frame.Disk,frame.Delays?.DiskMs,
            extra.Peak,extra.Thermal,run?.ObservedTarget?.Name,extra.CpuC,extra.GpuC,extra.Lan,extra.Wan,extra.CoreMax,extra.GpuHot,extra.SsdC);
        var before=samples.LastOrDefault();
        // Unbiased interrupt time excludes sleep and hibernation. A gap cannot prove a full PC freeze.
        ulong? awake=awakeTicks??(QueryUnbiasedInterruptTime(out var time)?time:null);
        bool gap=before!=null&&(at-before.At).TotalSeconds>=8&&lastAwake!=null&&awake>=lastAwake+80_000_000;
        lastAwake=awake;
        if(gap) {
            Store.Write(new(Guid.NewGuid(),BoxKind.Gap,before!.At,samples.ToArray(),Recovered:at));
            samples.Clear();
        }
        samples.RemoveAll(s=>s.At<at.AddMinutes(-3));
        if(samples.Count>=240)samples.RemoveAt(0);
        samples.Add(point);
        if(stall!=null&&(!stalled||started)) {
            bool same=!gap&&frame.State==Response.Ready&&frame.Pid==stallPid&&frame.Window==stallWindow&&frame.App==stall.App;
            EndStall(same?at:null);
        }
        if(started) {
            stallPid=frame.Pid;stallWindow=frame.Window;
            stall=new(Guid.NewGuid(),BoxKind.Stall,before?.At??at,samples.ToArray(),frame.App);
            Store.Write(stall);
        }
        if(started||gap||saved==null||((at-saved.Value).TotalSeconds>=5&&Store.Pending.IsCompleted)) {
            saved=at;
            Store.Write(new(session,BoxKind.Rolling,at,samples.ToArray()));
        }
    }
    int stallPid;
    nint stallWindow;
    public void EndStall(DateTimeOffset? recovered) {
        if(stall==null)return;
        if(recovered>=stall.At) {
            // Preserve the onset even when a long freeze has aged out of the rolling window.
            var tail=samples.Where(s=>s.At>stall.Samples[^1].At&&s.At<=recovered);
            Store.Write(stall with {Recovered=recovered,Samples=stall.Samples.Concat(tail.TakeLast(240-stall.Samples.Length)).ToArray()});
        }
        stall=null;
    }
    void Reset() {
        stall=null;saved=null;session=Guid.NewGuid();samples.Clear();lastAwake=null;
    }
    public void Stop() {
        Track(null);
        if(samples.Count>0)Store.Stop();
        Reset();
    }
}
