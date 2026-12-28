using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
namespace WordStudyDesktop;

sealed record ModelDownloadSpec(string Kind,string File,Uri Url,long Size,string Sha256);
static class ModelDownload
{
    internal static ModelDownloadSpec Language(bool mirror=false)=>new("language","qwen2.5-3b-instruct-q4_k_m.gguf",new(mirror?"https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/main/qwen2.5-3b-instruct-q4_k_m.gguf?download=true":"https://modelscope.cn/models/Qwen/Qwen2.5-3B-Instruct-GGUF/resolve/master/qwen2.5-3b-instruct-q4_k_m.gguf"),2104932768,"626b4a6678b86442240e33df819e00132d3ba7dddfe1cdc4fbb18e0a9615c62d");
    internal static ModelDownloadSpec Speech=>new("speech","vosk-model-small-en-us-0.15.zip",new("https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip"),41205931,"30f26242c4eb449f948e42cb302dd7a686cb29a3423a8367f99ff41780942498");
    internal static async Task<string> Fetch(ModelDownloadSpec spec,string folder,IProgress<string> progress,CancellationToken cancellation,HttpMessageHandler? handler=null){
        if(spec.Url.Scheme!="https"||Path.GetFileName(spec.File)!=spec.File||spec.Size<=0)throw new IOException("模型下载配置无效");
        Directory.CreateDirectory(folder);string destination=ManagedPaths.Child(folder,Path.Combine(folder,spec.File));
        if(File.Exists(destination)){using var cached=File.OpenRead(destination);if(cached.Length==spec.Size&&Convert.ToHexString(await SHA256.HashDataAsync(cached,cancellation)).Equals(spec.Sha256,StringComparison.OrdinalIgnoreCase))return destination;}
        string temporary=destination+"."+Guid.NewGuid().ToString("N")+".part";
        using var client=new HttpClient(handler??new HttpClientHandler()){Timeout=Timeout.InfiniteTimeSpan};
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WordStudyDesktop/"+typeof(ModelDownload).Assembly.GetName().Version!.ToString(3));
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation);deadline.CancelAfter(TimeSpan.FromMinutes(90));
        try{
            using var response=await client.GetAsync(spec.Url,HttpCompletionOption.ResponseHeadersRead,deadline.Token);response.EnsureSuccessStatusCode();
            if(response.RequestMessage?.RequestUri?.Scheme!="https")throw new IOException("模型下载必须使用 HTTPS");
            if(response.Content.Headers.ContentLength is long length&&length!=spec.Size)throw new IOException("模型大小与官方配置不符");
            await using var input=await response.Content.ReadAsStreamAsync(deadline.Token);using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received=0,last=0;var watch=System.Diagnostics.Stopwatch.StartNew();byte[] buffer=new byte[256*1024];
            await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,buffer.Length,true)){
                while(true){
                    using var stall=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);stall.CancelAfter(TimeSpan.FromSeconds(30));
                    int count=await input.ReadAsync(buffer,stall.Token);if(count==0)break;
                    received+=count;if(received>spec.Size)throw new IOException("模型超过预期大小");
                    await output.WriteAsync(buffer.AsMemory(0,count),deadline.Token);hash.AppendData(buffer,0,count);
                    if(watch.ElapsedMilliseconds-last>=250){last=watch.ElapsedMilliseconds;progress.Report($"下载模型 {received/1048576.0:F1}/{spec.Size/1048576.0:F1} MB · {100.0*received/spec.Size:F1}%");}
                }
            }
            if(received!=spec.Size||!Convert.ToHexString(hash.GetHashAndReset()).Equals(spec.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("模型下载不完整或 SHA256 校验失败，请重试或使用备用站");
            File.Move(temporary,destination,true);progress.Report("模型下载并校验完成，正在导入…");return destination;
        }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
}
