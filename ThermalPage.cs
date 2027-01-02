using System.Windows.Controls.Primitives;

namespace LagTrace;

public partial class MainWindow {
    const string TemperatureGlyph="M9,13 V5 A3,3 0 0 1 15,5 V13 A5,5 0 1 1 9,13 M12,9 V18 M18,6 H21 M18,10 H20";
    readonly List<ThermalSample> sensorHistory=[];
    StackPanel? liveSensors;
    internal Func<int,ThermalSample>? SensorProbe {get;init;}
    bool ShowingThermal=>currentPage==Thermal&&section==Section.Main&&!BackgroundOnly;
    // Sensor I/O runs independently of the foreground responsiveness probe and frame collection.
    async Task MonitorThermals(CancellationToken token) {
        ThermalSensors? reader=null;
        try {
            while(!token.IsCancellationRequested) {
                var run=gameRun is {TracksHardware:true} r?r:null;
                if(run==null&&!ShowingThermal) {
                    if(reader!=null){var old=reader;reader=null;await Task.Run(old.Dispose);}
                    if(cpuReader!=null&&Environment.TickCount64-lastCpuUse>=(AutomaticCpu?6500:60000))StopCpu();
                    sensorHistory.Clear();
                    await Task.Delay(1000,token);
                    continue;
                }
                RequestAutomaticCpu(token);
                int second=run?.Data.Elapsed??0;
                var start=Stopwatch.GetTimestamp();
                var sample=await Task.Run(()=>SensorProbe?.Invoke(second)??(reader??=new ThermalSensors()).Read(second),token);
                if(token.IsCancellationRequested)break;
                sample=await ReadCpu(sample,token);
                if(token.IsCancellationRequested)break;
                if(run!=null&&gameRun==run&&!run.Finished.IsCompleted&&Stopwatch.GetElapsedTime(start).TotalSeconds<2)
                    run.Data.AddThermal(sample,reader?.Driver,reader?.Adapter);
                if(ShowingThermal||gameRun?.TracksHardware==true) {
                    sensorHistory.Add(sample);
                    if(sensorHistory.Count>60)sensorHistory.RemoveAt(0);
                    if(ShowingThermal)RefreshThermal();
                }
                await Task.Delay(2000,token);
            }
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        finally {if(reader!=null)await Task.Run(reader.Dispose);}
    }
    void ShowThermal() {
        TitleText.Text="Thermal Detective";
        Subtitle.Text="Heat, load & power";
        Other.Children.Clear();
        var top=ReportCard(Other);
        ((Border)top.Parent).Background=new LinearGradientBrush(Color.FromRgb(19,46,49),Color.FromRgb(19,26,36),14);
        var row=new DockPanel();
        if(latestMatch is {} match&&match.Result.Thermals.Length>0)
            RightSide(row,ActionButton("Latest game report  ›",()=>{
                OpenMatch(match);UpdateLayout();
                if(Other.Children.OfType<StackPanel>().FirstOrDefault() is {} body)
                    body.Children.OfType<Border>().FirstOrDefault(b=>b.Name=="ThermalReport")?.BringIntoView();
            }));
        CpuButton(row);
        row.Children.Add(IconLine(TemperatureGlyph,Active?"Live sensors":"Monitoring paused",Active?Accent:Slate,18));
        top.Children.Add(row);
        var hint=Text(Active?CpuHint:"Resume to read sensors.",13,Slate);
        hint.Margin=new(0,7,0,0);top.Children.Add(hint);
        liveSensors=new StackPanel();Other.Children.Add(liveSensors);
        RefreshThermal();
        DiskControls(Other);
        DriverControls(Other);
        var help=ReportCard(Other);
        help.Children.Add(IconLine(PulseGlyph,"Sensor coverage",pingBlue,16));
        void Tip(string message) {
            var line=Text(message,13,Slate);line.Margin=new(0,7,0,0);help.Children.Add(line);
        }
        Tip("CPU & GPU every 2 s   ·   SSD every 10 s   ·   Only here or during games.");
        Tip("—  Unavailable. HWiNFO shared memory can fill gaps.");
    }
    void RefreshThermal() {
        if(liveSensors==null)return;
        UpdateSsd();
        liveSensors.Children.Clear();
        if(sensorHistory.Count==0) {
            var message=ReportCard(liveSensors);
            message.Children.Add(Text(Active?"Reading sensors…":"Resume monitoring to see new readings.",14,Slate));
            return;
        }
        var latest=sensorHistory[^1];
        var sources=new WrapPanel{Margin=new(0,0,0,9)};
        if(latest.SharedLive)sources.Children.Add(Bubble("HWiNFO linked",Slate));
        if(latest.DirectPackage||latest.DirectCore||latest.NativeHot||latest.DirectSsd||latest.Radeon&&latest.GpuC!=null)sources.Children.Add(Bubble("Direct",Accent));
        var label=Text($"   CPU max  {Metric(latest.CoreMax," °C")}      GPU hot spot  {Metric(latest.GpuHot," °C")}      SSD  {Metric(latest.SsdC," °C")}",13,Slate);
        label.ToolTip="SSD = warmest recognized solid-state drive. CPU max = hottest measured core.";
        sources.Children.Add(label);liveSensors.Children.Add(sources);
        SensorCards(liveSensors,sensorHistory.ToArray(),true);
    }
    void SensorCards(Panel body,ThermalSample[] data,bool live) {
        var grid=new UniformGrid{Columns=2,Rows=1};
        body.Children.Add(grid);
        void Device(bool gpu) {
            Brush color=gpu?pingBlue:Accent;
            var box=ReportCard(grid,new(16,13,16,14));
            ((Border)box.Parent).Margin=new(gpu?6:0,0,gpu?0:6,12);
            double? Temp(ThermalSample s)=>gpu?s.GpuC:s.CpuC;
            double? Clock(ThermalSample s)=>gpu?s.GpuMHz:s.CpuMHz;
            bool? Limit(ThermalSample s)=>gpu?s.GpuLimited:s.CpuLimited;
            double? Value(Func<ThermalSample,double?> get)=>live?get(data[^1]):data.Max(get);
            int flags=data.Count(s=>Limit(s)==true),known=data.Count(s=>Limit(s)!=null);
            bool? limited=live?Limit(data[^1]):known==0?null:flags>0;
            var head=new DockPanel();
            RightSide(head,Bubble(limited switch {
                true=>live?"Limit flag":flags==1?"1 limit sample":$"Limit in {flags:N0} samples",
                false=>live?"No thermal limit":"No limit sampled",
                null=>"Limit unknown"
            },limited==true?Alert:limited==false?Accent:Slate));
            head.Children.Add(Text(gpu?(data[^1].Radeon?"GPU · Radeon":"GPU"):"CPU",17,color,true));box.Children.Add(head);
            var chart=new DockPanel{Margin=new(0,10,0,9)};
            var metric=new StackPanel{MinWidth=100};
            metric.Children.Add(Text((live?"Current":"Peak")+" temp",12,Slate));
            metric.Children.Add(Text(Metric(Value(Temp)," °C"),25,Ink,true));
            DockPanel.SetDock(metric,Dock.Left);chart.Children.Add(metric);
            bool showTemp=data.Any(s=>Temp(s)!=null);
            var graph=new StackPanel{Margin=new(5,0,0,0)};
            graph.Children.Add(Text(data.Length<2?"Collecting trend…":showTemp?"Temperature  ·  °C":"Clock speed  ·  MHz",12,Slate));
            graph.Children.Add(new SessionSpark(data.Select(showTemp?(Func<ThermalSample,double?>)Temp:Clock).ToArray(),color){Height=35});
            chart.Children.Add(graph);box.Children.Add(chart);
            var fields=new UniformGrid{Rows=2,Columns=3};
            double? Hot(ThermalSample s)=>gpu?s.GpuHot:s.CoreMax;
            void Field(string name,string value) {
                var cell=new StackPanel{Margin=new(0,0,2,6)};
                cell.Children.Add(Text(name,12,Slate));cell.Children.Add(Text(value,14,Ink,true));
                fields.Children.Add(cell);
            }
            Field(gpu?"Hot spot":"Hottest core",Metric(Value(Hot)," °C"));
            fields.Children[0].SetValue(FrameworkElement.ToolTipProperty,gpu?(data[^1].SharedHot?"HWiNFO · GPU hot spot":data[^1].NativeHot?(data[^1].Radeon?"AMD · GPU junction":"NVIDIA · GPU hot spot"):"GPU hot spot sensor"):
                data[^1].DirectCore?"LibreHardwareMonitor · Hottest core":data[^1].CoreMax!=null?"HWiNFO · Core Max":"Hottest measured core");
            var busiest=live?data[^1]:data.MaxBy(s=>s.BusyCore);
            Field(gpu?"Hot spot Δ":busiest?.CoreIndex is int id?$"Thread {id}":"Top thread",gpu?Metric(Value(s=>s.Spread)," °C"):Metric(busiest?.BusyCore,"%"));
            Field(gpu?"VRAM":"Source",gpu?Metric(Value(s=>s.Vram),"%"):live?data[^1].Supply switch {1=>"AC",2=>"Battery",_=>"—"}:
                data.Any(s=>s.Supply==2)?data.Any(s=>s.Supply==1)?"Mixed":"Battery":data.Any(s=>s.Supply==1)?"AC":"—");
            Field(gpu?"Clock":"Est. clock",Metric(Value(Clock)," MHz"));
            Field("Power",Metric(Value(s=>gpu?s.GpuW:s.CpuW)," W"));
            Field("Fan",Value(s=>gpu?s.GpuRpm:s.CpuRpm) is double rpm?Metric(rpm," rpm"):gpu?Metric(Value(s=>s.GpuFanPercent),"%"):"—");
            box.Children.Add(fields);
            var detail=Text(live?showTemp?"Peak this window   "+Metric(data.Max(Temp)," °C"):"Peak clock   "+Metric(data.Max(Clock)," MHz"):$"Thermal flag coverage   {known:N0} / {data.Length:N0}",12,Slate);
            detail.Margin=new(0,3,0,0);box.Children.Add(detail);
            bool? PowerCap(ThermalSample t)=>gpu?t.GpuPowerCap:t.CpuPowerCap;
            var powerFlags=data.Count(t=>PowerCap(t)==true);
            var cap=live?PowerCap(data[^1]):data.Any(t=>PowerCap(t)!=null)?powerFlags>0:(bool?)null;
            var status=cap==null?"Power cap  —":live?cap==true?"Power cap flagged":"No power cap":$"Power cap   {powerFlags} / {data.Count(t=>PowerCap(t)!=null)} samples";
            if(gpu&&data[^1].Radeon)status=(live?"GPU load   ":"Peak GPU load   ")+Metric(Value(s=>s.GpuLoad),"%");
            if(gpu&&data[^1] is {VramMiB:double used,CapacityMiB:double total})
                status+=$"   ·   {(live?used:data.Max(s=>s.VramMiB))/1024:0.#} / {total/1024:0.#} GiB";
            if(!gpu&&data[^1].Saver==true)status+="   ·   Energy saver";
            box.Children.Add(Text(status,12,Slate));
            if(live&&data.Max(Hot) is double peak)
                box.Children.Add(Text($"Recent hot peak   {peak:0.#} °C",12,color));
        }
        Device(false);Device(true);
    }
    void ThermalReport(Panel panel,GameReport r,GamePlot plot,StackPanel chart,Panel keys) {
        var data=r.Thermals;
        var body=ReportCard(panel);
        var frame=(Border)body.Parent;frame.Name="ThermalReport";
        var jump=Segment("Thermal Detective  ↓",()=>frame.BringIntoView());
        jump.Foreground=gatewayGold;keys.Children.Add(jump);
        var top=new DockPanel{Margin=new(0,0,0,10)};
        RightSide(top,Bubble($"{data.Length:N0} samples",Slate));
        top.Children.Add(IconLine(TemperatureGlyph,"Thermal Detective",gatewayGold,17));body.Children.Add(top);
        SensorCards(body,data,false);
        void Line(string message,int? second=null,Brush? color=null) {
            var row=new DockPanel{Margin=new(0,2,0,4)};
            if(second is int at) {
                var inspect=Segment(Duration(at)+"  ↑",()=>{
                    plot.Select(at,r.Points.Length>15?15:0);plot.Focus();chart.BringIntoView();
                });
                inspect.Foreground=Accent;inspect.ToolTip="Inspect this second on the timeline";
                RightSide(row,inspect);
            }
            row.Children.Add(Text(message,13,color??Ink,true));body.Children.Add(row);
        }
        foreach(bool gpu in new[]{false,true}) {
            string name=gpu?"GPU":"CPU";
            var hottest=data.MaxBy(t=>gpu?t.GpuHot:t.CoreMax);
            if(hottest!=null&&(gpu?hottest.GpuHot:hottest.CoreMax) is double hot)
                Line($"{name} {(gpu?"hot spot":"hottest core")}   {hot:0.#} °C"+(gpu&&hottest.Spread is double delta?$"   ·   Δ {delta:0.#} °C":""),hottest.Second,pingBlue);
            if(data.FirstOrDefault(s=>(gpu?s.GpuLimited:s.CpuLimited)==true) is {} hit)
                Line($"{name} reported a thermal limit   ·   {Metric(gpu?hit.GpuC:hit.CpuC," °C")}   ·   {Metric(gpu?hit.GpuMHz:hit.CpuMHz," MHz")}",hit.Second,Alert);
            if(ThermalDetective.Drop(r,gpu) is {} drop)
                Line($"{name} clock fell {drop.Loss:0}% under similar load   ·   {drop.Before:0} → {drop.After:0} MHz",drop.Second,gatewayGold);
        }
        if(data.MaxBy(t=>t.SsdC) is {SsdC:double temperature} drive)
            Line($"SSD peak   {temperature:0.#} °C",drive.Second,pingBlue);
        if(ThermalDetective.Compare(r) is {} trend)
            Line($"Median FPS   ·   First 5 min   {trend.First:0.#}     →     Last 5 min   {trend.Last:0.#}     ({trend.Percent:+0.#;-0.#;0}%)",null,trend.Percent<=-10?gatewayGold:Ink);
        else Line("FPS comparison needs 10 minutes and frame data in both 5-minute windows.",null,Slate);
        var note=Text("Independent peaks · Δ uses simultaneous samples · Flags alone do not prove a cause.",12,Slate);
        note.Margin=new(0,5,0,0);body.Children.Add(note);
    }
}
