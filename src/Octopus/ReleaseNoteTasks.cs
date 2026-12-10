using System.Text.RegularExpressions;

namespace EnCurso;

internal sealed record ReleaseNoteTask(int Id, string Title)
{
    public override string ToString() => $"#{Id} {Title}";
}

internal static class ReleaseNoteTasks
{
    // Full Markdown emitted by Rls Notes AZ. The link and the printed ID
    // must identify the same task, even when the title mentions other items.
    private static readonly Regex TaskLine = new(
        @"^- Task #(?<id>[0-9]+) - \[(?<title>.*)\]\((?<url>https://[^\s]+)\)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static List<ReleaseNoteTask> Read(IEnumerable<string> lines, SprintSource source)
    {
        var org = source.NormalizeProject().Organization;
        var result = new List<ReleaseNoteTask>();
        var seen = new HashSet<int>();
        foreach (var line in lines)
        {
            var match = TaskLine.Match(line.Trim());
            if (!match.Success || !int.TryParse(match.Groups["id"].Value, out var id) || id < 1 ||
                !Uri.TryCreate(match.Groups["url"].Value, UriKind.Absolute, out var uri)) continue;
            var path = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            bool isOrg = uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase)
                ? path.Length >= 4 && path[0].Equals(org, StringComparison.OrdinalIgnoreCase)
                : uri.Host.Equals(org + ".visualstudio.com", StringComparison.OrdinalIgnoreCase);
            if (!isOrg || path.Length < 3 || !path[^3].Equals("_workitems", StringComparison.OrdinalIgnoreCase) ||
                !path[^2].Equals("edit", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(path[^1], out var linkedId) || linkedId != id || !seen.Add(id)) continue;
            var title = Regex.Replace(match.Groups["title"].Value, @"\\([\\\[\]])", "$1");
            result.Add(new ReleaseNoteTask(id, title));
        }
        return result;
    }
}
