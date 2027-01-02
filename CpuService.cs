using System.ComponentModel;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace LagTrace;

// The fixed payload is embedded in the portable build. Never install a service
// pointing at the user-writable portable EXE or at an arbitrary caller-supplied path.
internal static class CpuService {
    const string Resource="LagTrace.CpuWorker.exe";
    const string Name=CpuProtocol.Service;
    const uint Query=4,Start=16,Stop=32;
    const int Stopped=1,Running=4;
    static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolderOption.DoNotVerify),"LagTrace CPU");
    static readonly string Exe=Path.Combine(Folder,"LagTraceCpu.exe");
    static string Command(string sid)=>$"\"{Exe}\" {sid}";
    internal static bool Bundled=>typeof(CpuService).Assembly.GetManifestResourceInfo(Resource)!=null;
    static string Account() {
        using var user=WindowsIdentity.GetCurrent();
        return user.User?.Value??throw new UnauthorizedAccessException();
    }
    internal static bool Installed {
        get {
            try {return Matches(Account())&&File.Exists(Exe);}
            catch(Exception e) when(e is IOException or System.Security.SecurityException or UnauthorizedAccessException){return false;}
        }
    }
    static bool Matches(string sid) {
        using var key=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\"+Name);
        return key?.GetValue("ImagePath",null,RegistryValueOptions.DoNotExpandEnvironmentNames) is string path&&
            string.Equals(path,Command(sid),StringComparison.OrdinalIgnoreCase);
    }
    internal static async Task<int> Change(bool add,bool includeDriver) {
        if(!Bundled)return 2;
        var sid=Account();
        if(!CpuProtocol.UserSid(sid))return 2;
        var operation=!add?"remove":includeDriver?"install-with-driver":"install";
        using var p=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,$"--cpu-setup {operation} {sid}") {
            Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=Environment.SystemDirectory
        })??throw new IOException();
        await p.WaitForExitAsync();
        return p.ExitCode!=0?p.ExitCode:Installed==add?0:11;
    }

    sealed class Handle:SafeHandleZeroOrMinusOneIsInvalid {
        public Handle():base(true){}
        protected override bool ReleaseHandle()=>CloseServiceHandle(handle);
    }
    [StructLayout(LayoutKind.Sequential)] struct State {
        public int Type,Status,Controls,Error,ServiceError,Checkpoint,WaitHint,Pid,Flags;
    }
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Handle OpenSCManager(string? machine,string? database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Handle OpenService(Handle manager,string name,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern Handle CreateService(Handle manager,string name,string display,uint access,uint type,uint start,uint error,
        string path,string? group,nint tag,string? dependencies,string? account,string? password);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool SetServiceObjectSecurity(Handle service,uint info,byte[] descriptor);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool ChangeServiceConfig2(Handle service,uint level,ref nint value);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool DeleteService(Handle service);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool ControlService(Handle service,uint code,out State result);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(nint handle);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool StartService(Handle service,uint count,nint args);
    [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatusEx(Handle service,int level,out State state,int size,out int needed);
    [DllImport("kernel32")] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
    static State Check(Handle service) {
        if(!QueryServiceStatusEx(service,0,out var state,Marshal.SizeOf<State>(),out _))throw new Win32Exception();
        return state;
    }

    // Service-only requests never install the driver, even if it disappeared mid-setup.
    public static int Configure(string operation,string sid) {
        if(!Bundled||!CpuProtocol.UserSid(sid)||operation is not ("install" or "install-with-driver" or "remove")||!Path.IsPathFullyQualified(Folder))return 2;
        try {
            using var user=WindowsIdentity.GetCurrent();
            if(!new WindowsPrincipal(user).IsInRole(WindowsBuiltInRole.Administrator))return 3;
            using var manager=OpenSCManager(null,null,3);
            if(manager.IsInvalid)return 4;
            if(operation=="remove")return Remove(manager,sid);
            bool configured=Matches(sid)&&File.Exists(Exe);
            if(!configured&&Directory.Exists(Folder))return 5;
            using var payload=typeof(CpuService).Assembly.GetManifestResourceStream(Resource);
            if(payload==null||payload.Length<1000000)return 6;
            int driver=PawnSetup.Ensure(operation=="install-with-driver",()=>CpuReader.Installed,PawnSetup.Install);
            if(driver!=0&&!(driver==PawnSetup.Restart&&CpuReader.Installed))return driver;
            if(configured)return driver;
            var permissions=new DirectorySecurity();
            permissions.SetSecurityDescriptorSddlForm("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)");
            var root=new DirectoryInfo(Folder);
            root.Create(permissions);
            if(root.Attributes.HasFlag(FileAttributes.ReparsePoint))return 7;
            bool complete=false,created=false;
            try {
                using(var file=new FileStream(Exe,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    created=true;payload.CopyTo(file);file.Flush(true);
                }
                // Own process, demand-start, SCM default LocalSystem account.
                using var svc=CreateService(manager,Name,"LagTrace CPU temperatures",0xF01FF,16,3,1,Command(sid),null,0,null,null,null);
                if(svc.IsInvalid)return 8;
                try {
                    // Keep only directory traversal. The client gets start and status, never configuration.
                    var required=Marshal.StringToHGlobalUni("SeChangeNotifyPrivilege\0");
                    try{if(!ChangeServiceConfig2(svc,6,ref required))return 9;}
                    finally{Marshal.FreeHGlobal(required);}
                    var acl=new RawSecurityDescriptor($"D:(A;;0xF01FF;;;SY)(A;;0xF01FF;;;BA)(A;;LCRP;;;{sid})");
                    var bytes=new byte[acl.BinaryLength];acl.GetBinaryForm(bytes,0);
                    if(!SetServiceObjectSecurity(svc,4,bytes))return 10;
                    complete=true;return driver;
                }finally{if(!complete)DeleteService(svc);}
            }finally {
                if(!complete&&created){File.Delete(Exe);if(!root.EnumerateFileSystemInfos().Any())root.Delete();}
            }
        }catch(Exception){return 11;}
    }
    static int Remove(Handle manager,string sid) {
        if(!Matches(sid)||!Directory.Exists(Folder)||File.GetAttributes(Folder).HasFlag(FileAttributes.ReparsePoint))return 12;
        using(var svc=OpenService(manager,Name,Query|Stop|0x10000)) {
            if(svc.IsInvalid)return 13;
            if(Check(svc).Status!=Stopped) {
                ControlService(svc,1,out _);
                for(int i=0;i<80&&Check(svc).Status!=Stopped;i++)Thread.Sleep(100);
                if(Check(svc).Status!=Stopped)return 14;
            }
            if(!DeleteService(svc))return 15;
        }
        for(int i=0;;i++) {
            try {File.Delete(Exe);break;}
            catch(IOException) when(i<25){Thread.Sleep(100);}
            catch(UnauthorizedAccessException) when(i<25){Thread.Sleep(100);}
        }
        if(!Directory.EnumerateFileSystemEntries(Folder).Any())Directory.Delete(Folder);
        return 0;
    }

    // Connecting never requests elevation. Check SCM's process ID before exchanging data.
    public static async Task<ICpuReader> Connect(CancellationToken token) {
        if(!Installed)throw new IOException("CPU service is not configured.");
        using var manager=OpenSCManager(null,null,1);
        if(manager.IsInvalid)throw new Win32Exception();
        using var service=OpenService(manager,Name,Query|Start);
        if(service.IsInvalid)throw new Win32Exception();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        int launches=0;
        while(true) {
            timeout.Token.ThrowIfCancellationRequested();
            var status=Check(service);
            if(status.Status==Stopped) {
                if(++launches>2)throw new IOException("CPU service exited.");
                if(!StartService(service,0,0)&&Marshal.GetLastWin32Error()!=1056)throw new Win32Exception();
            }else if(status.Status==Running) {
                var pipe=new NamedPipeClientStream(".",CpuProtocol.Pipe,PipeAccessRights.ReadWrite,PipeOptions.Asynchronous,TokenImpersonationLevel.Anonymous,HandleInheritability.None);
                try {
                    await pipe.ConnectAsync(700,timeout.Token);
                    if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint pid)||pid==0||pid!=Check(service).Pid)
                        throw new UnauthorizedAccessException();
                    return new CpuReader(pipe);
                }catch(TimeoutException){pipe.Dispose();}
                catch{pipe.Dispose();throw;}
            }
            await Task.Delay(120,timeout.Token);
        }
    }
}
