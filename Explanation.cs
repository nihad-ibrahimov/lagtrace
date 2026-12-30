using System.Globalization;
using System.Text;

namespace LagTrace;

public record Finding(string Resource,string Confidence,string Evidence,string Activity,string Action,int Score,
    double? Before,double Peak,double? After,string Context);
public record Explanation(string Summary,string Next,Finding[] Ranked,string Scope) {
    static string Name(int metric)=>metric switch{0=>"CPU",1=>"Memory",_=>"Disk"};
    static double? Read(Frame f,int metric)=>metric switch{0=>f.Cpu,1=>f.Memory,_=>f.Disk};
    public static Explanation For(Incident item) {
        if(item.Marked&&item.Replay is {} mark) {
            var samples=mark.Samples;
            var missed=samples.Count(f=>f.State==Response.Timeout);
            var cpu=samples.Max(f=>f.Cpu);var mem=samples.Max(f=>f.Memory);var disk=samples.Max(f=>f.Disk);
            var markedScope=$"Samples up to your mark   {samples.Length}   ·   Missed checks   {missed}\nPeaks    CPU {cpu:0.#}%    ·    Memory {mem:0.#}%    ·    Disk {(disk==null?"unavailable":$"{disk:0.#}%")}";
            string title=mem>=93?"Memory was nearly full":disk>=90?"Disk activity peaked near capacity":cpu>=88?"High CPU activity in the last minute":
                missed>0?"A window missed a response check":"No clear pressure in the sampled window";
            return new(title,"Scrub the timeline near the slowdown. Brief pauses can fall between samples. A mark does not add a measured stall.",[],markedScope);
        }
        var trace=item.Replay;
        Frame[] data=trace?.WithPeak(item.Snapshot)??[item.Snapshot];
        var first=trace?.First??item.Snapshot.At;
        var end=trace?.Last??first;
        var before=data.Where(x=>x.At<first&&x.State==Response.Ready).ToArray();
        var during=data.Where(x=>x.At>=first&&x.At<=end&&x.State==Response.Timeout).ToArray();
        var after=data.Where(x=>x.At>end&&x.State==Response.Ready).ToArray();
        var scope=trace==null?"Only a snapshot is available. Timing evidence is limited.":
            $"{before.Length} responsive samples before   ·   {during.Length} missed   ·   {after.Length} responsive after";
        var normal=trace?.Normal??Profile.Empty;
        var findings=new List<Finding>();
        for(int k=0;k<3;k++) {
            double? typical=k switch{0=>normal.Cpu,1=>normal.Memory,_=>normal.Disk};
            double hard=k switch{0=>88,1=>93,_=>90};
            double margin=k switch{0=>23,1=>9,_=>30};
            double floor=k switch{0=>40,1=>85,_=>45};
            var previous=before.Select(x=>Read(x,k)).OfType<double>().Order().ToArray();
            double? local=previous.Length>=5?previous[previous.Length/2]:null;
            var reference=typical??local;
            double limit=reference.HasValue?Math.Min(hard,Math.Max(floor,reference.Value+margin)):hard;
            var available=during.Where(x=>Read(x,k)!=null).ToArray();
            var hits=available.Where(x=>Read(x,k)>=limit).ToArray();
            if(hits.Length==0)continue;
            var peak=hits.MaxBy(x=>Read(x,k))!;
            double peakLevel=Read(peak,k)!.Value;
            var later=after.Select(x=>Read(x,k)).OfType<double>().ToArray();
            bool settled=later.Length>=2&&later.Take(5).Average()<limit-4;
            bool elevated=reference!=null&&peakLevel-reference>=margin;
            bool sustained=hits.Length>=2&&hits.Length*2>=available.Length;
            bool common=reference>=limit-4||local>=limit-4;
            bool brief=available.Length>=3&&hits.Length==1;
            int score=(peakLevel>=hard?2:1)+(sustained?2:0)+(elevated?2:0)+(settled?1:0)-(common?2:0)-(brief?2:0);
            string confidence=score>=6&&sustained&&settled&&local.HasValue&&!common?"Strong":score>=4&&!brief&&!common?"Moderate":"Limited";
            string context=$"{Name(k)} was high in {hits.Length} of {available.Length} readings. ";
            if(typical.HasValue)context+=$"Your usual upper range is about {typical:0}%. ";
            if(common)context+="High readings also occurred outside this stall. ";
            string evidence=$"{Name(k)} peaked at {peakLevel:0.#}% during the stall. "+context;
            if(local.HasValue)evidence+=$"Median before the stall was {local:0}%. ";
            double? recovery=later.Length>=2?later.Take(5).Average():null;
            if(recovery!=null)evidence+=$"Afterwards it averaged {recovery:0.#}% over {Math.Min(5,later.Length)} checks.";
            string activity="";
            var leader=k==0?peak.Top.MaxBy(a=>a.Cpu):k==2?peak.Top.MaxBy(a=>a.Io):null;
            if(k==0&&leader?.Cpu>=3)activity=$"{leader.Name} used {leader.Cpu:0.#}% of total CPU at the peak.";
            if(k==2&&leader?.Io>=1) {
                var earlier=before.Where(f=>(first-f.At).TotalSeconds<=6&&f.Top.Any(a=>a.Name==leader.Name&&a.Io>=1)).FirstOrDefault();
                activity=$"{leader.Name} moved {leader.Io:0.#} MiB/s at the peak. ";
                if(earlier!=null)activity+=$"Activity was also visible {(first-earlier.At).TotalSeconds:0.#} s before the first miss. ";
                activity+="I/O can include network traffic.";
            }
            string action=k switch {
                0=>"Wait for CPU-heavy work to finish. Repeat the same action and compare.",
                1=>"Save your work, close unused tabs or apps, then repeat the same action.",
                _=>"Check for a file transfer or sync job. If safe, pause it briefly and repeat the same action."
            };
            findings.Add(new(Name(k),confidence,evidence.Trim(),activity,action,score,local,peakLevel,recovery,context.Trim()));
        }
        findings.AddRange(Detector.Hidden(before,during,after));
        var ranked=findings.OrderByDescending(x=>x.Score).ToArray();
        string summary=ranked.Length==0?"No clear resource bottleneck":
            ranked[0].Confidence=="Limited"?"Possible pressure, limited evidence":
            ranked.Length>1&&ranked[0].Score==ranked[1].Score?"Several resources were busy together":
            ranked[0].Resource+(ranked[0].Resource is "CPU" or "Memory" or "Disk"?" pressure":"")+" is the strongest clue";
        string next=ranked.Length==0?"The foreground app missed checks. Try the same action in that app again. If only that app stalls, check its extensions or updates.":
            ranked[0].Action;
        if(ranked.Length==0&&during.Length>0) {
            scope+=$"\nPeak readings    CPU {during.Max(f=>f.Cpu):0.#}%    ·    Memory {during.Max(f=>f.Memory):0.#}%";
            if(during.Max(f=>f.Disk) is double disk)scope+=$"    ·    Disk {disk:0.#}%";
        }
        if(during.All(f=>f.Disk==null))scope+="   ·   Disk unavailable";
        if(data.Zip(data.Skip(1),(a,b)=>(b.At-a.At).TotalSeconds).Any(t=>t>2.5))
            scope+="\nThe recording has gaps. Only retained samples are shown.";
        return new(summary,next,ranked,scope);
    }

    // Only allow fixed vocabulary and counters. Never copy arbitrary app names, notes,
    // labels, time stamps, file names, inventory entries or process IDs to a report.
    public static string Report(Incident item) {
        var analysis=For(item);
        var text=new StringBuilder("LagTrace   /   Redacted incident report\n");
        text.AppendLine(item.Marked?"User-reported lag. Duration unknown.":FormattableString.Invariant($"Estimated stall duration  {item.Seconds:F2} s"));
        text.AppendLine(analysis.Summary);
        text.AppendLine(analysis.Scope);
        if(FreezeAutopsy.Desktop(item,analysis) is {} autopsy) {
            // Only numeric data and fixed labels belong in shared reports.
            text.AppendLine("Freeze Autopsy   |   Before (median)   |   During (peak)   |   After (median)");
            foreach(var row in autopsy.Rows) {
                string Format(double? n)=>n.HasValue?n.Value.ToString("0.##",CultureInfo.InvariantCulture)+row.Unit:"N/A";
                text.AppendLine($"{row.Label}   |   {Format(row.Before)}   |   {Format(row.During)}   |   {Format(row.After)}");
            }
        }
        foreach(var reason in analysis.Ranked)
            text.AppendLine($"{reason.Resource}   |   {reason.Confidence} evidence   |   {reason.Evidence}");
        text.AppendLine("Activity during a stall cannot establish its cause.");
        text.AppendLine("Next check   "+analysis.Next);
        text.AppendLine((item.Marked?"\nSeconds from user mark":"\nSeconds from first miss")+"   |   Response   |   CPU %   |   Memory %   |   Disk %");
        var first=item.Replay?.First??item.Snapshot.At;
        foreach(var f in item.Replay?.WithPeak(item.Snapshot)??[item.Snapshot]) {
            string disk=f.Disk?.ToString("F1",CultureInfo.InvariantCulture)??"N/A";
            text.AppendLine(FormattableString.Invariant($"{(f.At-first).TotalSeconds,8:F2}   |   {f.State,-8}   |   {f.Cpu,5:F1}   |   {f.Memory,5:F1}   |   {disk}"));
        }
        return text.ToString();
    }
}
