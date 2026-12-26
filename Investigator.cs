using System.Text.RegularExpressions;
namespace LagTrace;

public record Answer(string Title,string Detail,string More,Incident? Evidence=null);
public static class Investigator {
    // Local, retrieval-based intent matching. Keep the index lazy and facts separate from prompts.
    static readonly string[][] Intents=[
        ["why was my pc slow yesterday evening","what caused the last freeze","why did my computer freeze","show recent lag spikes","explain this stall","why was it unresponsive","when did my pc hang","what made my laptop stutter"],
        ["which app causes the most freezes","worst apps","which application freezes most often","top freezing programs","which app loses most time","most unreliable app"],
        ["is my ram enough for my workload","do i need more memory","memory pressure","is ram full","should i upgrade ram"],
        ["which app is leaking memory","possible memory leaks","memory growth","which program keeps growing","memory leak hunter"],
        ["did the latest windows update affect performance","what changed after the update","recent installations","recent software changes","driver updates"],
        ["did my fix work","is it better since my change","how is my test going","fix results"],
        ["how much time did i lose","lost time","how many seconds frozen","time wasted","weekly report","how many freezes"],
        ["what is using cpu in the background","resource waste","background processes","background apps wasting power"],
        ["any patterns","what repeats","similar freezes","recurring stalls","common issues"],
        ["is my disk slow","disk latency","paging reads","dpc interrupt driver latency","cpu queue","hidden delays","why is disk busy"],
        ["which apps conflict","app conflicts","which programs run badly together","bad combinations"],
        ["what is my startup time","how long to boot","slow startup"],
        ["is it getting slower","30 day trends","aging","slower over time"],
        ["am i about to freeze","early warning","prediction","risk of freezing"]
    ];
    static readonly HashSet<string> Skip=new("a an my me is are was it the for i to how why what this in of did with and do on pc computer laptop at any yesterday today evening morning last hour recently has you tell during".Split(' '));
    static string Normalize(string s)=>s switch{
        "ram"=>"memory","applications" or "programs" or "application" or "program" or "apps"=>"app",
        "freezing" or "freezes" or "frozen" or "froze" or "stall" or "stalls" or "hang" or "hanging" or "lagging" or "lag" or "stutter"=>"freeze",
        "slowest" or "slowdown" or "sluggish"=>"slow","leaks" or "leaking"=>"leak","updates"=>"update",_=>s};
    static string[] Tokens(string q)=>Regex.Matches(q.ToLowerInvariant(),@"[a-z0-9]+").Select(m=>m.Value)
        .Where(w=>!Skip.Contains(w)).Select(Normalize).Distinct().ToArray();
    static readonly Lazy<(int id,string[] words)[]> Index=new(()=>Intents.SelectMany((a,i)=>a.Select(q=>(i,Tokens(q)))).ToArray());
    static readonly Lazy<Dictionary<string,double>> Weights=new(()=>{
        var idx=Index.Value;
        return idx.SelectMany(r=>r.words).GroupBy(w=>w).ToDictionary(g=>g.Key,g=>Math.Pow(1+Math.Log((1d+idx.Length)/(1+g.Count())),2));
    });
    internal static int Intent(string q) {
        var words=Tokens(q);
        if(words.Length==0)return -1;
        var index=Index.Value;
        if(words.Contains("memory")&&words.Any(w=>w is "most" or "highest" or "largest")&&!words.Contains("leak"))return 14;
        if(words.Contains("memory")&&words.Contains("leak"))return 3;
        if(words.Contains("freeze")&&words.Any(w=>w is "soon" or "predict" or "will" or "about" or "risk"))return 13;
        if(words.Contains("update"))return 4;
        if(words.Contains("freeze")&&words.Contains("most")&&words.Contains("app"))return 1;
        if(words.Contains("freeze")&&words.Any(w=>w is "many" or "count"))return 6;
        if(words.Contains("freeze")&&words.All(w=>w is "freeze" or "slow" or "cause" or "caused" or "recent"))return 0;
        var weights=Weights.Value;
        double input=words.Sum(w=>weights.GetValueOrDefault(w,15));
        var best=index.Select(row=>(id:row.id,score:row.words.Where(words.Contains).Sum(w=>weights[w])/
            Math.Sqrt(input*row.words.Sum(w=>weights[w])))).MaxBy(p=>p.score);
        return best.score>=.46?best.id:-1;
    }
    public static Answer Ask(Engine e,string prompt,DateTimeOffset at) {
        var h=e.Data;
        string q=prompt.Trim().ToLowerInvariant();
        int id=Intent(q);
        var midnight=at.LocalDateTime.Date;
        var from=at.AddDays(-7);var to=at;
        string period="the last seven days";
        bool yesterday=q.Contains("yesterday")||q.Contains("last night");
        bool scoped=yesterday||q.Contains("today")||q.Contains("this morning")||q.Contains("last hour")||q.Contains("this evening");
        if(scoped) {
            DateTime d=midnight.AddDays(yesterday?-1:0);
            int begin=q.Contains("evening")||q.Contains("night")?18:q.Contains("morning")?6:0;
            from=new DateTimeOffset(d.AddHours(begin));to=new DateTimeOffset(d.AddHours(begin==6?12:24));
            if(q.Contains("last hour")){from=at.AddHours(-1);to=at.AddTicks(1);}
            period=$"{from.LocalDateTime:yyyy-MM-dd HH:mm} – {to.LocalDateTime:HH:mm}";
            if(id is not (0 or 1 or 6 or 9))return new("That time filter is unavailable","Try asking about freezes or lost time in this period.","Ask without a date for other topics.");
        }
        if(!scoped&&Regex.IsMatch(q,@"\b(monday|tuesday|wednesday|thursday|friday|saturday|sunday|ago|month|tomorrow)\b"))
            return new("Unsupported time range","Try today, yesterday evening or the last hour.","Local time is used.");
        var events=h.Events.Where(i=>!i.Manual&&i.Snapshot.At>=from&&i.Snapshot.At<to).OrderByDescending(i=>i.Snapshot.At).ToList();
        string? requested=h.Days.SelectMany(d=>d.Apps.Keys).Concat(events.Select(i=>i.Snapshot.App)).Distinct()
            .Where(s=>s.Length>=3&&Regex.IsMatch(q,@"\b"+Regex.Escape(s.ToLowerInvariant())+@"\b")).OrderByDescending(s=>s.Length).FirstOrDefault();
        if(requested!=null)events.RemoveAll(i=>!string.Equals(i.Snapshot.App,requested,StringComparison.OrdinalIgnoreCase));
        string scope=$"Saved stalls in {period}"+(requested==null?"":" for "+requested);
        var none=new Answer("No matching stall recorded",scope+".","Short pauses and time while monitoring was off can be missing.");
        switch(id) {
            case 0:
            case 9:{
                if(events.Count==0)return none;
                var latest=events[0];var why=Explanation.For(latest);
                var finding=why.Ranked.FirstOrDefault();
                if(id==9) {
                    var evidence=events.SelectMany(i=>Explanation.For(i).Ranked.Select(f=>(i,f)))
                        .FirstOrDefault(x=>x.f.Resource.Split(' ').Any(s=>q.Contains(s.ToLowerInvariant())));
                    if(evidence.i==null)return new("No matching pressure signal",scope+".","Use the incident replay to check counter availability.",latest);
                    latest=evidence.i;finding=evidence.f;
                }
                return new($"{latest.Snapshot.App}   ·   {latest.Seconds:0.0} s   ·   {latest.Snapshot.At.LocalDateTime:yyyy-MM-dd HH:mm}",
                    finding==null?why.Summary:$"{finding.Confidence} evidence. {finding.Evidence} {finding.Activity}",
                    $"{scope}   ·   {events.Count} found. "+(finding?.Action??why.Next),latest);
            }
            case 1:{
                if(events.Count==0)return none;
                var top=events.GroupBy(i=>i.Snapshot.App).OrderByDescending(g=>g.Count()).ThenByDescending(g=>g.Sum(i=>i.Seconds)).First();
                return new(top.Key,$"{top.Count()} of {events.Count} saved stalls   ·   {top.Sum(i=>i.Seconds):0.#} s total.",
                    $"{scope}. Frequent use affects counts. The foreground app may be waiting on something else.",top.First());
            }
            case 2:{
                var p=h.Fingerprint();
                int pressure=events.Count(i=>i.Snapshot.Memory>=93);
                return new(p.Memory==null?"Still learning memory demand":$"Usual upper range around {p.Memory:0}%",
                    $"{pressure} of {events.Count} saved stalls peaked at 93% RAM or more.",
                    "Check paging reads during slowdowns. Memory use alone cannot justify a RAM upgrade.");
            }
            case 3:{
                var g=e.GrowthList().FirstOrDefault(x=>x.Suspicious&&(requested==null||x.App==requested));
                return g==null?new("No sustained growth flagged","Needs at least 15 minutes with a stable process group.","This session only. A rising cache can resemble a leak."):
                    new(g.App,$"Private memory grew from {g.First:0} to {g.Last:0} MiB over {g.Minutes:0} min.","Repeat a fixed workload and check whether memory settles during idle time.");
            }
            case 4:{
                var c=h.Changes.LastOrDefault(x=>!q.Contains("windows")||x.Product=="Windows build");
                if(c==null)return new("No matching update recorded","The local inventory cannot reconstruct changes before its first scan.","Inspect the change timeline for Windows events.");
                var (a,b)=h.CompareChange(c);
                return new(c.Product+"   ·   "+c.Kind,$"{a.Checked} checks before and {b.Checked} after detection.",
                    Math.Min(a.Checked,b.Checked)<60?"More comparable observations are needed.":$"Mean CPU {a.Cpu:0.#}% → {b.Cpu:0.#}%. Timing cannot prove an update caused a change.");
            }
            case 5:return h.Fix is {} test?new(test.Result(),test.App+"   ·   "+test.Change,$"{test.Before.Checks} checks before, {test.After.Checks} after."):
                new("No active comparison","Start one in Did my fix work?","Use the same app and power source.");
            case 6:{
                if(events.Count==0)return none;
                return new($"{events.Sum(i=>i.Seconds):0.#} seconds across {events.Count} saved stalls",scope+".","Only retained events are counted. Elapsed time is estimated.",events[0]);
            }
            case 7:return e.WasteList().FirstOrDefault() is {} w?new(w.App,$"At least {w.Cpu:0.#}% mean CPU over {w.Checks} checks outside focus.","Check whether the work was intentional."):
                new("No sustained background cost flagged","Monitoring this session only.","A minimum of 600 observed checks is required.");
            case 8:return h.Families().FirstOrDefault() is {} g1?new(g1.Key.App,$"{g1.Count()} similar stalls   ·   {g1.Key.Load}   ·   {g1.Key.Shape}","Matching profiles do not establish a common cause.",g1.First()):new("No repeating profile","Waiting for two comparable incidents.","Manual marks are excluded.");
            case 10:return h.Conflicts().FirstOrDefault() is {} pair?new(pair.App+" + "+pair.Other,$"{pair.With.Rate():0.#} stalls/h together and {pair.Without.Rate():0.#} without the peer.","Repeat the task under comparable conditions."):new("No supported app conflict","Need observed time both with and without the peer.","Use Patterns to review the evidence.");
            case 11:return h.Boots.LastOrDefault() is {} startup?new(startup.Ready is int s?$"Settled by {s} seconds after boot":"No steady interval captured",$"Observed from second {startup.First} to {startup.Last}.","Based on 20 stable checks."):new("No startup captured","Monitoring needs to begin in the first five minutes.","See Startup detective.");
            case 12:{
                var d=DateOnly.FromDateTime(midnight);
                var a=Period.Of(h.Days.Where(x=>x.Date<d.AddDays(-14)));
                var b=Period.Of(h.Days.Where(x=>x.Date>=d.AddDays(-14)));
                return new(a.Rate!=null&&b.Rate!=null?$"{a.Rate:0.#} → {b.Rate:0.#} stalls/h":"Still collecting a 30-day comparison","Earlier and recent 15-day windows.","Workload differences affect this comparison.");
            }
            case 13:return e.Risk is {} warning?new(warning.Signal,$"Seen before {warning.Repeats} of {warning.Eligible} recorded stalls.","A repeat is possible, not certain."):new("No active warning","Models need repeated precursors and enough normal comparisons.","Brief freezes can still happen.");
            case 14:return e.LargestMemory() is {} largest?new(largest.App,$"{largest.MiB:0.#} MiB of private committed memory in the latest scan.","Largest observed process group. This includes nonresident memory."):new("No recent memory scan","Wait for a process memory reading.","Memory scans run every 30 seconds while monitoring.");
            default:return new("I couldn't match that question","Try “Why was my PC slow yesterday evening?” or “Which app freezes most?”","I use recorded local measurements and a limited set of English topics.");
        }
    }
}
