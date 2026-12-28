using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WordStudyDesktop;

sealed record DesktopRelease(Version Version,int Code,string Notes,bool Mandatory,string File,string Hash,Uri Url,string FullFile,string FullHash,Uri FullUrl,string RuntimeId)
{
    internal static DesktopRelease Parse(JsonObject value){
        string version=value["versionName"]?.ToString()??"";
        if(value["platform"]?.ToString()!="windows-x64"||!Regex.IsMatch(version,@"^\d+\.\d+\.\d+$"))throw new IOException("电脑版版本信息无效");
        string file=value["file"]!.ToString(),full=value["fullFile"]!.ToString();
        if(file!=$"WordStudyDesktop-Update-{version}.zip"||full!=$"WordStudyDesktop-Portable-{version}.zip")throw new IOException("电脑版更新文件名无效");
        string hash=value["sha256"]!.ToString(),fullHash=value["fullSha256"]!.ToString();
        if(!Regex.IsMatch(hash,"^[a-fA-F0-9]{64}$")||!Regex.IsMatch(fullHash,"^[a-fA-F0-9]{64}$"))throw new IOException("电脑版更新缺少校验值");
        return new(Version.Parse(version),value["versionCode"]!.GetValue<int>(),value["notes"]?.ToString()??"",value["mandatory"]?.GetValue<bool>()==true,file,hash,SafeUrl(value["downloadUrl"]!.ToString()),full,fullHash,SafeUrl(value["fullDownloadUrl"]!.ToString()),value["runtimeId"]?.ToString()??"");
    }
    internal static Uri SafeUrl(string value){var uri=new Uri(value);if(uri.Scheme!="https"||uri.Host.Length==0||uri.UserInfo.Length>0||uri.Fragment.Length>0)throw new IOException("更新地址必须为 HTTPS");return uri;}
}

sealed class DesktopUpdates(string root,string installed,Func<HttpMessageHandler>? handler=null)
{
    static readonly string[] ResourceFolders={"python","runtime","models","llama","licenses"};
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateHardLink(string file,string existing,IntPtr security);
    internal DesktopRelease? Available {get;set;}
    internal bool Blocks=>Available?.Mandatory==true;
    internal static string RuntimeId(JsonObject manifest){
        var entries=manifest["files"]!.AsArray().Where(entry=>{
            string name=entry!["file"]!.ToString();return ResourceFolders.Any(folder=>name.StartsWith(folder+"/",StringComparison.Ordinal))&&!name.Contains("/__pycache__/")&&!name.EndsWith(".pyc",StringComparison.Ordinal);
        }).OrderBy(entry=>entry!["file"]!.ToString(),StringComparer.Ordinal).Select(entry=>$"{entry!["file"]}:{entry["size"]}:{entry["sha256"]}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",entries)))).ToLowerInvariant();
    }
    internal bool CanUsePatch(DesktopRelease release){
        try{
            var manifest=JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(installed,"manifest.json")))!.AsObject();
            return release.RuntimeId.Length==64&&RuntimeId(manifest)==release.RuntimeId&&ResourceFolders.Where(name=>name!="models").All(name=>Directory.Exists(Path.Combine(installed,name)))&&manifest["files"]!.AsArray().Where(entry=>ResourceFolders.Any(folder=>entry!["file"]!.ToString().StartsWith(folder+"/"))).All(entry=>{string path=SafeDestination(installed,entry!["file"]!.ToString());return System.IO.File.Exists(path)&&new FileInfo(path).Length==entry["size"]!.GetValue<long>();});
        }catch{return false;}
    }
    internal async Task<string> Download(DesktopRelease release,bool full,IProgress<string> progress,CancellationToken cancellation){
        string folder=Path.Combine(root,"updates");Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,full?release.FullFile:release.File),expected=full?release.FullHash:release.Hash;
        if(System.IO.File.Exists(file)){
            using var cached=System.IO.File.OpenRead(file);
            if(Convert.ToHexString(await SHA256.HashDataAsync(cached,cancellation)).Equals(expected,StringComparison.OrdinalIgnoreCase))return file;
        }
        string temporary=file+"."+Guid.NewGuid().ToString("N")+".part";
        using var http=new HttpClient(handler?.Invoke()??new HttpClientHandler{AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(TimeSpan.FromMinutes(90));
        try{
            using var response=await http.GetAsync(full?release.FullUrl:release.Url,HttpCompletionOption.ResponseHeadersRead,timeout.Token);response.EnsureSuccessStatusCode();
            long total=response.Content.Headers.ContentLength??-1,received=0;
            if(total>8L*1024*1024*1024)throw new IOException("更新包大小异常");
            await using var input=await response.Content.ReadAsStreamAsync(timeout.Token);
            using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var watch=System.Diagnostics.Stopwatch.StartNew();var buffer=new byte[256*1024];int count;long last=0;
            await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,buffer.Length,true)){
                while(true){
                    using var stall=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);stall.CancelAfter(TimeSpan.FromSeconds(30));
                    count=await input.ReadAsync(buffer,stall.Token);if(count==0)break;
                    received+=count;if(received>8L*1024*1024*1024)throw new IOException("更新包超过大小限制");
                    await output.WriteAsync(buffer.AsMemory(0,count),timeout.Token);digest.AppendData(buffer,0,count);
                    if(watch.ElapsedMilliseconds-last>300){last=watch.ElapsedMilliseconds;progress.Report($"下载 {received/1048576.0:F1} / {(total>0?(total/1048576.0).ToString("F1"):"未知")} MB · {received/1048576.0/Math.Max(.1,watch.Elapsed.TotalSeconds):F1} MB/s");}
                }
            }
            if(total>=0&&received!=total)throw new IOException("下载未完成，请重试");
            if(!Convert.ToHexString(digest.GetHashAndReset()).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("更新包 SHA256 校验失败，已保留当前版本");
            System.IO.File.Move(temporary,file,true);return file;
        }finally{if(System.IO.File.Exists(temporary))System.IO.File.Delete(temporary);}
    }
    internal static string SafeDestination(string target,string relative){
        if(relative.Contains('\\')||relative.Contains(':')||Path.IsPathRooted(relative))throw new IOException("压缩包路径无效");
        string file=Path.GetFullPath(Path.Combine(target,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!file.StartsWith(Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("压缩包越界路径已阻止");
        return file;
    }
    internal async Task<string> Prepare(string archive,DesktopRelease release,bool full,IProgress<string> progress,CancellationToken cancellation){
        using var verifiedArchive=System.IO.File.Open(archive,FileMode.Open,FileAccess.Read,FileShare.Read);
        string expected=full?release.FullHash:release.Hash;
        if(!Convert.ToHexString(await SHA256.HashDataAsync(verifiedArchive,cancellation)).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("安装前更新包校验失败，当前版本保留");
        verifiedArchive.Position=0;
        if(!full&&!CanUsePatch(release))throw new IOException("当前运行库不匹配，请下载完整包");
        string parent=Path.GetDirectoryName(Path.GetFullPath(installed.TrimEnd(Path.DirectorySeparatorChar)))!;
        string target=Path.Combine(parent,"WordStudyDesktop-Portable-"+release.Version.ToString(3));
        if(Directory.Exists(target))target+="-"+DateTime.Now.ToString("yyyyMMddHHmmss")+"-"+Guid.NewGuid().ToString("N")[..6];
        Directory.CreateDirectory(target);
        // Only a new adjacent directory is written. Current application and user data stay intact.
        await Task.Run(()=>{
            foreach(string folder in ResourceFolders.Where(folder=>!full||folder=="models")){
                string source=Path.Combine(installed,folder);
                if(folder=="models"&&!Directory.Exists(source))continue;
                foreach(string path in Directory.EnumerateFiles(source,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=FileAttributes.ReparsePoint})){
                    cancellation.ThrowIfCancellationRequested();
                    if((System.IO.File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("运行库包含链接，请使用完整包");
                    string relative=Path.GetRelativePath(installed,path).Replace('\\','/');
                    if(relative.Contains("/__pycache__/")||relative.EndsWith(".pyc"))continue;
                    string destination=SafeDestination(target,relative);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    if(!CreateHardLink(destination,path,IntPtr.Zero))System.IO.File.Copy(path,destination);
                }
            }
            progress.Report("更新包已校验，正在准备新版目录…");
            using var zip=new ZipArchive(verifiedArchive,ZipArchiveMode.Read,true);string prefix="WordStudyDesktop-Portable-"+release.Version.ToString(3)+"/";
            long size=0;
            foreach(var entry in zip.Entries){
                cancellation.ThrowIfCancellationRequested();
                if(!entry.FullName.StartsWith(prefix,StringComparison.Ordinal)||((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("更新包目录无效");
                if(entry.FullName==prefix)continue;
                string destination=SafeDestination(target,entry.FullName[prefix.Length..]);
                if(entry.FullName.EndsWith('/')){Directory.CreateDirectory(destination);continue;}
                size+=entry.Length;if(size>10L*1024*1024*1024)throw new IOException("解压大小异常");
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if(System.IO.File.Exists(destination))throw new IOException("更新包与复用资源冲突，请使用完整包");
                using var input=entry.Open();using var output=new FileStream(destination,FileMode.CreateNew);input.CopyTo(output);
            }
            var manifest=JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(target,"manifest.json")))!.AsObject();
            if(manifest["version"]?.ToString()!=release.Version.ToString(3))throw new IOException("更新包版本不一致");
            foreach(var entry in manifest["files"]!.AsArray()){
                cancellation.ThrowIfCancellationRequested();string relative=entry!["file"]!.ToString();string file=SafeDestination(target,relative);
                using var stream=System.IO.File.OpenRead(file);
                if(stream.Length!=entry["size"]!.GetValue<long>()||!Convert.ToHexString(SHA256.HashData(stream)).Equals(entry["sha256"]!.ToString(),StringComparison.OrdinalIgnoreCase))throw new IOException("新版文件校验失败："+relative);
            }
            string? actual=System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(target,"WordStudyDesktop.exe")).FileVersion;
            if(!System.Version.TryParse(actual,out var executable)||executable.Major!=release.Version.Major||executable.Minor!=release.Version.Minor||executable.Build!=release.Version.Build)throw new IOException("新版程序版本校验失败");
        },cancellation);
        return Path.Combine(target,"WordStudyDesktop.exe");
    }
}
