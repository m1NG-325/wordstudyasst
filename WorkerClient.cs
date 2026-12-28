using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace WordStudyDesktop;
sealed class ModelUnavailableException(string message) : Exception(message);
sealed class WorkerClient : IDisposable
{
    Process? process;
    readonly SemaphoreSlim gate=new(1,1);
    readonly string directory,root;
    string activeData="";
    internal string SpeechModelPath {get;set;}="";
    internal string DataDirectory {get{var path=Account.AccountDirectory;Directory.CreateDirectory(path);return path;}}
    internal PublicClient Account {get;}
    internal JsonArray? LastModelEvents {get;private set;}
    internal WorkerClient(string directory,string data,System.Net.Http.HttpMessageHandler? accountHandler=null){this.directory=directory;root=data;Account=new(data,accountHandler);}
    internal async Task<JsonObject> Call(object request,CancellationToken token=default)
    {
        await gate.WaitAsync(token).ConfigureAwait(false);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try {
            var operation=System.Text.Json.JsonSerializer.SerializeToNode(request)?["op"]?.ToString();
            if(operation=="solve")LastModelEvents=null;

            string data=DataDirectory;
            if(activeData!=data){Dispose();activeData=data;}
            if(process is null||process.HasExited) {
                string script=ReleaseIntegrity.Verify(directory);
                string bundled=Path.Combine(directory,"python","python.exe");
                string python=File.Exists(bundled)?bundled:Environment.GetEnvironmentVariable("WORDSTUDY_PYTHON")??Path.Combine(directory,".venv","Scripts","python.exe");
                if(!File.Exists(python))throw new Exception("请将 WORDSTUDY_PYTHON 指向已安装依赖的 python.exe");
                var info=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                    StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
                info.ArgumentList.Add("-I");info.ArgumentList.Add("-u");info.ArgumentList.Add(script);info.ArgumentList.Add(data);

                info.Environment["PYTHONIOENCODING"]="utf-8";
                info.Environment["WORDSTUDY_CLIENT_VERSION"]=typeof(WorkerClient).Assembly.GetName().Version!.ToString(3);
                info.Environment["PYTHONNOUSERSITE"]="1";
                if(SpeechModelPath.Length>0)info.Environment["WORDSTUDY_SPEECH_MODEL"]=SpeechModelPath;
                process=Process.Start(info)??throw new Exception("无法启动识别进程");
                process.ErrorDataReceived+=(_,e)=>{if(e.Data!=null){try{File.AppendAllText(Path.Combine(data,"worker-errors.log"),e.Data+Environment.NewLine);}catch(IOException){}catch(UnauthorizedAccessException){}}};
                process.BeginErrorReadLine();
            }
            await process.StandardInput.WriteLineAsync(System.Text.Json.JsonSerializer.Serialize(request)).ConfigureAwait(false);
            await process.StandardInput.FlushAsync(timeout.Token).ConfigureAwait(false);
            string? line=await process.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            var result=JsonNode.Parse(line??throw new Exception("识别进程意外退出，请查看本地日志"))!.AsObject();
            if(operation=="solve")LastModelEvents=result["modelEvents"]?.DeepClone().AsArray();
            if(result["ok"]?.GetValue<bool>()!=true) {
                string message=result["error"]?.ToString()??"识别失败";
                if(result["errorCode"]?.ToString()=="model-unavailable")throw new ModelUnavailableException(message);
                throw new Exception(message);
            }
            return result;
        } catch(OperationCanceledException) when (!token.IsCancellationRequested){Dispose();throw new TimeoutException("本地识别服务30秒内未返回，已终止本次请求，请重试");}
        catch(OperationCanceledException){Dispose();throw;}
        finally{gate.Release();}
    }
    public void Dispose(){if(process is not null){try{if(!process.HasExited)process.Kill(true);}catch{}process.Dispose();process=null;}}
}
