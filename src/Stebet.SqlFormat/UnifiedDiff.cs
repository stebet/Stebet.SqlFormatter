namespace Stebet.SqlFormat;

internal static class UnifiedDiff
{
    private const int Context = 3;
    private readonly record struct Change(int Old, int New, int Removed, int Added);

    public static void Write(TextWriter output, string path, ReadOnlySpan<char> before, ReadOnlySpan<char> after)
    {
        var original = Lines(before);
        var formatted = Lines(after);
        var changes = Compare(original, formatted);
        if (changes.Count == 0) return;

        var name = Path.GetRelativePath(Environment.CurrentDirectory, path).Replace(Path.DirectorySeparatorChar, '/');
        output.Write($"--- {Header("a/" + name)}\n+++ {Header("b/" + name)}\n");
        for (int first = 0; first < changes.Count;)
        {
            int last = first;
            while (last + 1 < changes.Count &&
                changes[last + 1].Old - (changes[last].Old + changes[last].Removed) <= 2 * Context)
                last++;

            var start = changes[first];
            var end = changes[last];
            int oldLine = Math.Max(0, start.Old - Context);
            int newLine = Math.Max(0, start.New - Context);
            int oldEnd = Math.Min(original.Length, end.Old + end.Removed + Context);
            int newEnd = Math.Min(formatted.Length, end.New + end.Added + Context);
            output.Write($"@@ -{Range(oldLine, oldEnd)} +{Range(newLine, newEnd)} @@\n");
            for (int i = first; i <= last; i++)
            {
                var change = changes[i];
                while (oldLine < change.Old) WriteLine(output, ' ', original[oldLine++]);
                for (int j = 0; j < change.Removed; j++) WriteLine(output, '-', original[oldLine++]);
                for (int j = 0; j < change.Added; j++) WriteLine(output, '+', formatted[change.New + j]);
            }
            while (oldLine < oldEnd) WriteLine(output, ' ', original[oldLine++]);
            first = last + 1;
        }
    }

    private static string Header(string path) => path.AsSpan().ContainsAny("\\\"\t\r\n")
        ? "\"" + path.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\t", "\\t")
            .Replace("\r", "\\r").Replace("\n", "\\n") + "\""
        : path;

    private static string Range(int start, int end) => (end - start) switch
    {
        0 => $"{start},0",
        1 => $"{start + 1}",
        _ => $"{start + 1},{end - start}"
    };

    private static void WriteLine(TextWriter output, char prefix, string line)
    {
        output.Write(prefix);
        output.Write(line);
        if (!line.EndsWith('\n')) output.Write("\n\\ No newline at end of file\n");
    }

    // Keep the terminators so CRLF conversions and a missing final newline are real edits.
    private static string[] Lines(ReadOnlySpan<char> text)
    {
        var lines = new List<string>();
        while (!text.IsEmpty)
        {
            int length = text.IndexOf('\n') + 1;
            if (length == 0) length = text.Length;
            lines.Add(text[..length].ToString());
            text = text[length..];
        }
        return lines.ToArray();
    }

    private static List<Change> Compare(ReadOnlySpan<string> a, ReadOnlySpan<string> b)
    {
        int prefix = a.CommonPrefixLength(b);
        a = a[prefix..];
        b = b[prefix..];
        while (!a.IsEmpty && !b.IsEmpty && a[^1] == b[^1])
        {
            a = a[..^1];
            b = b[..^1];
        }
        if (a.IsEmpty && b.IsEmpty) return [];

        // Myers shortest edit path. At depth d, entry i records how far we got
        // in a after i deletions, d - i insertions and any matching lines.
        // Limit the trace to ~2 MiB. For extensive rewrites, show the entire
        // changed region rather than spending quadratic time and space on it.
        const int limit = 1024;
        if (!a.IsEmpty && !b.IsEmpty && Math.Abs(a.Length - b.Length) <= limit)
        {
            var trace = new List<int[]> { new int[1] };
            for (int d = 1; d <= limit; d++)
            {
                var previous = trace[^1];
                var current = new int[d + 1];
                for (int i = 0; i <= d; i++)
                {
                    int x = Delete(previous, i) ? previous[i - 1] + 1 : previous[i];
                    int y = x + d - 2 * i;
                    while (x < a.Length && y < b.Length && a[x] == b[y]) { x++; y++; }
                    if (x == a.Length && y == b.Length) return Backtrack(trace, i, prefix);
                    current[i] = x;
                }
                trace.Add(current);
            }
        }
        return [new(prefix, prefix, a.Length, b.Length)];
    }

    private static bool Delete(int[] previous, int i) =>
        i > 0 && (i == previous.Length || previous[i - 1] >= previous[i]);

    private static List<Change> Backtrack(List<int[]> trace, int i, int prefix)
    {
        var changes = new List<Change>();
        for (int d = trace.Count - 1; d >= 0; d--)
        {
            bool delete = Delete(trace[d], i);
            if (delete) i--;
            int x = prefix + trace[d][i];
            int y = x + d - 2 * i;
            int removed = delete ? 1 : 0, added = delete ? 0 : 1;
            // Coalesce adjacent edits so replacements always print deletions first.
            if (changes.Count > 0 && changes[^1] is var next && next.Old == x + removed && next.New == y + added)
                changes[^1] = new(x, y, next.Removed + removed, next.Added + added);
            else
                changes.Add(new(x, y, removed, added));
        }
        changes.Reverse();
        return changes;
    }
}
