using System.Text;
using System.Text.Json;

namespace LagTrace;

// Non-elevated by default. Closing stdin (also on parent failure) releases the leases in finally.
internal sealed class ProfileWorker : IDisposable {
    readonly Process child;
    public ProfileWorker() {
        var info=new ProcessStartInfo(Environment.ProcessPath!,"--profile-worker") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=new UTF8Encoding(false)
        };
        child=Process.Start(info)??throw new IOException("Could not start profile monitor.");
    }
    internal static void Serve() {
        using var engine=new ProfileEngine();
        using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
        using var output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
        try {
            while(input.ReadLine() is {} line) {
                if(line.Length>5*1024*1024)return;
                var request=JsonSerializer.Deserialize<ProfileRequest>(line);
                if(request?.Manual==null||request.Suggested==null)return;
                output.WriteLine(JsonSerializer.Serialize(engine.Tick(request)));
            }
        }catch(Exception){Environment.ExitCode=1;}
    }
    public async Task<ProfileResult> Update(ProfileRequest request) {
        await child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request)).ConfigureAwait(false);
        await child.StandardInput.FlushAsync().ConfigureAwait(false);
        string? line=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        return line==null?throw new IOException("The profile monitor stopped."):JsonSerializer.Deserialize<ProfileResult>(line)??throw new InvalidDataException();
    }
    public void Dispose(){
        try{child.StandardInput.Close();}catch(IOException){}
        child.WaitForExit(3000);child.Dispose();
    }
}
internal static class BlenderLink {
    internal const string Script="""
# LagTrace render signal v1
import bpy
import ctypes
import os
from bpy.app.handlers import persistent
from ctypes import wintypes

_event = None
_win = ctypes.WinDLL('kernel32', use_last_error=True)
_win.CreateEventW.argtypes = [ctypes.c_void_p, wintypes.BOOL, wintypes.BOOL, wintypes.LPCWSTR]
_win.CreateEventW.restype = wintypes.HANDLE
_win.CloseHandle.argtypes = [wintypes.HANDLE]

@persistent
def _begin(*args):
    global _event
    if not _event:
        _event = _win.CreateEventW(None, True, True, 'Local\\LagTrace.BlenderRender.' + str(os.getpid()))

@persistent
def _finish(*args):
    global _event
    if _event:
        _win.CloseHandle(_event)
        _event = None

_handlers = ((bpy.app.handlers.render_init, _begin),
             (bpy.app.handlers.render_complete, _finish),
             (bpy.app.handlers.render_cancel, _finish))

def register():
    for group, callback in _handlers:
        if callback not in group:
            group.append(callback)

def unregister():
    _finish()
    for group, callback in _handlers:
        if callback in group:
            group.remove(callback)
""";
    internal static string[] Locations() {
        string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Blender Foundation","Blender");
        if(!Directory.Exists(folder))return [];
        return Directory.EnumerateDirectories(folder).Where(p=>Version.TryParse(Path.GetFileName(p),out _))
            .OrderByDescending(p=>Version.Parse(Path.GetFileName(p))).Select(p=>Path.Combine(p,"scripts","startup","lagtrace_render_signal.py")).ToArray();
    }
    internal static void Connect(string file) {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer=new StreamWriter(new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None));
        writer.Write(Script);
    }
    internal static void Disconnect(string file) {
        if(File.ReadAllText(file)!=Script)throw new IOException("The script has been edited.");
        File.Delete(file);
    }
}
