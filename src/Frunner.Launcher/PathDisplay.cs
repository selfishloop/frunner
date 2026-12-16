namespace Frunner.Launcher;

/// <summary>Satırlarda gösterilen yolu kısaltır: kök + … + sığan son klasörler.</summary>
public static class PathDisplay
{
    public static string Shorten(string path, int maxChars)
    {
        if (path.Length <= maxChars) return path;
        var root = Root(path);
        var rest = path[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var budget = maxChars - root.Length - 1; // "…"

        var tail = new List<string>();
        int used = 0;
        for (int i = rest.Length - 1; i >= 0; i--)
        {
            int cost = rest[i].Length + 1; // başındaki "\"
            if (used + cost > budget) break;
            tail.Insert(0, rest[i]);
            used += cost;
        }
        if (tail.Count == 0)
        {
            var last = rest.Length > 0 ? rest[^1] : path;
            var keep = Math.Max(0, budget);
            return root + "…" + (keep >= last.Length ? last : last[^keep..]);
        }
        return root + "…\\" + string.Join('\\', tail);
    }

    static string Root(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            // \\sunucu\pay\
            int server = path.IndexOf('\\', 2);
            int share = server < 0 ? -1 : path.IndexOf('\\', server + 1);
            return share < 0 ? path : path[..(share + 1)];
        }
        return path.Length >= 3 && path[1] == ':' && path[2] == '\\' ? path[..3] : "";
    }
}
