using System.ComponentModel;
using System.Security.Principal;
using System.Text;

namespace LagTrace;

// Only the selected account's SID is passed to the Windows local accounts module.
// Never persist an elevated launcher or elevate the UI itself.
internal static class FpsSetup {
    internal static string Command(string user,bool add) {
        var identity=new SecurityIdentifier(user);
        if(!identity.IsAccountSid()||identity.Value!=user)throw new ArgumentException(nameof(user));
        string action=add?"Add":"Remove";
        return "$ErrorActionPreference='Stop'; $env:PSModulePath=$PSHOME+'\\Modules'; "+
            "Import-Module Microsoft.PowerShell.LocalAccounts; "+
            $"{action}-LocalGroupMember -SID 'S-1-5-32-559' -Member '{identity.Value}' -Confirm:$false";
    }
    internal static async Task<bool> Configure(string sid,bool add) {
        var encoded=Convert.ToBase64String(Encoding.Unicode.GetBytes(Command(sid,add)));
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")){
            WorkingDirectory=Environment.SystemDirectory,UseShellExecute=true,Verb="runas",
            Arguments="-NoProfile -NonInteractive -EncodedCommand "+encoded,WindowStyle=ProcessWindowStyle.Hidden
        };
        using var process=Process.Start(start);
        if(process==null)return false;
        await process.WaitForExitAsync().ConfigureAwait(false);
        return process.ExitCode==0;
    }
}

public partial class MainWindow {
    bool changingAccess,needsSignIn;
    string FpsMarker=>Path.Combine(Path.GetDirectoryName(GamesFile)!,"fps-access.txt");
    void FpsControls(Panel parent) {
        bool managed=File.Exists(FpsMarker);
        if(LocalAccess&&!managed&&!needsSignIn)return;
        var row=new WrapPanel{Margin=new(0,10,0,0)};
        parent.Children.Add(row);
        var setup=ActionButton(changingAccess?"Waiting for Windows…":managed?"Remove FPS access":"One-time FPS setup",
            ()=>ChangeFpsAccess(!managed),!managed);
        setup.IsEnabled=!changingAccess&&!needsSignIn;
        setup.ToolTip="Manage Performance Log Users membership for this Windows account.";
        row.Children.Add(setup);
        if(!CanTrace&&!needsSignIn) {
            var once=ActionButton("Allow once",RequestFrames);
            once.Margin=new(8,0,0,0);once.IsEnabled=!changingAccess;row.Children.Add(once);
        }
        if(needsSignIn)parent.Children.Add(Text("Sign out of Windows and back in to apply.",13,gatewayGold));
    }
    async void ChangeFpsAccess(bool add) {
        if(changingAccess||needsSignIn||closing||SimulateLimitedAccess)return;
        using var id=WindowsIdentity.GetCurrent();
        if(id.User is not {} user)return;
        string question=add?"Add your Windows account to Performance Log Users? Other apps under your account can also control performance tracing. You can undo this here.":
            "Remove your account from Performance Log Users? Other apps may lose tracing access too.";
        if(MessageBox.Show(this,question+"\n\nSign out and back in to apply.","FPS access",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        changingAccess=true;accessHint="";ShowGame();
        try {
            if(!await Task.Run(()=>FpsSetup.Configure(user.Value,add)))accessHint="Windows could not change access. Check local group membership.";
            else {
                needsSignIn=true;
                if(add)File.WriteAllText(FpsMarker,"managed");
                else File.Delete(FpsMarker);
            }
        } catch(Win32Exception e) when(e.NativeErrorCode==1223){accessHint="Cancelled. Access unchanged.";}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception){
            accessHint=needsSignIn?"Access changed. Check Performance Log Users in Windows.":"Could not request access.";
        } finally {
            changingAccess=false;
            if(!closing&&currentPage==Game&&viewingMatch==null)ShowGame();
        }
    }
}
