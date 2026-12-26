namespace LagTrace;

public partial class MainWindow {
    static string CountText(int n,string word)=>$"{n} {word}"+(n==1?"":"s");
    static string When(DateTimeOffset at)=>at.ToLocalTime().ToString("MMM d  ·  HH:mm",System.Globalization.CultureInfo.InvariantCulture);
    static string Observation(Exposure x)=>$"{x.Stalls} stalls   /   {TimeLost(x.Checks)} observed";
    void Lead(Section page,string title,string hint) {
        OpenSection(page,Insights,title,hint);
        var back=Small("←  Insights",()=>ShowPage(Insights));
        back.HorizontalAlignment=HorizontalAlignment.Left;
        back.Margin=new(0,0,0,12);Other.Children.Add(back);
    }
    void Item(Panel parent,string title,string hint,string? button=null,Action? go=null,Brush? color=null) {
        var row=new DockPanel{Margin=new(0,10,0,10)};
        if(button!=null&&go!=null) {
            var open=Small(button,go);
            open.Margin=new(12,0,0,0);DockPanel.SetDock(open,Dock.Right);row.Children.Add(open);
        }
        var lines=new StackPanel();
        lines.Children.Add(Text(title,15,color??Ink,true));
        if(hint.Length!=0) {
            var sub=Text(hint,13,Slate);sub.Margin=new(0,3,0,0);lines.Children.Add(sub);
        }
        row.Children.Add(lines);parent.Children.Add(row);
    }
    void Tiles(Panel parent,params (string label,string value,Brush color)[] data) {
        var grid=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Margin=new(0,9,0,6)};
        foreach(var (label,value,color) in data) {
            var col=new StackPanel();
            col.Children.Add(Text(label,12,Slate));
            col.Children.Add(Text(value,21,color,true));grid.Children.Add(col);
        }
        parent.Children.Add(grid);
    }
    void RefreshInsights() {
        if(currentPage!=Insights||section!=Section.Main||BackgroundOnly)return;
        Other.Children.Clear();ShowInsights();
    }
    void ShowInsights() {
        var h=engine.Data;
        TitleText.Text="Insights";
        Subtitle.Text="Find recurring freezes, test a change and follow performance over time.";
        var groups=h.Families().ToList();
        var links=h.Patterns().OrderByDescending(x=>x.Incidents).ToList();
        var pairs=h.Conflicts().ToList();
        var first=groups.FirstOrDefault();
        var tools=new DockPanel{Margin=new(0,0,0,12)};
        var more=Small("All tools  →",ShowTools);DockPanel.SetDock(more,Dock.Right);tools.Children.Add(more);
        var ask=Small("Ask about this PC  →",ShowAsk);ask.Foreground=Accent;ask.HorizontalAlignment=HorizontalAlignment.Left;
        tools.Children.Add(ask);Other.Children.Add(tools);
        var main=Card("Recurring freezes");
        if(engine.Risk is {} risk)Item(main,$"{risk.Signal} resembles an earlier slowdown",
            $"Seen before {risk.Repeats} of {risk.Eligible} recent stalls in {risk.App}. A stall is not certain.",color:Chart.Colors[2]);
        Tiles(main,("Freeze fingerprints",groups.Count.ToString(),Accent),
            ("Activity patterns",links.Count.ToString(),Chart.Colors[1]),("App conflicts",pairs.Count.ToString(),Chart.Colors[2]));
        if(first!=null)Item(main,$"{first.Key.App}    ·    {CountText(first.Count(),"similar stall")}",
            $"{first.Key.Load}   ·   {first.Key.Shape}   ·   {first.Key.Length}   ·   Last seen {When(first.First().Snapshot.At)}","Explore patterns  →",ShowPatterns);
        else Item(main,"Learning from your next stalls","Two stalls with a similar profile can form a group.","How it works  →",ShowPatterns);
        if(links.FirstOrDefault() is {} top)Item(main,$"{top.Other} was busy during {top.Incidents} of {top.Total} {top.App} stalls",
            $"Busy during {top.Usual*100:0}% of responsive checks. This overlap alone cannot confirm the cause.",color:Accent);
        var test=Card("Did my fix work?");
        if(h.Fix is {} study)Item(test,study.Result(),$"{study.App}   ·   {study.Change}   ·   {TimeLost(study.After.Checks)} since the change","Review test  →",()=>ShowFix(),Accent);
        else Item(test,"Try one change at a time","Compare the same foreground app on the same power source.","Set up a test  →",()=>ShowFix());
        var other=Card("This PC");
        Item(other,"30-day trends",$"{CountText(h.Days.Count,"day")} observed   ·   Launch time, memory and stall rate","View trends  →",ShowTrends);
        Item(other,"Power & recovery","CPU speed, GPU activity and recent Windows errors","Inspect device  →",ShowDevice);
    }
    void Related(Incident i) {
        var key=i.Key??Signature.From(i);
        var family=engine.Data.Families().FirstOrDefault(g=>g.Key==key);
        var follow=Card("Freeze fingerprint");
        string description=$"{key.App}   ·   {key.Load}   ·   {key.Shape}   ·   {key.Length}";
        if(family==null)Item(follow,"No matching stall yet",description,"All patterns  →",ShowPatterns);
        else Item(follow,$"{CountText(family.Count()-1,"other matching stall")} in seven days",description,"Compare matches  →",()=>ShowGroup(key),Accent);
        var link=engine.Data.Patterns().FirstOrDefault(p=>p.App==key.App);
        if(link!=null)Item(follow,$"{link.Other} was also busy during {link.Incidents} of {link.Total} stalls",
            $"It was busy in {link.Usual:P0} of responsive checks. Try the same task with that process idle.");
        if(i.Snapshot.Power!=0||i.Snapshot.Frequency!=null) {
            var f=i.Snapshot;
            var mhz=f.Frequency is double rate?$"   ·   {rate:0} MHz":"";
            follow.Children.Add(Text(Signals.Power(f.Power)+(f.Saver?"   ·   Energy saver":"")+mhz,13,Slate));
        }
        Item(follow,"Did my fix work?","Measure this app again after changing one thing.",
            engine.Data.Fix==null?"I've applied a fix":"Review test  →",()=>ShowFix(i));
    }
    void ShowGroup(Signature key) {
        Lead(Section.Patterns,"Matching freezes","Compare the recorded stalls in this fingerprint.");
        var group=Card(key.App,key.Load+"   ·   "+key.Shape+"   ·   "+key.Length);
        var matches=engine.Data.Families().FirstOrDefault(g=>g.Key==key);
        if(matches==null){group.Children.Add(Text("These events are no longer available."));return;}
        foreach(var i in matches) {
            var f=i.Snapshot;
            Item(group,$"{When(f.At)}   ·   {i.Seconds:0.0} s",
                $"CPU {f.Cpu:0}%   ·   RAM {f.Memory:0}%   ·   Disk {(f.Disk.HasValue?$"{f.Disk:0}%":"—")}   ·   {Signals.Power(f.Power)}","Why?",()=>ShowWhy(i));
        }
    }
    void ShowPatterns() {
        Lead(Section.Patterns,"Patterns","The past seven days. Similar events and overlapping activity are clues, not diagnoses.");
        var h=engine.Data;
        var families=Card("Freeze fingerprints","Matches use the same app, type of pressure, timing profile and duration range. Older snapshots form separate groups.");
        var groups=h.Families().ToList();
        if(groups.Count==0)families.Children.Add(Text("Waiting for a second similar stall.",14));
        foreach(var group in groups) {
            var key=group.Key;
            Item(families,$"{key.App}    ·    {CountText(group.Count(),"stall")}",$"{key.Load}   ·   {key.Shape}   ·   {key.Length}   ·   Latest {When(group.First().Snapshot.At)}","View group  →",()=>ShowGroup(key));
        }
        var busy=Card("Pattern detective","Compares busy processes at stall confirmation with normal activity in the same foreground app. Requires three repeats and 120 responsive checks.");
        var links=h.Patterns().OrderByDescending(x=>x.Incidents).Take(10).ToList();
        if(links.Count==0)busy.Children.Add(Text("No repeated activity stands out yet.",14));
        foreach(var row in links)Item(busy,$"{row.Other} was busy in {row.Incidents} of {row.Total} stalls in {row.App}",
            $"Also busy during {row.Usual*100:0}% of responsive checks. Repeat the same task while {row.Other} is idle.");
        var conflicts=Card("App conflict detector","Compares at least five minutes with and without a second previously focused app running. Other work can affect these rates.");
        var pairs=h.Conflicts().Take(10).ToList();
        if(pairs.Count==0)conflicts.Children.Add(Text("No app pair has enough evidence of a higher stall rate.",14));
        foreach(var p in pairs) {
            Item(conflicts,$"{p.App} in focus   +   {p.Other} running",
                $"With {p.Other}    {p.With.Rate():0.#} stalls/h   ·   {Observation(p.With)}\nWithout it    {p.Without.Rate():0.#} stalls/h   ·   {Observation(p.Without)}");
        }
    }
    void ShowFix(Incident? selected=null) {
        Lead(Section.Fix,"Did my fix work?","Compare the same app and power source. Repeat similar work and change one thing at a time.");
        var h=engine.Data;
        if(h.Fix is {} study) {
            var panel=Card(study.Change,$"{study.App}   ·   {Signals.Power(study.Power)}   ·   Started {When(study.Start)}");
            var a=study.Before;var b=study.After;
            string Rate(Exposure x)=>x.Checks<900?"Learning":$"{x.Rate():0.#} / h";
            Tiles(panel,("Before",Rate(a),Ink),("After",Rate(b),Accent));
            panel.Children.Add(Text(study.Result(),17,Accent,true));
            if(b.Checks<900) {
                panel.Children.Add(new ProgressBar{Minimum=0,Maximum=900,Value=b.Checks,Height=5,Margin=new(0,10,0,6),Foreground=Accent,Background=tint,BorderThickness=new(0)});
                panel.Children.Add(Text($"Use {study.App} on {Signals.Power(study.Power).ToLowerInvariant()} for about {TimeLost(900-b.Checks)} more to reach the minimum.",13,Slate));
            }
            Item(panel,"Baseline",Observation(a));
            Item(panel,"Since the change",Observation(b));
            panel.Children.Add(Text("Allow at least 15 minutes on each side and five stalls overall. A rate difference cannot prove what caused it. This test expires after seven days.",13,Slate));
            var actions=new StackPanel{Orientation=Orientation.Horizontal,Margin=new(0,13,0,0)};
            actions.Children.Add(Small("Refresh",()=>ShowFix()));
            var stop=Small("End test…",()=>{
                if(MessageBox.Show(this,"Remove this comparison and its note? Recorded incidents will stay.","End test",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                h.Fix=null;Persist();ShowFix();
            });
            stop.Margin=new(8,0,0,0);actions.Children.Add(stop);panel.Children.Add(actions);
            return;
        }
        var targets=h.Days.SelectMany(d=>d.Apps.Keys).Distinct().Where(s=>s!="LagTrace")
            .SelectMany(s=>Enumerable.Range(0,3).Select(n=>(App:s,Power:n,Before:h.Baseline(s,n))))
            .Where(x=>x.Before.Checks>0).OrderByDescending(x=>x.Before.Stalls).ThenByDescending(x=>x.Before.Checks).ToList();
        var card=Card("Choose a baseline","Use at least 15 minutes of foreground time spread over three five-minute intervals. One comparison runs at a time.");
        if(targets.Count==0){card.Children.Add(Text("Use an app while monitoring to start building a baseline."));return;}
        var change=new TextBox{MaxLength=90,Padding=new(10,8,10,8),Margin=new(0,7,0,10)};
        System.Windows.Automation.AutomationProperties.SetName(change,"What did you change?");
        card.Children.Add(Text("What did you change?   ·   Optional, stored locally",13,Slate));card.Children.Add(change);
        foreach(var target in targets.OrderByDescending(x=>x.App==selected?.Snapshot.App&&x.Power==selected.Snapshot.Power)) {
            bool ready=target.Before.Checks>=900&&target.Before.Blocks>=3;
            Item(card,target.App+"    ·    "+Signals.Power(target.Power),Observation(target.Before)+(ready?"":"   ·   Learning"),
                ready?"Start test":null,()=>{
                    h.Fix=new(target.App,target.Power,DateTimeOffset.UtcNow,string.IsNullOrWhiteSpace(change.Text)?"My change":change.Text.Trim(),h.Baseline(target.App,target.Power),new());
                    Persist();ShowFix();
                });
        }
    }
}
