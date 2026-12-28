using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;
static class ModelFreePackageChecks
{
    internal static async Task<JsonObject> Run(string archive,string output,string? existing=null){
        Directory.CreateDirectory(output);string installed=existing??AppContext.BaseDirectory;string version=typeof(ModelFreePackageChecks).Assembly.GetName().Version!.ToString(3);
        var manifest=JsonNode.Parse(File.ReadAllText(Path.Combine(installed,"manifest.json")))!.AsObject();
        if(manifest["files"]!.AsArray().Any(e=>e!["file"]!.ToString().StartsWith("models/")))throw new Exception("Models included in software manifest");
        if(Directory.Exists(Path.Combine(installed,"models")))throw new Exception("Model directory unexpectedly bundled");
        string worker=ReleaseIntegrity.Verify(installed);if(!File.Exists(worker))throw new Exception("Worker runtime missing");
        using var stream=File.OpenRead(archive);string hash=Convert.ToHexString(SHA256.HashData(stream));
        var release=new DesktopRelease(Version.Parse(version),Version.Parse(version).Major*1000000+Version.Parse(version).Minor*10000+Version.Parse(version).Build,"probe",false,Path.GetFileName(archive),hash,new("https://api.wordstudyasst.com/probe.zip"),"unused.zip",hash,new("https://api.wordstudyasst.com/unused.zip"),DesktopUpdates.RuntimeId(manifest));
        var updater=new DesktopUpdates(output,installed);if(!updater.CanUsePatch(release))throw new Exception("Model-free installation cannot use patch");
        string executable=await updater.Prepare(archive,release,false,new Progress<string>(),CancellationToken.None);
        if(!File.Exists(executable))throw new Exception("Prepared update missing executable");
        ReleaseIntegrity.Verify(Path.GetDirectoryName(executable)!);
        string withModels=Path.GetDirectoryName(executable)!;
        Directory.CreateDirectory(Path.Combine(withModels,"models","vosk-fixture","am"));
        File.WriteAllText(Path.Combine(withModels,"models","fixture.gguf"),"GGUF retained model");
        File.WriteAllText(Path.Combine(withModels,"models","vosk-fixture","am","test"),"speech retained model");
        var withModelUpdater=new DesktopUpdates(output,withModels);
        string patchExe=await withModelUpdater.Prepare(archive,release,false,new Progress<string>(),CancellationToken.None);
        string fullArchive=Path.Combine(Path.GetDirectoryName(archive)!,"WordStudyDesktop-Portable-"+version+".zip");
        using var fullStream=File.OpenRead(fullArchive);
        var fullRelease=release with{FullHash=Convert.ToHexString(SHA256.HashData(fullStream))};
        string fullExe=await withModelUpdater.Prepare(fullArchive,fullRelease,true,new Progress<string>(),CancellationToken.None);
        foreach(string candidate in new[]{patchExe,fullExe}){
            string folder=Path.GetDirectoryName(candidate)!;
            if(File.ReadAllText(Path.Combine(folder,"models","fixture.gguf"))!="GGUF retained model"||File.ReadAllText(Path.Combine(folder,"models","vosk-fixture","am","test"))!="speech retained model")throw new Exception("Update lost models");
            var prefs=new DesktopPreferences(Path.Combine(output,Guid.NewGuid().ToString("N")));
            prefs.Set("languageModel",JsonValue.Create(Path.Combine(withModels,"models","fixture.gguf")));
            new ModelCatalog(Path.Combine(output,"empty-data"),folder).MigrateLegacy(prefs);
            if(prefs.Text("languageModel")!=Path.Combine(folder,"models","fixture.gguf"))throw new Exception("Update selection not rebound");
        }
        return new(){["modelsBundled"]=false,["protectedRuntimeVerified"]=true,["patchWithoutModelsPassed"]=true,["patchRetainsModels"]=true,["fullRetainsModels"]=true,["preparedExecutable"]=executable};
    }
}
