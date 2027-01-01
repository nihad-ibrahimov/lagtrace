using System.ComponentModel;
using System.Text.Json;

namespace LagTrace;

internal record DiskReading(int Index,string Health,int? Temp,int? Wear) {
    public static async Task<DiskReading[]> Scan(CancellationToken stop) {
        // One read on request only. Do not collect names, paths or drive serials.
        const string script="""
            $ErrorActionPreference='Stop'
            $WarningPreference='SilentlyContinue'
            $d=@(Get-PhysicalDisk | Where-Object { $_.MediaType -in @('SSD','4') } | ForEach-Object {
              $v=$null
              try { $v=Get-StorageReliabilityCounter -PhysicalDisk $_ -ErrorAction Stop } catch {}
              [pscustomobject]@{Index=[int]$_.DeviceId;Health=[string]$_.HealthStatus;Temp=$v.Temperature;Wear=$v.Wear}
            })
            ConvertTo-Json -InputObject $d -Compress
            """;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(16));
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            Arguments="-NoProfile -NonInteractive -EncodedCommand "+Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script))
        };
        using var process=Process.Start(start)??throw new IOException();
        try {
            var data=process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error=process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            await error;
            if(process.ExitCode!=0)throw new IOException();
            return JsonSerializer.Deserialize<DiskReading[]>(await data)??[];
        }finally {if(!process.HasExited)process.Kill();}
    }
    public string Caption=>$"SSD {Index}   ·   "+(Health switch {"Healthy" or "0"=>"Healthy","Warning" or "1"=>"Warning","Unhealthy" or "2"=>"Unhealthy",_=>"Unknown"})+
        (Temp is >0 and <=150?$"   ·   {Temp} °C":"")+(Wear is >=0 and <=100?$"   ·   {Wear}% wear":"");
}

public partial class MainWindow {
    bool scanningDisk;
    string? diskResult;
    void DiskControls(Panel parent) {
        var card=ReportCard(parent,new(16,10,16,10));
        var row=new DockPanel();
        var check=ActionButton(scanningDisk?"Checking…":"Check SSD",ReadStorage);
        check.IsEnabled=!scanningDisk;
        RightSide(row,check);
        row.Children.Add(Text(diskResult??"SSD health & temperature",14,Ink,true));
        card.Children.Add(row);
        ssdTemperature=Text("",13,Slate);card.Children.Add(ssdTemperature);
        UpdateSsd();
    }
    TextBlock? ssdTemperature;
    void UpdateSsd() {
        if(ssdTemperature==null)return;
        var current=sensorHistory.LastOrDefault()?.SsdC;
        ssdTemperature.Visibility=VisibleIf(current!=null);
        ssdTemperature.Text=current==null?"":$"{(sensorHistory[^1].DirectSsd?"Windows":"HWiNFO")}   ·   Warmest SSD  {current:0.#} °C    ·    Recent peak  {sensorHistory.Max(s=>s.SsdC):0.#} °C";
    }
    async void ReadStorage() {
        if(scanningDisk||closing)return;
        scanningDisk=true;ShowThermal();
        try {
            var token=session?.Token??CancellationToken.None;
            var disks=await Task.Run(()=>DiskReading.Scan(token),token);
            diskResult=disks.Length==0?"No SSD reported":string.Join("\n",disks.Select(d=>d.Caption))+$"    ·    {DateTime.Now:HH:mm}";
        } catch(Exception e) when(e is Win32Exception or IOException or InvalidOperationException or JsonException or OperationCanceledException or UnauthorizedAccessException) {
            diskResult="SSD readings unavailable";
        } finally {
            scanningDisk=false;
            if(!closing&&currentPage==Thermal)ShowThermal();
        }
    }
    void ReviewCard(Panel parent,GameReport r) {
        var review=PerformanceReview.Frames(r);
        var best=review.Clues.FirstOrDefault();
        var card=ReportCard(parent,new(17,12,17,12));
        var title=new DockPanel();
        var detail=new StackPanel{Visibility=Visibility.Collapsed,Margin=new(0,9,0,0)};
        var expand=Segment("Evidence  ▾",()=>detail.Visibility=VisibleIf(detail.Visibility!=Visibility.Visible));
        expand.Foreground=pingBlue;RightSide(title,expand);
        title.Children.Add(IconLine(PulseGlyph,"Why did I lose FPS?",Accent,16));
        card.Children.Add(title);
        var summary=new WrapPanel{Margin=new(0,5,0,0)};
        summary.Children.Add(Bubble(review.Headline,best==null?Slate:gatewayGold));
        if(review.Baseline!=null)summary.Children.Add(Text($"   {review.SlowSeconds} s affected   ·   {review.Baseline:0.#} typical FPS",13,Slate));
        card.Children.Add(summary);
        if(best!=null) {
            var tip=Text(best.Tip,13,Ink);tip.Margin=new(0,6,0,0);card.Children.Add(tip);
        }
        void Inspect(int at) {
            var plot=FindVisual<GamePlot>(parent);
            if(plot==null)return;
            plot.Select(at,r.Points.Length>15?15:0);plot.Focus();plot.BringIntoView();
        }
        foreach(var clue in review.Clues) {
            var row=new DockPanel();
            var jump=Segment(Duration(clue.At)+"  →",()=>Inspect(clue.At));
            jump.Foreground=Accent;RightSide(row,jump);
            row.Children.Add(Text($"{clue.Name}   ·   {clue.Evidence}   ·   {clue.Hits}/{clue.Samples} dip samples",13,Ink));
            row.ToolTip=clue.Tip;detail.Children.Add(row);
        }
        if(review.Clues.Length==0&&review.Worst is int worst) {
            var jump=Segment("Inspect dip   "+Duration(worst)+"  →",()=>Inspect(worst));
            jump.HorizontalAlignment=HorizontalAlignment.Left;detail.Children.Add(jump);
        }
        detail.Children.Add(Text(review.Baseline==null?"Record at least 10 s and 30 frames.":
            "Hitch or ≥20% below median. Nearby signals can have other causes.",12,Slate));
        card.Children.Add(detail);
    }
    static T? FindVisual<T>(DependencyObject root) where T:DependencyObject {
        if(root is T found)return found;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            if(FindVisual<T>(VisualTreeHelper.GetChild(root,i)) is {} child)return child;
        return null;
    }
}
