namespace AppShelf.Core;

public static class Versions
{
    /// <summary>
    /// True only if the first is really newer. A preview counts as older than its final version, so someone on a
    /// preview of the next release is never offered the older final one.
    /// </summary>
    public static bool IsNewer(string? candidate, string? current)
    {
        if (string.IsNullOrEmpty(candidate) || string.IsNullOrEmpty(current)) return false;
        var (a, previewA) = Split(candidate);
        var (b, previewB) = Split(current);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int c = Compare(i < a.Length ? a[i] : "0", i < b.Length ? b[i] : "0");
            if (c != 0) return c > 0;
        }
        if (previewA.Length == 0 || previewB.Length == 0) return previewA.Length == 0 && previewB.Length > 0;
        string[] x = previewA.Split('.'), y = previewB.Split('.');
        for (int i = 0; i < Math.Min(x.Length, y.Length); i++)
            if (Compare(x[i], y[i]) is var c and not 0) return c > 0;
        return x.Length > y.Length;
    }

    static (string[] Numbers, string Preview) Split(string v)
    {
        v = v.TrimStart('v', 'V').Split('+')[0];
        int dash = v.IndexOf('-');
        return dash < 0 ? (v.Split('.'), "") : (v[..dash].Split('.'), v[(dash + 1)..]);
    }

    static int Compare(string a, string b) => long.TryParse(a, out var x) && long.TryParse(b, out var y) ? x.CompareTo(y) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
}
