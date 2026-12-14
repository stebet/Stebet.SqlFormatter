using System.Text.Json.Nodes;

namespace Stebet.SqlFormat;

internal sealed record SqlDocument(string Uri, string? FilePath, int Version, string Text)
{
    private const string Source = "Stebet SQL Formatter";
    public const string FixAll = "source.fixAll.stebetSqlFormatter";

    // A CLI Configuration caches directory lookups. Re-read on each operation so edits to
    // inherited EditorConfig files also apply to documents that have been open for hours.
    private Style Resolve()
    {
        if (FilePath is null) return new Style();
        var configuration = new Configuration();
        try { return configuration.Resolve(FilePath); }
        catch (SettingException e)
        {
            throw new FormatException($"{configuration.SettingLocation(FilePath, e.Key)}: {e.Message}", e);
        }
    }

    public string Explain()
    {
        if (FilePath is null) return "Save the SQL file to resolve its EditorConfig settings.";
        using var report = new StringWriter();
        new Configuration().Explain(FilePath, report);
        return report.ToString();
    }

    public JsonObject? Diagnostic()
    {
        int offset = SqlFormatter.FirstDifference(Text, Resolve());
        return offset < 0 ? null : At(offset, 2, "SQL001", "SQL formatting differs");
    }

    public JsonObject Error(Exception e) => At(e is SqlException sql ? sql.Offset : 0, 1, "SQL002", e.Message);

    private JsonObject At(int offset, int severity, string code, string message)
    {
        int end = offset;
        if (end < Text.Length && Text[end] is not ('\r' or '\n'))
            end += char.IsSurrogatePair(Text, end) ? 2 : 1;
        return new()
        {
            ["source"] = Source, ["code"] = code, ["severity"] = severity,
            ["message"] = message, ["range"] = Range(offset, end)
        };
    }

    public JsonArray Actions(JsonObject context, bool versioned)
    {
        var only = context["only"] as JsonArray;
        bool Requested(string kind) => only is null || only.Any(item =>
            item is not null && (kind == (string?)item || kind.StartsWith((string?)item + ".", StringComparison.Ordinal)));

        var diagnostic = (context["diagnostics"] as JsonArray)?.FirstOrDefault(d =>
            (string?)d?["source"] == Source && (string?)d?["code"] == "SQL001");
        bool quickFix = diagnostic is not null && Requested("quickfix");
        bool fixAll = only is not null && Requested(FixAll);
        if (!quickFix && !fixAll) return [];
        var edits = Edits();
        if (edits.Count == 0) return [];

        var edit = new JsonObject();
        if (versioned)
            edit["documentChanges"] = new JsonArray(new JsonObject
            {
                ["textDocument"] = new JsonObject { ["uri"] = Uri, ["version"] = Version },
                ["edits"] = edits
            });
        else edit["changes"] = new JsonObject { [Uri] = edits };

        var actions = new JsonArray();
        if (quickFix) actions.Add((JsonNode)new JsonObject
        {
            ["title"] = "Format SQL file", ["kind"] = "quickfix", ["isPreferred"] = true,
            ["diagnostics"] = new JsonArray(diagnostic!.DeepClone()), ["edit"] = edit
        });
        if (fixAll) actions.Add((JsonNode)new JsonObject
        {
            ["title"] = "Fix all SQL formatting", ["kind"] = FixAll, ["edit"] = quickFix ? edit.DeepClone() : edit
        });
        return actions;
    }

    public JsonArray Edits(JsonObject? selection = null)
    {
        var style = Resolve();
        int start = 0, end = Text.Length;
        if (selection is not null)
        {
            start = Offset(selection["start"]);
            end = Offset(selection["end"]);
            // Keep whitespace separating the selection from adjacent SQL intact.
            while (start < end && char.IsWhiteSpace(Text[start])) start++;
            while (end > start && char.IsWhiteSpace(Text[end - 1])) end--;
            if (start >= end) return [];
            style = style with { FinalNewline = false };
        }

        var original = Text.AsSpan(start, end - start);
        using var result = SqlFormatter.Process(original, style, true);
        if (result.Difference < 0) return [];
        var formatted = result.Text;
        // Leave unchanged prefixes and suffixes alone, including complete CRLF and surrogate pairs.
        int prefix = result.Difference;
        if (SplitsPair(original, prefix) || SplitsPair(formatted, prefix)) prefix--;
        int suffix = 0;
        while (suffix < Math.Min(original.Length, formatted.Length) - prefix
            && original[^(suffix + 1)] == formatted[^(suffix + 1)]) suffix++;
        if (SplitsPair(original, original.Length - suffix) || SplitsPair(formatted, formatted.Length - suffix)) suffix--;
        return new JsonArray(new JsonObject
        {
            ["range"] = Range(start + prefix, end - suffix),
            ["newText"] = formatted[prefix..^suffix].ToString()
        });

        static bool SplitsPair(ReadOnlySpan<char> value, int index) => index > 0 && index < value.Length &&
            ((value[index - 1] == '\r' && value[index] == '\n') || char.IsSurrogatePair(value[index - 1], value[index]));
    }

    private JsonObject Range(int start, int end) => new() { ["start"] = Position(start), ["end"] = Position(end) };

    // LSP uses zero-based UTF-16 positions. Treat CRLF as one line break in both directions.
    private JsonObject Position(int offset)
    {
        int line = 0, start = 0;
        for (int i = 0; i < offset; i++)
        {
            if (Text[i] is not ('\r' or '\n')) continue;
            if (Text[i] == '\r' && i + 1 < offset && Text[i + 1] == '\n') i++;
            line++;
            start = i + 1;
        }
        return new() { ["line"] = line, ["character"] = offset - start };
    }

    private int Offset(JsonNode? position)
    {
        int line = (int?)position?["line"] ?? throw new ArgumentException();
        int character = (int?)position?["character"] ?? throw new ArgumentException();
        if (line < 0 || character < 0) throw new ArgumentException();
        int start = 0;
        for (int i = 0; i < line; i++)
        {
            int length = Text.AsSpan(start).IndexOfAny('\r', '\n');
            if (length < 0) return Text.Length;
            start += length + 1;
            if (Text[start - 1] == '\r' && start < Text.Length && Text[start] == '\n') start++;
        }
        int remaining = Text.AsSpan(start).IndexOfAny('\r', '\n');
        return start + Math.Min(character, remaining < 0 ? Text.Length - start : remaining);
    }
}
