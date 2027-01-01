using System.Text.Json;
using System.ComponentModel;
using System.Net.Http;

namespace LagTrace;

public partial class MainWindow {
    readonly CancellationTokenSource updateStop=new();
    string UpdatePath=>Path.Combine(Path.GetDirectoryName(GamesFile)!,"updates.json");
    UpdatePrefs? preferences;
    UpdatePrefs Prefs=>preferences??=UpdatePrefs.Load(UpdatePath);
    Release? offered;
    string updateText="";
    bool checking,installing;
    bool BusyPlaying=>cpuSetup||cpuStarting||driverCancel!=null||gameRun!=null||finishingMatch||importing||locked||closing||requesting||changingAccess;
    bool SaveUpdates(UpdatePrefs next) {
        preferences=next;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(UpdatePath)!);
            File.WriteAllText(UpdatePath,JsonSerializer.Serialize(next));
            return true;
        }catch(Exception e) when(e is UnauthorizedAccessException or IOException) {
            updateText="Could not save update settings.";return false;
        }
    }
    void OpenUpdates(object sender,RoutedEventArgs e)=>ShowPage(Settings);
    internal void StartUpdates() {
        if(preview||!Release.Portable)return;
        if(tray!=null)tray.BalloonTipClicked+=(_,_)=>{if(offered!=null){Restore();ShowPage(Settings);}};
        _=ScheduleUpdates(updateStop.Token);
    }
    async Task ScheduleUpdates(CancellationToken stop) {
        try {
            await Task.Delay(TimeSpan.FromSeconds(45),stop);
            while(!stop.IsCancellationRequested) {
                if(Active&&!BusyPlaying&&Prefs.Due(DateTimeOffset.UtcNow))await CheckUpdates(false);
                await Task.Delay(TimeSpan.FromMinutes(5),stop);
            }
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
    }
    void DisplayUpdates() {
        if(closing)return;
        UpdateNotice.Visibility=VisibleIf(offered!=null);
        UpdateNotice.Content=offered==null?"":$"LagTrace {offered.Version} available   ›";
        if(currentPage==Settings&&section==Section.Main)ShowPage(Settings);
    }
    async Task CheckUpdates(bool manual) {
        if(checking||installing||closing)return;
        checking=true;updateText="Checking…";
        if(manual)DisplayUpdates();
        try {
            var latest=await Task.Run(()=>Release.Check(updateStop.Token));
            if(closing)return;
            var now=DateTimeOffset.UtcNow;
            var shown=latest!=null&&(manual||Prefs.Show(latest.Version,now));
            bool notify=shown&&offered?.Version!=latest!.Version;
            offered=shown?latest:null;
            updateText=latest==null?"Up to date":shown?"":"Notification skipped";
            SaveUpdates(Prefs with {Last=now});
            if(notify&&!BusyPlaying&&!manual&&tray?.Visible==true)
                tray.ShowBalloonTip(4500,"LagTrace "+offered!.Version,"Open Settings to update.",System.Windows.Forms.ToolTipIcon.Info);
        } catch(Exception e) when(e is HttpRequestException or IOException or InvalidDataException or JsonException or
            OperationCanceledException or FormatException or KeyNotFoundException or InvalidOperationException or OverflowException) {
            updateText="Could not verify a release. Try later.";
            if(!closing)SaveUpdates(Prefs with {Last=DateTimeOffset.UtcNow});
        } finally {checking=false;DisplayUpdates();}
    }
    void UpdatesCard() {
        var box=ReportCard(Other);
        var head=new DockPanel();
        var toggle=new CheckBox{IsChecked=Prefs.Enabled,Content=Text("Daily check",13,Ink),VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Check GitHub for stable releases. No reports are sent."};
        toggle.Click+=(_,_)=>{
            SaveUpdates(Prefs with {Enabled=toggle.IsChecked==true});
            if(!Prefs.Enabled)offered=null;
            DisplayUpdates();
        };
        RightSide(head,toggle);
        head.Children.Add(IconLine("M12,3 V15 M7,10 L12,15 L17,10 M4,16 V20 H20 V16","LagTrace "+Release.Current,Accent,16));
        box.Children.Add(head);
        var row=new WrapPanel{Margin=new(0,10,0,0)};
        void Add(string name,Action action,bool primary=false) {
            var b=ActionButton(name,action,primary);
            b.Margin=new(0,0,8,4);b.IsEnabled=!installing&&!checking;row.Children.Add(b);
        }
        if(offered is {} next) {
            void Dismiss(bool skip) {
                SaveUpdates(skip?Prefs with {Skip=next.Version.ToString()}:Prefs with {Snooze=DateTimeOffset.UtcNow.AddDays(1)});
                offered=null;updateText=skip?"Version skipped":"Reminder in 24 hours";DisplayUpdates();
            }
            Add("Update to "+next.Version,()=>InstallUpdate(next),true);
            Add("Later",()=>Dismiss(false));
            Add("Skip version",()=>Dismiss(true));
        } else Add("Check now",()=>_=CheckUpdates(true));
        Add("Release notes",()=>{
            try {Process.Start(new ProcessStartInfo(Release.Site+(offered==null?"/latest":"/tag/v"+offered.Version)){UseShellExecute=true});}
            catch(Win32Exception){updateText="Could not open your browser.";DisplayUpdates();}
        });
        box.Children.Add(row);
        box.Children.Add(Text(updateText==""?"GitHub Releases · Stable versions only":updateText,12,Slate));
    }
    async void InstallUpdate(Release release) {
        if(installing||closing)return;
        if(!Release.Portable||BusyPlaying) {
            updateText=!Release.Portable?"Use a standard user account and the portable LagTrace.exe.":"Finish recording before updating.";
            DisplayUpdates();return;
        }
        if(MessageBox.Show(this,"Update and restart LagTrace? Save any reports you want to keep first. Unsaved sessions will close.",
            "LagTrace "+release.Version,MessageBoxButton.OKCancel,MessageBoxImage.Information,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        installing=true;updateText="Downloading and verifying…";DisplayUpdates();
        var current=Environment.ProcessPath!;
        var staged=current+"."+Guid.NewGuid().ToString("N")+".download";
        try {
            await Task.Run(()=>release.DownloadTo(staged,updateStop.Token));
            if(BusyPlaying){updateText="Update paused. Try again after recording.";return;}
            // Hash off the UI thread. Keep the verified file read-locked through the swap.
            await release.Replace(current,staged,path=>{
                using var next=Process.Start(new ProcessStartInfo(path,"--after-update "+Environment.ProcessId){UseShellExecute=false})
                    ??throw new IOException();
            },()=>BusyPlaying,updateStop.Token);
            Close();
        }catch(Exception e) when(e is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or
            InvalidOperationException or UnauthorizedAccessException or Win32Exception or System.Security.Cryptography.CryptographicException) {
            updateText="Update failed. Check your connection and folder access.";
        }finally {
            try {File.Delete(staged);}catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
            installing=false;DisplayUpdates();
        }
    }
}
