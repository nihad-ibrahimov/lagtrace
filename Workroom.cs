namespace LagTrace;

public partial class MainWindow {
    void ToolPage(Section page,string title,string hint) {
        OpenSection(page,Insights,title,hint);
        var back=Small("←  All tools",ShowTools);
        back.HorizontalAlignment=HorizontalAlignment.Left;back.Margin=new(0,0,0,12);Other.Children.Add(back);
    }
    Button Control(Panel p,string name,Action go,bool primary=false) {
        var b=ActionButton(name,go,primary);
        b.HorizontalAlignment=HorizontalAlignment.Left;b.Margin=new(0,8,9,0);p.Children.Add(b);return b;
    }
    void ShowTools() {
        Lead(Section.Tools,"All tools","Choose a local check or compare two runs. Online checks are optional.");
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new());grid.ColumnDefinitions.Add(new());Other.Children.Add(grid);
        void Column(int n,string title,(string name,string hint,Action go)[] entries) {
            var content=new StackPanel();
            content.Children.Add(Text(title,17,Ink,true));
            foreach(var (name,hint,go) in entries) {
                var button=ActionButton(name+"  →",go);
                button.Foreground=Accent;button.HorizontalAlignment=HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment=HorizontalAlignment.Left;
                button.Margin=new(0,16,0,5);content.Children.Add(button);
                content.Children.Add(Text(hint,13,Slate));
            }
            var card=new Border{Style=(Style)Resources["Card"],Child=content,Margin=new(n==0?0:6,0,n==0?6:0,0)};
            Grid.SetColumn(card,n);grid.Children.Add(card);
        }
        Column(0,"Investigate",[
            ("Ask about this PC","English questions with local evidence.",ShowAsk),
            ("Memory & background","Memory growth, background CPU and early warnings.",ShowResources),
            ("Hidden delays","Disk response, DPCs, interrupts, CPU queue and paging.",ShowCounters),
            ("Network","Connection, Wi-Fi and optional latency tests.",ShowNetwork)]);
        Column(1,"Compare",[
            ("A/B performance lab","Measure two versions of the same task.",ShowLab),
            ("Startup detective","Early activity and time until a steady interval.",ShowBoot),
            ("Change timeline","Updates, errors and stalls in time order.",ShowTimeline),
            ("Weekly health report","Time lost, recurring trouble and a next step.",ShowWeek)]);
    }
    void ShowAsk() {
        Lead(Section.Ask,"Ask about this PC","Local answers from recorded measurements. English questions only. Nothing is sent or saved.");
        var box=Card("What would you like to investigate?");
        var dock=new DockPanel{Margin=new(0,13,0,2)};
        var input=new TextBox{MaxLength=200,VerticalContentAlignment=VerticalAlignment.Center,Padding=new(10,9,10,9)};
        System.Windows.Automation.AutomationProperties.SetName(input,"Question");
        var response=new StackPanel();
        void Ask(string question) {
            if(string.IsNullOrWhiteSpace(question))return;
            input.Text=question;
            var result=Investigator.Ask(engine,question,DateTimeOffset.Now);
            response.Children.Clear();
            var lines=new StackPanel();
            lines.Children.Add(Text(result.Title,18,Accent,true));
            Item(lines,result.Detail,result.More);
            if(result.Evidence!=null)Control(lines,"Inspect evidence  →",()=>ShowWhy(result.Evidence));
            response.Children.Add(new Border{Style=(Style)Resources["Card"],Child=lines});
        }
        var submit=ActionButton("Ask",()=>Ask(input.Text),true);
        input.KeyDown+=(_,ev)=>{if(ev.Key==Key.Enter){Ask(input.Text);ev.Handled=true;}};
        submit.Margin=new(9,0,0,0);DockPanel.SetDock(submit,Dock.Right);dock.Children.Add(submit);dock.Children.Add(input);
        box.Children.Add(dock);
        var suggestions=new WrapPanel();
        foreach(string q in new[]{"Why did my PC freeze?","Which app freezes most?","Any memory leaks?","Did my fix work?","Why was it slow yesterday evening?"})
            Control(suggestions,q,()=>Ask(q));
        box.Children.Add(suggestions);Other.Children.Add(response);input.Focus();
    }
    void ShowResources() {
        ToolPage(Section.Resources,"Memory & background","Session readings. A pause or a long gap resets process tracking. Reopen for new measurements.");
        var growth=Card("Memory leak hunter","Private committed memory sampled every 30 seconds. Rising use can also mean a cache or more work.");
        if(engine.LargestMemory() is {} largest)growth.Children.Add(Text($"Largest observed group   ·   {largest.App}   ·   {largest.MiB:0.#} MiB",14,Accent,true));
        var items=engine.GrowthList().Take(6).ToArray();
        if(items.Length==0)growth.Children.Add(Text("Waiting for two memory readings. A warning needs at least 15 minutes.",14));
        foreach(var g in items)Item(growth,g.App+"    ·    "+(g.Suspicious?"Sustained growth":"Observing"),
            $"{g.First:0.#} → {g.Last:0.#} MiB   ·   {g.Minutes:0.#} min"+(g.Suspicious?"   ·   Check whether memory falls after the task ends.":""),
            color:g.Suspicious?Chart.Colors[2]:Ink);
        var waste=Card("Background activity","Estimated lower bound from top processes outside focus. Audio playback, backups and protection can be intentional.");
        var costs=engine.WasteList().Take(6).ToList();
        if(costs.Count==0)waste.Children.Add(Text("No app above 3% average CPU over ten minutes outside focus.",14));
        foreach(var c in costs)Item(waste,c.App,$"At least {c.Cpu:0.#}% average CPU   ·   {TimeLost(c.Checks)} outside focus");
        var warn=Card("Early warnings","Looks for sustained conditions seen just before three or more stalls in the same app. Alerts are limited to one every 30 minutes.");
        warn.Children.Add(Text(engine.Risk is {} risk?$"{risk.App}   ·   {risk.Signal}   ·   matched {risk.Repeats} of {risk.Eligible} lead-ups.":"No repeated precursor active.",14));
        var toggle=Control(warn,"",()=>{});
        void Caption()=>toggle.Content=engine.Data.EarlyAlerts?"Disable early alerts":"Enable early alerts";
        toggle.Click+=(_,_)=>{engine.Data.EarlyAlerts=!engine.Data.EarlyAlerts;Caption();Persist();};Caption();
        warn.Children.Add(Text("Desktop alerts must also be enabled in Settings.",12,Slate));
        Control(Other,"Refresh",ShowResources);
    }
    void ShowForecast(Warning r) {
        if(alert!=null)return;
        string msg=$"{r.Signal} rose before {r.Repeats} of {r.Eligible} previous stalls in {r.App}. Save work if needed.";
        if(tray?.Visible==true){tray.ShowBalloonTip(4000,"LagTrace · Early warning",msg,System.Windows.Forms.ToolTipIcon.Info);return;}
        if(BackgroundOnly)return;
        var bounds=SystemParameters.WorkArea;
        var body=new StackPanel();body.Children.Add(Text("LagTrace   ·   Early warning",15,Chart.Colors[2],true));
        body.Children.Add(Text(msg,13,Ink));
        var popup=new Window{ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,ShowInTaskbar=false,
            ResizeMode=ResizeMode.NoResize,Width=350,Height=120,Left=bounds.Right-376,Top=bounds.Bottom-144,
            Content=new Border{Background=(Brush)Resources["Surface"],Padding=new(16),Child=body}};
        alert=popup;popup.Closed+=(_,_)=>{alert=null;alertTimeout.Stop();};popup.Show();alertTimeout.Start();
    }
    void ShowCounters() {
        ToolPage(Section.Tools,"Hidden delays","Latest available readings from Windows. These counters cannot name a faulty driver.");
        AddDelays(engine.Frames.TakeLast(60).ToArray(),"Recent minute");
        var h=engine.Data.Events.LastOrDefault(i=>!i.Manual&&i.Replay!=null);
        if(h!=null)Control(Other,"Explain latest stall  →",()=>ShowWhy(h));
        Control(Other,"Refresh",ShowCounters);
    }
    void ShowLatency(Incident item) {
        var t=item.Replay!;
        var rows=t.WithPeak(item.Snapshot).Where(f=>item.Marked||f.At>=t.First&&f.At<=t.Last).ToArray();
        if(rows.Any(x=>x.Delays!=null))AddDelays(rows,"Hidden delays");
    }
    void AddDelays(Frame[] rows,string title) {
        var panel=Card(title,"Peak of available readings. A dash means Windows did not supply the counter.");
        string Value(Func<Latency,double?> select,string suffix) {
            var v=rows.Where(f=>f.Delays!=null).Select(f=>select(f.Delays!)).Max();
            return v.HasValue?$"{v:0.##}{suffix}":"—";
        }
        Tiles(panel,("Disk response",Value(d=>d.DiskMs," ms"),Ink),("DPC time",Value(d=>d.Dpc,"%"),Ink),("Interrupt time",Value(d=>d.Interrupt,"%"),Ink));
        Tiles(panel,("CPU queue",Value(d=>d.Queue,""),Ink),("Paging reads",Value(d=>d.Reads," / s"),Ink));
        panel.Children.Add(Text("DPC and interrupt values measure CPU time. Disk response is an interval average.",12,Slate));
        var scan=Segment("Driver scan  ›",()=>{ShowPage(Thermal);driverCard?.BringIntoView();});
        scan.Foreground=pingBlue;scan.HorizontalAlignment=HorizontalAlignment.Left;panel.Children.Add(scan);
        if(lastScan!=null&&rows.Length>0) {
            var start=rows.Min(x=>x.At).AddSeconds(-1);var end=rows.Max(x=>x.At).AddSeconds(1);
            var hits=lastScan.Peaks().Where(h=>AtDriverPeak(h)>=start&&AtDriverPeak(h)<=end).Take(1).ToArray();
            if(hits.Length>0)panel.Children.Add(Text($"Nearby peak   ·   {hits[0].Module}   {hits[0].PeakUs:0.#} µs",13,Ink));
        }
    }
    void ShowNetwork() {
        ToolPage(Section.Network,"Network","Adapter readings stay local. Use the optional internet test only when you want to contact external services.");
        int id=++queryId;
        var local=Card("Local activity","One short sample of active Ethernet and Wi-Fi adapters. Virtual adapters can overlap.");
        var status=Text("Reading adapters…",14);local.Children.Add(status);
        Item(Card("Internet Detective"),"Where did latency rise?","Compare your gateway and internet over 30 seconds or review a game.","Open",()=>ShowPage(Internet));
        var online=Card("Optional internet test","Resolves example.com and sends five pings to 1.1.1.1. DNS results may be cached. No app or history data is sent.");
        var detail=Text("",14);online.Children.Add(detail);
        var start=Control(online,"Run internet test",()=>{});
        start.Click+=async (_,_)=>{
            start.IsEnabled=false;detail.Text="Testing…";
            try {
                var result=await Connectivity.Online();
                string ping=result.Ping==null?"—":$"{result.Ping:0.#} ms";
                string dns=result.Dns==null?"—":$"{result.Dns:0.#} ms";
                detail.Text=$"Ping {ping}   ·   {(5-result.Success)*20}% unanswered   ·   DNS {dns}\n"+Connectivity.Explain(result);
            } catch(Exception e) when(e is System.Net.NetworkInformation.NetworkInformationException or InvalidOperationException or System.Net.Sockets.SocketException){detail.Text="Network check unavailable.";}
            finally {start.IsEnabled=true;}
        };
        _=ReadLocal();
        async Task ReadLocal() {
            if(preview){status.Text="Local preview";return;}
            var r=await Task.Run(Connectivity.Local);
            if(section!=Section.Network||id!=queryId||closing)return;
            status.Text=!r.Connected?"No active Ethernet or Wi-Fi adapter available.":r.Wifi is int wifi?$"Wi-Fi signal   {wifi}%":"Wi-Fi signal unavailable or wired connection.";
            if(!r.Connected)return;
            Tiles(local,("Receive",$"{r.Down:0.##} Mbps",Accent),("Send",$"{r.Up:0.##} Mbps",Ink));
            local.Children.Add(Text("Established TCP connections by app. Connection count does not measure bandwidth.",13,Slate));
            foreach(var pair in r.Owners.OrderByDescending(x=>x.Value).Take(5))
                local.Children.Add(Text($"{pair.Key}    ·    {pair.Value}",14));
        }
    }
}
