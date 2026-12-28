using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class AnnouncementState
{
    internal static List<JsonObject> Unseen(IEnumerable<JsonObject> items,string seen){
        var known=seen.Split('|',StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        return items.Where(item=>item["kind"]?.ToString()=="announcement"&&item["id"]?.ToString() is {Length:>0} id&&!known.Contains(id)).GroupBy(item=>item["id"]!.ToString()).Select(group=>group.First()).ToList();
    }
    internal static string Remember(string seen,IEnumerable<JsonObject> shown)=>string.Join('|',seen.Split('|',StringSplitOptions.RemoveEmptyEntries).Concat(shown.Select(item=>item["id"]!.ToString())).Distinct());
}
