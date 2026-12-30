namespace LagTrace;

internal record BoxEvent(DateTimeOffset At,string Label,int Tone);
internal sealed record BoxAnalysis(string Title,string What,string Why,string Fix,BoxEvent[] Timeline) {
    public static BoxAnalysis Analyze(BoxTrace trace) {
        var end=trace.At;
        var samples=trace.Samples;
        var near=samples.Where(p=>p.At>=end.AddSeconds(-15)&&p.At<=end.AddSeconds(3)).ToArray();
        var lines=new List<BoxEvent>();
        var first=samples[0];
        lines.Add(new(first.At,$"CPU {first.Cpu:0}%   ·   RAM {first.Ram:0}%"+(first.Disk!=null?$"   ·   Disk {first.Disk:0}%":""),0));
        void Spike(Func<BoxPoint,double?> read,double limit,string label,string unit) {
            var candidates=samples.Where(p=>read(p)>=limit).ToArray();
            if(candidates.Length==0)return;
            var onset=candidates[0];
            var peak=candidates.MaxBy(read)!;
            lines.Add(new(onset.At,$"{label}   ·   {read(onset):0.#}{unit}",1));
            if(peak!=onset&&read(peak)>read(onset)*1.2)lines.Add(new(peak.At,$"{label} peaked at {read(peak):0.#}{unit}",1));
        }
        Spike(p=>p.DiskMs,35,"Disk latency"," ms");
        Spike(p=>p.Ram,90,"High memory use","%");
        Spike(p=>p.Cpu,95,"High CPU use","%");
        Spike(p=>p.Disk,95,"Disk busy","%");
        if(samples.FirstOrDefault(p=>p.Wan==-1) is {} timeout)lines.Add(new(timeout.At,"Internet probe received no reply",1));
        Spike(p=>p.Wan,150,"Internet ping"," ms");
        if(samples.FirstOrDefault(p=>p.Thermal) is {} hot)lines.Add(new(hot.At,"Thermal limit flag reported",1));
        if(samples.MaxBy(p=>p.Peak) is {Peak:>=50} hitch)
            lines.Add(new(hitch.At,$"{hitch.Game??"Game"}   ·   Frame time reached {hitch.Peak:0.#} ms",1));

        string title,what;
        bool crash=unchecked((uint)(trace.ExitCode??0)) is 0xC0000005 or 0xC0000409 or 0xC0000374 or
            0xC00000FD or 0xC000001D or 0xC0000094 or 0xE06D7363 or 0xE0434352;
        switch(trace.Kind) {
            case BoxKind.Stall:
                title="Application stall";
                what=$"{trace.App} stopped responding";
                lines.Add(new(end,what,2));
                if(trace.Recovered is {} resumed) {
                    what+=$" and responded again after about {(resumed-end).TotalSeconds:0.#} s.";
                    lines.Add(new(resumed,"Application recovered",3));
                } else what+=". Recovery has not been observed.";
                break;
            case BoxKind.Exit:
                title=crash?"Likely game crash":"Nonzero game exit";
                what=$"{trace.App} exited with code 0x{trace.ExitCode:X8}. "+(crash?"This status is consistent with an exception.":"The game may use this code for a normal exit.");
                lines.Add(new(end,$"{trace.App} exited   ·   0x{trace.ExitCode:X8}",2));break;
            case BoxKind.Gap:
                title="Monitoring gap";
                what=$"Samples stopped for {(trace.Recovered-end)?.TotalSeconds:0} s while Windows was awake. The monitor itself may have been delayed.";
                lines.Add(new(end,"Last sample before the gap",2));
                if(trace.Recovered is {} after)lines.Add(new(after,"Sampling resumed",3));break;
            default:
                title=trace.Kind switch {BoxKind.Restart=>"Restart detected",BoxKind.UnexpectedRestart=>"Unexpected restart",_=>"Recording interrupted"};
                what=trace.Kind switch {
                    BoxKind.UnexpectedRestart=>$"Windows logged event {trace.EventCode} near startup. The last saved readings are shown below.",
                    BoxKind.Restart=>"Windows restarted after this recording. An abnormal shutdown could not be confirmed.",
                    _=>"LagTrace did not finish its last recording. It may have been closed forcibly or interrupted."
                };
                lines.Add(new(end,"Last saved sample   ·   exact interruption time unknown",2));break;
        }
        string why,fix;
        if(trace.EventCode==1001) {
            why="Windows reported a bug check. The stop code can narrow down the cause.";
            fix="Check the bug check code in Windows Event Viewer and compare recent driver changes.";
        } else if(trace.EventCode==86) {
            why="Windows reported a critical thermal shutdown.";
            fix="Check cooling and airflow. Compare temperatures and clocks in Thermal Detective.";
        } else if(crash) {
            why=trace.ExitCode==unchecked((int)0xC0000005)?"The exit code suggests an access violation. It does not identify a faulty component.":"The status suggests an application exception. The faulting module is unknown.";
            fix="Check Reliability Monitor for the faulting module. Verify game files and retry with overlays disabled.";
        } else if(near.Any(p=>p.Ram>=90)&&near.Any(p=>p.DiskMs>=35)) {
            why="High RAM use and slow disk requests overlapped the event window. Paging could have contributed.";
            fix="Close a memory-heavy app and retry. Check hard faults and disk response time in Resource Monitor.";
        } else if(near.Any(p=>p.DiskMs>=35||p.Disk>=95)) {
            why="Storage delays or high disk activity may have held up the application.";
            fix="Pause large transfers, retry the workload and check Windows for disk retries.";
        } else if(near.Any(p=>p.Ram>=90)) {
            why="Little physical memory was available. Memory pressure is plausible.";
            fix="Check Task Manager for high memory use. Close unused apps and compare a second run.";
        } else if(near.Count(p=>p.Cpu>=95)>=2) {
            why="Repeated high CPU use may have delayed work on the foreground thread.";
            fix="Check for competing CPU jobs and repeat the test without them.";
        } else if(near.Any(p=>p.Thermal)&&trace.EventCode==null) {
            why="A thermal limit flag appeared. This alone cannot establish overheating or explain the event.";
            fix="Compare temperature, load and clock speed during the same task in Thermal Detective.";
        } else {
            why=trace.EventCode!=null?"Windows confirms an unclean shutdown. The readings cannot distinguish power loss from a system hang.":
                "The nearby readings do not isolate a cause.";
            fix=trace.Kind switch {
                BoxKind.Exit=>"Look up the game in Reliability Monitor at this time and check its own exit log.",
                BoxKind.Stall=>"Check Incident Replay for competing processes and compare another run.",
                _=>"Check Reliability Monitor and the Windows System log near the last sample for driver or hardware errors."
            };
        }
        return new(title,what,why,fix,lines.OrderBy(e=>e.At).ToArray());
    }

    public static BoxTrace Example() {
        var start=new DateTimeOffset(2026,1,1,21,42,11,TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026,1,1)));
        var points=Enumerable.Range(0,12).Select(i=>new BoxPoint(start.AddSeconds(i),26+i*2,i>=5?94:75,27,
            i>=3?59:4,i==6?186:14,false,"Example game")).ToArray();
        return new(Guid.Empty,BoxKind.Stall,points[7].At,points,"Example game",points[^1].At);
    }
}
