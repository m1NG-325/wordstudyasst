using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class PortableModelChecks
{
    internal static JsonObject Run(string output){
        string installed=Path.Combine(output,"software"),data=Path.Combine(output,"appdata");
        Directory.CreateDirectory(Path.Combine(data,"models","vosk-test","am"));
        Directory.CreateDirectory(Path.Combine(data,"models","vosk-test","conf"));
        Directory.CreateDirectory(Path.Combine(data,"model-downloads"));
        File.WriteAllText(Path.Combine(data,"models","language.gguf"),"GGUF fixture");
        File.WriteAllText(Path.Combine(data,"models","vosk-test","am","final.mdl"),"speech fixture");
        File.WriteAllText(Path.Combine(data,"model-downloads","speech.zip"),"zip fixture");
        var preferences=new DesktopPreferences(data);
        preferences.Set("languageModel",JsonValue.Create(Path.Combine(data,"models","language.gguf")));
        preferences.Set("speechModel",JsonValue.Create(Path.Combine(data,"models","vosk-test")));
        var catalog=new ModelCatalog(data,installed);catalog.MigrateLegacy(preferences);
        if(catalog.Folder!=Path.Combine(installed,"models")||catalog.DownloadFolder!=Path.Combine(installed,"models",".downloads"))throw new Exception("Model storage not portable");
        if(File.ReadAllText(Path.Combine(catalog.Folder,"language.gguf"))!="GGUF fixture"||!File.Exists(Path.Combine(catalog.DownloadFolder,"speech.zip")))throw new Exception("Migration content differs");
        if(Directory.EnumerateFiles(data,"*",SearchOption.AllDirectories).Any(p=>p.EndsWith(".gguf")||p.EndsWith(".zip")||p.EndsWith(".mdl")))throw new Exception("Legacy model files left behind");
        if(preferences.Text("languageModel")!=Path.Combine(catalog.Folder,"language.gguf")||preferences.Text("speechModel")!=Path.Combine(catalog.Folder,"vosk-test"))throw new Exception("Selections not migrated");
        if(catalog.Choices().Count()!=2)throw new Exception("Duplicate/missing models");
        catalog.MigrateLegacy(preferences); // Retry is idempotent.
        preferences.Set("languageModel",JsonValue.Create(Path.Combine(output,"old-software","models","language.gguf")));
        catalog.MigrateLegacy(preferences);
        if(preferences.Text("languageModel")!=Path.Combine(catalog.Folder,"language.gguf"))throw new Exception("Updated installation not rebound");
        string original=Path.Combine(data,"models","language.gguf");File.WriteAllText(original,"different original");
        bool rejected=false;try{catalog.MigrateLegacy(preferences);}catch(IOException){rejected=true;}
        if(!rejected||File.ReadAllText(original)!="different original"||File.ReadAllText(Path.Combine(catalog.Folder,"language.gguf"))!="GGUF fixture")throw new Exception("Conflict caused data loss");
        return new(){["portableStorage"]=true,["languageAndSpeechMigrated"]=true,["cacheMigrated"]=true,["legacyFilesRemovedAfterVerification"]=true,["idempotent"]=true,["upgradeRebind"]=true,["conflictPreservesBoth"]=true};
    }
}
