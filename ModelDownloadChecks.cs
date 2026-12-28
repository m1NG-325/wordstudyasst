using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;
static class ModelDownloadChecks
{
    sealed class Reply(byte[] payload,long? length=null) : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){token.ThrowIfCancellationRequested();var result=new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new ByteArrayContent(payload)};if(length!=null)result.Content.Headers.ContentLength=length;return Task.FromResult(result);}
    }
    internal static async Task<JsonObject> Run(string output){
        Directory.CreateDirectory(output);byte[] good="GGUF fixture model"u8.ToArray();string hash=Convert.ToHexString(SHA256.HashData(good));
        var spec=new ModelDownloadSpec("language","fixture.gguf",new("https://models.example/fixture.gguf"),good.Length,hash);var progress=new Progress<string>();int checks=0;
        string file=await ModelDownload.Fetch(spec,output,progress,CancellationToken.None,new Reply(good));if(!File.ReadAllBytes(file).SequenceEqual(good))throw new Exception("Download differs");checks++;
        // Cached verified data must survive retries and cancellation.
        string cached=await ModelDownload.Fetch(spec,output,progress,CancellationToken.None,new Reply([]));if(cached!=file)throw new Exception("Cache ignored");checks++;
        var uncached=spec with{File="new.gguf"};
        foreach(var bad in new[]{new Reply("BAD! broken model"u8.ToArray(),good.Length),new Reply(good[..3],good.Length),new Reply(good,good.Length+1)}){
            try{await ModelDownload.Fetch(uncached,output,progress,CancellationToken.None,bad);throw new Exception("Bad content accepted");}catch(IOException){checks++;}
            if(File.Exists(Path.Combine(output,uncached.File))||Directory.EnumerateFiles(output,"*.part").Any())throw new Exception("Partial model installed");
        }
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();try{await ModelDownload.Fetch(uncached,output,progress,cancelled.Token,new Reply(good));throw new Exception("Cancellation ignored");}catch(OperationCanceledException){checks++;}
        try{await ModelDownload.Fetch(spec with{Url=new("http://models.example/unsafe")},output,progress,CancellationToken.None,new Reply(good));throw new Exception("HTTP accepted");}catch(IOException){checks++;}
        return new(){["checks"]=checks,["sha256Verified"]=true,["partialCleanup"]=true,["cancellation"]=true,["liveNetworkUsed"]=false};
    }
}
