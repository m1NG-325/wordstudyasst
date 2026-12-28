using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
namespace WordStudyDesktop;

sealed record ModelChoice(string Path,string Kind,bool Bundled)
{
    public override string ToString()=>$"{(Kind=="speech"?"听力":"语言")} · {System.IO.Path.GetFileName(Path)}{(Bundled?"（随包）":"")}";
}
sealed class ModelCatalog(string root,string installed)
{
    internal string Folder=>Path.Combine(installed,"models");
    internal string DownloadFolder=>Path.Combine(Folder,".downloads");
    internal void MigrateLegacy(DesktopPreferences preferences){
        string legacy=Path.Combine(root,"models");
        var migrated=new List<string>();
        foreach(var pair in new[]{(legacy,Folder),(Path.Combine(root,"model-downloads"),DownloadFolder)}){
            if(Path.GetFullPath(pair.Item1).Equals(Path.GetFullPath(pair.Item2),StringComparison.OrdinalIgnoreCase)||!Directory.Exists(pair.Item1))continue;
            // Validate the entire source before writing; never follow directory links.
            var entries=SafeEntries(pair.Item1).ToArray();
            foreach(string source in entries.Where(Directory.Exists))Directory.CreateDirectory(ManagedPaths.Child(pair.Item2,Path.Combine(pair.Item2,Path.GetRelativePath(pair.Item1,source))));
            foreach(string source in entries.Where(File.Exists)){
                string destination=ManagedPaths.Child(pair.Item2,Path.Combine(pair.Item2,Path.GetRelativePath(pair.Item1,source)));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                if(!File.Exists(destination)){
                    string temporary=destination+"."+Guid.NewGuid().ToString("N")+".part";
                    try{File.Copy(source,temporary);if(!SameFile(source,temporary))throw new IOException("模型迁移校验失败，原文件已保留");File.Move(temporary,destination);}
                    finally{if(File.Exists(temporary))File.Delete(temporary);}
                }
                if(!SameFile(source,destination))throw new IOException("模型目录存在同名不同内容的文件，原模型已保留："+Path.GetFileName(source));
                migrated.Add(source);
            }
        }
        foreach(string key in new[]{"languageModel","speechModel"}){
            string selected=preferences.Text(key);if(selected.Length==0)continue;
            // A portable installation may have moved to another drive along with its sibling model directory.
            if(Path.IsPathFullyQualified(selected)&&!File.Exists(selected)&&!Directory.Exists(selected)){
                string drive=Path.GetPathRoot(Folder)!;
                string moved=Path.GetFullPath(Path.Combine(drive,selected[Path.GetPathRoot(selected)!.Length..]));
                string? dist=Directory.GetParent(Path.TrimEndingDirectorySeparator(installed))?.FullName;
                if(dist!=null&&Path.GetRelativePath(dist,moved).StartsWith("WordStudyDesktop-Portable-",StringComparison.OrdinalIgnoreCase)
                    &&moved.Contains(@"\models\",StringComparison.OrdinalIgnoreCase)
                    &&(key=="speechModel"?File.Exists(Path.Combine(moved,"am","final.mdl")):File.Exists(moved))){
                    preferences.Set(key,System.Text.Json.Nodes.JsonValue.Create(moved));
                    selected=moved;
                }
            }
            string? candidate=null;
            if(Path.GetFullPath(selected).StartsWith(Path.GetFullPath(legacy)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))candidate=Path.Combine(Folder,Path.GetRelativePath(legacy,selected));
            else{
                // Updates are installed beside the old version; rebind its model selection.
                string marker=Path.DirectorySeparatorChar+"models"+Path.DirectorySeparatorChar;
                int index=selected.LastIndexOf(marker,StringComparison.OrdinalIgnoreCase);
                if(index>=0)candidate=Path.Combine(Folder,selected[(index+marker.Length)..]);
            }
            if(candidate!=null&&(File.Exists(candidate)||Directory.Exists(candidate)))preferences.Set(key,System.Text.Json.Nodes.JsonValue.Create(candidate));
        }
        // Only verified copies are removed, after saved selections point at the new location.
        foreach(string source in migrated)File.Delete(source);
    }
    static IEnumerable<string> SafeEntries(string folder){
        ManagedPaths.Child(Path.GetDirectoryName(Path.GetFullPath(folder))!,folder);
        foreach(string entry in Directory.EnumerateFileSystemEntries(folder)){
            ManagedPaths.Child(folder,entry);yield return entry;
            if(Directory.Exists(entry))foreach(string child in SafeEntries(entry))yield return child;
        }
    }
    static bool SameFile(string first,string second){
        if(new FileInfo(first).Length!=new FileInfo(second).Length)return false;
        using var a=File.OpenRead(first);using var b=File.OpenRead(second);
        return System.Security.Cryptography.SHA256.HashData(a).SequenceEqual(System.Security.Cryptography.SHA256.HashData(b));
    }
    internal IEnumerable<ModelChoice> Choices(){
        foreach(var (folder,bundled) in new[]{(Folder,false)}){
            if(!Directory.Exists(folder))continue;
            foreach(var path in Directory.EnumerateFiles(folder,"*.gguf"))yield return new(path,"language",bundled);
            foreach(var path in Directory.EnumerateDirectories(folder).SelectMany(path=>new[]{path}.Concat(Directory.EnumerateDirectories(path))))if(Directory.Exists(Path.Combine(path,"conf"))&&Directory.Exists(Path.Combine(path,"am")))yield return new(path,"speech",bundled);
        }
    }
    internal async Task<string> Import(string source,IProgress<string> progress,CancellationToken cancellation){
        Directory.CreateDirectory(Folder);string suffix=Guid.NewGuid().ToString("N")[..8];
        if(Path.GetExtension(source).Equals(".gguf",StringComparison.OrdinalIgnoreCase)){
            await using var input=File.OpenRead(source);byte[] header=new byte[4];if(await input.ReadAsync(header,cancellation)!=4||!header.SequenceEqual("GGUF"u8.ToArray()))throw new IOException("不是有效 GGUF 模型");
            input.Position=0;string name=Regex.Replace(Path.GetFileNameWithoutExtension(source),@"[^\p{L}\p{N}._-]","_");
            string destination=Path.Combine(Folder,name+"-"+suffix+".gguf"),temporary=destination+".part";
            try{
                await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024,true)){
                    var block=new byte[1024*1024];long copied=0;int count;
                    while((count=await input.ReadAsync(block,cancellation))>0){await output.WriteAsync(block.AsMemory(0,count),cancellation);copied+=count;progress.Report($"正在导入模型 {copied/1048576.0:F0}/{input.Length/1048576.0:F0} MB");}
                }
                File.Move(temporary,destination);return destination;
            }finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        if(!Path.GetExtension(source).Equals(".zip",StringComparison.OrdinalIgnoreCase))throw new IOException("请选择 GGUF 语言模型或 Vosk ZIP");
        string target=Path.Combine(Folder,"vosk-"+suffix);Directory.CreateDirectory(target);
        await Task.Run(()=>{
            using var archive=ZipFile.OpenRead(source);long total=0;
            if(archive.Entries.Count>30000)throw new IOException("听力模型文件数量异常");
            foreach(var entry in archive.Entries){
                cancellation.ThrowIfCancellationRequested();
                if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("模型压缩包不允许链接");
                string file=DesktopUpdates.SafeDestination(target,entry.FullName);
                if(entry.FullName.EndsWith('/')){Directory.CreateDirectory(file);continue;}
                total+=entry.Length;if(total>4L*1024*1024*1024)throw new IOException("听力模型解压超过 4 GiB");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);using var input=entry.Open();using var output=new FileStream(file,FileMode.CreateNew);input.CopyTo(output);
            }
        },cancellation);
        var candidates=new[]{target}.Concat(Directory.EnumerateDirectories(target)).Where(path=>Directory.Exists(Path.Combine(path,"conf"))&&Directory.Exists(Path.Combine(path,"am"))).ToArray();
        if(candidates.Length!=1)throw new IOException("ZIP 未包含唯一的 Vosk 听力模型（需有 conf 和 am 目录）");
        return candidates[0];
    }
    internal void Delete(ModelChoice model){
        string path=Path.GetFullPath(model.Path),user=Path.GetFullPath(Folder)+Path.DirectorySeparatorChar,bundled=Path.GetFullPath(Path.Combine(installed,"models"))+Path.DirectorySeparatorChar;
        if(!path.StartsWith(user,StringComparison.OrdinalIgnoreCase)&&!path.StartsWith(bundled,StringComparison.OrdinalIgnoreCase))throw new IOException("模型不在应用管理目录中");
        ManagedPaths.Child(path.StartsWith(user,StringComparison.OrdinalIgnoreCase)?Folder:Path.Combine(installed,"models"),path);
        if(model.Kind=="language"){if(!path.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase))throw new IOException("无效模型文件");File.Delete(path);return;}
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||Directory.EnumerateFileSystemEntries(path,"*",SearchOption.AllDirectories).Any(entry=>(File.GetAttributes(entry)&FileAttributes.ReparsePoint)!=0))throw new IOException("模型目录包含链接，不能递归删除");
        Directory.Delete(path,true);
    }
}
