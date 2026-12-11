using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Stebet.SqlFormat;

// Directory nodes (including misses) and parsed glob patterns live for one CLI invocation.
internal sealed class Configuration
{
    private sealed record Section(Regex Pattern, Dictionary<string, string> Values);
    private sealed record Node(string Directory, List<Section> Sections, Node? Parent, bool ExtensionOnly)
    {
        public Dictionary<string, Style> StylesByExtension { get; } = new(StringComparer.Ordinal);
        public int SectionCount { get; } = Sections.Count + (Parent?.SectionCount ?? 0);
        public ulong LastMatches { get; set; }
        public Style? LastStyle { get; set; }
    }
    private readonly Dictionary<string, Node> directories = new(OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private Node? lastDirectory;

    public Style Resolve(string fullPath)
    {
        var directory = Path.GetDirectoryName(fullPath.AsSpan());
        var node = lastDirectory;
        if (node is null || !directory.SequenceEqual(node.Directory))
            lastDirectory = node = Load(directory.ToString());
        var extension = Path.GetExtension(fullPath.AsSpan());
        if (node.ExtensionOnly && node.StylesByExtension.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(extension, out var cached)) return cached;
        // Neighboring files commonly match the same globs even in nested configurations.
        bool cachePattern = !node.ExtensionOnly && node.SectionCount <= 64;
        ulong matches = cachePattern ? MatchSections(node, fullPath) : 0;
        if (cachePattern && node.LastStyle is { } last && node.LastMatches == matches) return last;
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Apply(node, fullPath, values);
        var style = Style.FromOptions(values);
        if (node.ExtensionOnly) node.StylesByExtension[extension.ToString()] = style;
        else if (cachePattern) { node.LastMatches = matches; node.LastStyle = style; }
        return style;
    }

    private static ulong MatchSections(Node node, ReadOnlySpan<char> fullPath)
    {
        if (Path.DirectorySeparatorChar == '/') return Match(node, fullPath);
        char[]? rented = null;
        Span<char> normalized = fullPath.Length <= 512 ? stackalloc char[fullPath.Length]
            : (rented = ArrayPool<char>.Shared.Rent(fullPath.Length)).AsSpan(0, fullPath.Length);
        try
        {
            fullPath.Replace(normalized, Path.DirectorySeparatorChar, '/');
            return Match(node, normalized);
        }
        finally { if (rented is not null) ArrayPool<char>.Shared.Return(rented); }

        static ulong Match(Node current, ReadOnlySpan<char> path)
        {
            ulong mask = current.Parent is { } parent ? Match(parent, path) : 0;
            var relative = path[current.Directory.Length..].TrimStart('/');
            foreach (var section in current.Sections)
                mask = (mask << 1) | (section.Pattern.IsMatch(relative) ? 1UL : 0);
            return mask;
        }
    }

    private static void Apply(Node node, string file, Dictionary<string, string> values)
    {
        if (node.Parent is not null) Apply(node.Parent, file, values);
        if (node.Sections.Count == 0) return;
        var relative = Path.GetRelativePath(node.Directory, file).Replace(Path.DirectorySeparatorChar, '/');
        foreach (var section in node.Sections)
        {
            if (!section.Pattern.IsMatch(relative)) continue;
            foreach (var (key, value) in section.Values)
                if (value == "unset") values.Remove(key);
                else values[key] = value;
        }
    }

    private Node Load(string directory)
    {
        if (directories.TryGetValue(directory, out var cached)) return cached;
        var sections = new List<Section>();
        var config = Path.Combine(directory, ".editorconfig");
        bool root = false, extensionOnly = true;
        if (File.Exists(config))
        {
            string? glob = null;
            Section? section = null;
            foreach (var raw in File.ReadLines(config))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] is ';' or '#') continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    glob = line[1..^1];
                    section = null;
                    continue;
                }
                var equals = line.IndexOf('=');
                if (equals < 0) continue;
                var key = line[..equals].Trim().ToLowerInvariant();
                if (glob is null)
                {
                    if (key == "root") root = line.AsSpan(equals + 1).Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!Style.IsFormatterOption(key)) continue;
                if (section is null)
                {
                    extensionOnly &= glob == "*" || glob.StartsWith("*.", StringComparison.Ordinal) && glob.Length > 2
                        && glob.AsSpan(2).IndexOfAnyExceptInRange('a', 'z') < 0;
                    section = new(Glob(glob), new(StringComparer.OrdinalIgnoreCase));
                    sections.Add(section);
                }
                // Normalize the original spelling before applying inheritance and unset.
                if (key == "sql_control_flow_collapse_length") key = "sql_tsql_control_flow_collapse_length";
                var value = line[(equals + 1)..].Trim().ToLowerInvariant();
                section.Values[key] = value;
            }
        }
        var parentDirectory = root ? null : Path.GetDirectoryName(directory);
        var parent = parentDirectory is null ? null : Load(parentDirectory);
        return directories[directory] = new(directory, sections, parent, extensionOnly && (parent?.ExtensionOnly ?? true));
    }

    private static Regex Glob(string glob)
    {
        var pattern = new StringBuilder(@"\A");
        if (!glob.Contains('/')) pattern.Append("(?:.*/)?");
        int braces = 0;
        for (int i = glob.StartsWith('/') ? 1 : 0; i < glob.Length; i++)
        {
            switch (glob[i])
            {
                case '\\' when i + 1 < glob.Length: pattern.Append(Regex.Escape(glob[++i].ToString())); break;
                case '*' when i + 1 < glob.Length && glob[i + 1] == '*':
                    i++;
                    if (i + 1 < glob.Length && glob[i + 1] == '/') { i++; pattern.Append("(?:.*/)?"); }
                    else pattern.Append(".*");
                    break;
                case '*': pattern.Append("[^/]*"); break;
                case '?': pattern.Append("[^/]"); break;
                case '{': braces++; pattern.Append("(?:"); break;
                case '}' when braces > 0: braces--; pattern.Append(')'); break;
                case ',' when braces > 0: pattern.Append('|'); break;
                case '[' when glob.IndexOf(']', i + 1) is var end && end > i + 1:
                    pattern.Append('[');
                    if (glob[i + 1] == '!') { pattern.Append('^'); i++; }
                    pattern.Append(glob.AsSpan(i + 1, end - i - 1)).Append(']');
                    i = end;
                    break;
                default: pattern.Append(Regex.Escape(glob[i].ToString())); break;
            }
        }
        return new Regex(pattern.Append(@"\z").ToString(), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }
}
