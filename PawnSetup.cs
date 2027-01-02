using System.Security.AccessControl;
using System.Security.Cryptography;

namespace LagTrace;

// Only the original signed installer is distributed. Never extract a raw driver,
// install the unrestricted edition or accept an installer path from the caller.
internal static class PawnSetup {
    const string Resource="LagTrace.PawnIO_setup.exe";
    const string Digest="1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";
    internal const int Untrusted=20,Failed=21,Restart=3010;
    internal static bool Bundled=>typeof(PawnSetup).Assembly.GetManifestResourceInfo(Resource)!=null;
    internal static bool Valid(Stream file)=>Convert.ToHexString(SHA256.HashData(file))==Digest;
    internal static Stream? Package()=>typeof(PawnSetup).Assembly.GetManifestResourceStream(Resource);

    internal static int Ensure(bool approved,Func<bool> installed,Func<int> install) {
        if(installed())return 0;
        if(!approved)return Failed;
        int result=install();
        return result==0&&!installed()?Failed:result;
    }

    internal static int Install() {
        try {
            using var package=Package();
            if(package==null||!Valid(package))return Untrusted;
            package.Position=0;
            var root=new DirectoryInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "LagTrace-setup-"+Guid.NewGuid().ToString("N")));
            if(!Path.IsPathFullyQualified(root.FullName)||root.Exists)return Failed;
            var acl=new DirectorySecurity();
            acl.SetSecurityDescriptorSddlForm("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)");
            root.Create(acl);
            if(root.Attributes.HasFlag(FileAttributes.ReparsePoint))return Failed;
            string path=Path.Combine(root.FullName,"PawnIO_setup.exe");
            try {
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    package.CopyTo(output);
                // Hold the verified file open without write or delete sharing until exit.
                using var locked=File.OpenRead(path);
                if(!Valid(locked))return Untrusted;
                using var setup=Process.Start(new ProcessStartInfo(path,"-install -silent"){
                    UseShellExecute=false,WorkingDirectory=root.FullName,CreateNoWindow=true
                })??throw new IOException();
                setup.WaitForExit();
                return setup.ExitCode switch {0=>0,Restart=>Restart,_=>Failed};
            } finally {
                try {File.Delete(path);root.Delete();}
                catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
            }
        } catch(Exception){return Failed;}
    }
}
