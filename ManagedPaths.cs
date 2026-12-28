using System.IO;
namespace WordStudyDesktop;

static class ManagedPaths
{
    internal static string Child(string root,string candidate){
        root=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);string path=Path.GetFullPath(candidate);
        if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("路径不在应用管理目录中");
        for(string? current=path;current!=null;current=Path.GetDirectoryName(current)){
            if((File.Exists(current)||Directory.Exists(current))&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("管理路径包含链接，已停止操作");
            if(current.Equals(root,StringComparison.OrdinalIgnoreCase))break;
        }
        return path;
    }
}
