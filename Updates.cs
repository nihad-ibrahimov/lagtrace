using System.Net.Http;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace LagTrace;

internal record Release(Version Version,Uri Download,string Digest,long Bytes) {
    public const string Site="https://github.com/nihad-ibrahimov/lagtrace/releases";
    const string Latest="https://api.github.com/repos/nihad-ibrahimov/lagtrace/releases/latest";
    const long Max=256L*1024*1024;
    // Windows stores a trailing zero even when the release tag has three parts.
    internal static Version Canonical(Version v)=>v.Revision==0?new(v.Major,v.Minor,v.Build):v;
    public static readonly Version Current=Canonical(typeof(Release).Assembly.GetName().Version!);
    internal static Version BinaryVersion(FileVersionInfo info)=>
        Canonical(new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart));
    static readonly Lazy<HttpClient> Client=new(()=>{
        var c=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){MaxResponseContentBufferSize=1024*1024};
        c.DefaultRequestHeaders.UserAgent.ParseAdd("LagTrace/"+Current);
        return c;
    });
    public static Release? Parse(string json,Version current) {
        using var doc=JsonDocument.Parse(json);
        var root=doc.RootElement;
        if(root.GetProperty("draft").GetBoolean()||root.GetProperty("prerelease").GetBoolean())return null;
        var tag=root.GetProperty("tag_name").GetString();
        if(tag==null||!tag.StartsWith('v')||!Version.TryParse(tag[1..],out var v)||v.Build<0||
            "v"+Canonical(v)!=tag||v<=Canonical(current))return null;
        string expected=$"{Site}/download/{tag}/LagTrace.exe";
        foreach(var asset in root.GetProperty("assets").EnumerateArray()) {
            if(asset.GetProperty("name").GetString()!="LagTrace.exe")continue;
            if(asset.GetProperty("browser_download_url").GetString()!=expected)throw new InvalidDataException();
            var digest=asset.GetProperty("digest").GetString();
            long bytes=asset.GetProperty("size").GetInt64();
            if(digest==null||!digest.StartsWith("sha256:")||digest.Length!=71||!digest[7..].All(Uri.IsHexDigit)||
                bytes is <=0 or >Max)throw new InvalidDataException();
            return new(v,new(expected),digest[7..],bytes);
        }
        throw new InvalidDataException();
    }
    public static async Task<Release?> Check(CancellationToken token) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var result=await Client.Value.GetAsync(Latest,timeout.Token);
        return Parse(await result.EnsureSuccessStatusCode().Content.ReadAsStringAsync(timeout.Token),Current);
    }
    internal static bool TrustedRedirect(Uri? next)=>next is {IsAbsoluteUri:true,Scheme:"https",IsDefaultPort:true,UserInfo:""}&&
        next.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com";
    public async Task DownloadTo(string destination,CancellationToken token) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var uri=Download;
        for(int hop=0;hop<3;hop++) {
            using var result=await Client.Value.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            if((int)result.StatusCode is 301 or 302 or 303 or 307 or 308) {
                if(!TrustedRedirect(result.Headers.Location))throw new InvalidDataException();
                uri=result.Headers.Location!;continue;
            }
            using var stream=await result.EnsureSuccessStatusCode().Content.ReadAsStreamAsync(timeout.Token);
            await VerifyCopy(stream,destination,timeout.Token);
            var info=FileVersionInfo.GetVersionInfo(destination);
            if(info.ProductName!="LagTrace"||BinaryVersion(info)!=Version)
                throw new InvalidDataException();
            return;
        }
        throw new InvalidDataException();
    }
    internal async Task VerifyCopy(Stream source,string path,CancellationToken token) {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
        byte[] block=new byte[81920];long total=0;
        while(true) {
            int n=await source.ReadAsync(block,token);
            if(n==0)break;
            total+=n;if(total>Bytes)throw new InvalidDataException();
            hash.AppendData(block,0,n);
            await file.WriteAsync(block.AsMemory(0,n),token);
        }
        if(total!=Bytes||!Convert.ToHexString(hash.GetHashAndReset()).Equals(Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
    internal static bool Portable {
        get {
            #if PORTABLE_BUILD
            using var identity=WindowsIdentity.GetCurrent();
            return !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)&&
                string.Equals(Path.GetFileName(Environment.ProcessPath),"LagTrace.exe",StringComparison.OrdinalIgnoreCase);
#else
            return false;
#endif
        }
    }
    // Renaming the running portable EXE keeps its image mapped. No detached shell,
    // scheduled task or elevation. Leave one previous version for recovery.
    internal async Task Replace(string current,string staged,Action<string> start,Func<bool> busy,CancellationToken stop) {
        using var held=new FileStream(staged,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete,81920,true);
        if(held.Length!=Bytes||!Convert.ToHexString(await SHA256.HashDataAsync(held,stop)).Equals(Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        // Resume on the dispatcher before renaming. No window or game events interleave the swap.
        stop.ThrowIfCancellationRequested();
        if(busy())throw new OperationCanceledException();
        var previous=current+".previous";
        File.Move(current,previous,true);
        bool moved=false;
        try {
            File.Move(staged,current);moved=true;
            start(current);
        } catch {
            if(moved)File.Move(current,staged);
            File.Move(previous,current);
            throw;
        }
    }
}
internal record UpdatePrefs(bool Enabled=true,DateTimeOffset Last=default,string? Skip=null,DateTimeOffset Snooze=default) {
    public bool Due(DateTimeOffset now)=>Enabled&&(Last>now||now-Last>=TimeSpan.FromDays(1))&&now>=Snooze;
    public bool Show(Version version,DateTimeOffset now)=>Enabled&&Skip!=version.ToString()&&now>=Snooze;
    public static UpdatePrefs Load(string path) {
        try {return File.Exists(path)?JsonSerializer.Deserialize<UpdatePrefs>(File.ReadAllText(path))??new():new();}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException){return new(false);}
    }
}
