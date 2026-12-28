using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Collections.Concurrent;

namespace WordStudyDesktop;
sealed class LocalModel : IDisposable
{
    Process? process;
    readonly ConcurrentQueue<string> startupErrors=new();
    internal async Task Start(string path,string directory,CancellationToken token)
    {
        using var http=new HttpClient(new HttpClientHandler{UseProxy=false}){Timeout=TimeSpan.FromSeconds(2)};
        async Task<bool> Ready() {
            try{using var response=await http.GetAsync("http://127.0.0.1:18741/health",token);return response.IsSuccessStatusCode;}
            catch(HttpRequestException){return false;}
            catch(TaskCanceledException){token.ThrowIfCancellationRequested();return false;}
        }
        if(await Ready())return;
        if(process is null||process.HasExited) {
        process?.Dispose();process=null;startupErrors.Clear();
        var executable=Path.Combine(directory,"llama","llama-server.exe");
        if(!File.Exists(executable))throw new Exception("缺少本地推理程序 llama/llama-server.exe");
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(path)!};
        foreach(var arg in new[]{"-m",Path.GetFileName(path),"-ngl","99","-c","4096","--port","18741","--host","127.0.0.1","--alias","local","-np","1","--no-webui"})info.ArgumentList.Add(arg);
        process=Process.Start(info)??throw new Exception("本地模型启动失败");
        process.OutputDataReceived+=(_,_)=>{};process.ErrorDataReceived+=(sender,e)=>{if(e.Data!=null){startupErrors.Enqueue(e.Data);while(startupErrors.Count>8)startupErrors.TryDequeue(out _);}};
        process.BeginOutputReadLine();process.BeginErrorReadLine();
        }
        var wait=Stopwatch.StartNew();
        try{while(wait.Elapsed<TimeSpan.FromSeconds(90)) {
            token.ThrowIfCancellationRequested();
            if(process.HasExited)throw new Exception("本地模型启动失败："+string.Join("\n",startupErrors));
            if(await Ready())return;
            await Task.Delay(500,token);
        }
        throw new Exception("模型启动90秒内未就绪，请检查模型与显卡驱动");
        }catch{Dispose();throw;}
    }
    public void Dispose(){if(process!=null){try{if(!process.HasExited)process.Kill(true);}catch{}process.Dispose();process=null;}}
}
