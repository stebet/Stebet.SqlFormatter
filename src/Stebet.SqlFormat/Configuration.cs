using System.Globalization;
using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;

namespace Stebet.SqlFormat;

internal enum LetterCase { Upper, Lower, Preserve }
internal enum SqlDialect { TSql, Standard }

internal sealed record Style
{
    public SqlDialect Dialect { get; init; } = SqlDialect.TSql;
    public LetterCase? BatchCase { get; init; }
    public bool BlankLineAfterGo { get; init; } = true;
    public bool BlankLineAfterVariableGroup { get; init; } = true;
    public bool DeclareAssignmentNewLine { get; init; } = true;
    public int IndentSize { get; init; } = 2;
    public int TabWidth { get; init; } = 2;
    public bool UseTabs { get; init; }
    public bool FinalNewline { get; init; } = true;
    public string? Newline { get; init; }
    public int LineLength { get; init; } = 120;
    public LetterCase Keywords { get; init; } = LetterCase.Upper;
    public LetterCase Functions { get; init; } = LetterCase.Upper;
    public LetterCase Types { get; init; } = LetterCase.Upper;
    public bool RightAlign { get; init; } = true;
    public bool ScopedJoins { get; init; } = true;
    public bool JoinedColumnFirst { get; init; } = true;
    public int DmlLength { get; init; } = 75;
    public int SubqueryLength { get; init; } = 100;
    public int ParenthesesLength { get; init; } = 100;
    public int DdlLength { get; init; } = 200;
    public int ControlFlowLength { get; init; } = 100;
    public int CaseLength { get; init; } = 100;
}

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
        var style = new Style();
        int tabWidth = values.TryGetValue("tab_width", out var width) ? Number("tab_width", width, 1, 256)
            : values.TryGetValue("indent_size", out var size) && size != "tab" ? Number("indent_size", size, 1, 256) : style.TabWidth;
        style = style with { TabWidth = tabWidth };
        foreach (var (key, value) in values)
        {
            style = key switch
            {
                "indent_style" => style with { UseTabs = Choice(key, value, "tab", "space") },
                "indent_size" => style with { IndentSize = value == "tab" ? tabWidth : Number(key, value, 1, 256) },
                "end_of_line" => style with { Newline = value switch { "lf" => "\n", "crlf" => "\r\n", "cr" => "\r", _ => throw Invalid(key, value) } },
                "insert_final_newline" => style with { FinalNewline = Choice(key, value, "true", "false") },
                "max_line_length" => style with { LineLength = value == "off" ? int.MaxValue : Number(key, value, 1) },
                "sql_keyword_case" => style with { Keywords = Casing(key, value) },
                "sql_function_case" => style with { Functions = Casing(key, value) },
                "sql_type_case" => style with { Types = Casing(key, value) },
                "sql_clause_alignment" => style with { RightAlign = Choice(key, value, "right", "left") },
                "sql_join_indentation" => style with { ScopedJoins = Choice(key, value, "scoped", "flat") },
                "sql_join_condition_order" => style with { JoinedColumnFirst = Choice(key, value, "joined_first", "preserve") },
                "sql_dml_collapse_length" => style with { DmlLength = Number(key, value) },
                "sql_subquery_collapse_length" => style with { SubqueryLength = Number(key, value) },
                "sql_parentheses_collapse_length" => style with { ParenthesesLength = Number(key, value) },
                "sql_ddl_collapse_length" => style with { DdlLength = Number(key, value) },
                "sql_dialect" => style with { Dialect = value switch { "standard" => SqlDialect.Standard, "tsql" => SqlDialect.TSql, _ => throw Invalid(key, value) } },
                "sql_tsql_control_flow_collapse_length" => style with { ControlFlowLength = Number(key, value) },
                "sql_tsql_batch_separator_case" => style with { BatchCase = Casing(key, value) },
                "sql_tsql_blank_line_after_go" => style with { BlankLineAfterGo = Choice(key, value, "true", "false") },
                "sql_tsql_blank_line_after_variable_group" => style with { BlankLineAfterVariableGroup = Choice(key, value, "true", "false") },
                "sql_tsql_declare_assignment_new_line" => style with { DeclareAssignmentNewLine = Choice(key, value, "true", "false") },
                "sql_case_collapse_length" => style with { CaseLength = Number(key, value) },
                _ when key.StartsWith("sql_", StringComparison.Ordinal) => throw new FormatException($"Unknown SQL setting '{key}'."),
                _ => style
            };
        }
        if (style.UseTabs && !values.ContainsKey("indent_size"))
            style = style with { IndentSize = tabWidth };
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
            foreach (var raw in File.ReadLines(config))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] is ';' or '#') continue;
                if (line[0] == '[' && line[^1] == ']')
                {
                    var glob = line[1..^1];
                    extensionOnly &= glob == "*" || glob.StartsWith("*.", StringComparison.Ordinal) && glob.Length > 2
                        && glob.AsSpan(2).IndexOfAnyExceptInRange('a', 'z') < 0;
                    sections.Add(new(Glob(glob), new(StringComparer.OrdinalIgnoreCase)));
                    continue;
                }
                var equals = line.IndexOf('=');
                if (equals < 0) continue;
                var key = line[..equals].Trim().ToLowerInvariant();
                // Normalize the original spelling before applying inheritance and unset.
                if (key == "sql_control_flow_collapse_length") key = "sql_tsql_control_flow_collapse_length";
                var value = line[(equals + 1)..].Trim().ToLowerInvariant();
                if (sections.Count > 0) sections[^1].Values[key] = value;
                else if (key == "root") root = value == "true";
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

    private static FormatException Invalid(string key, string value) => new($"Invalid {key} value '{value}'.");
    private static bool Choice(string key, string value, string yes, string no)
    {
        if (value == yes) return true;
        if (value == no) return false;
        throw Invalid(key, value);
    }
    private static LetterCase Casing(string key, string value) => value switch
        { "upper" => LetterCase.Upper, "lower" => LetterCase.Lower, "preserve" => LetterCase.Preserve, _ => throw Invalid(key, value) };
    private static int Number(string key, string value, int min = 0, int max = int.MaxValue) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n : throw Invalid(key, value);
}
