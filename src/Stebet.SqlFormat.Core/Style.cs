using System.Globalization;

namespace Stebet.SqlFormat;

internal enum LetterCase { Upper, Lower, Preserve }
internal enum SqlDialect { TSql, Standard }

internal sealed class SettingException(string key, string message) : FormatException(message)
{
    public string Key { get; } = key;
}

internal sealed record Style
{
    public SqlDialect Dialect { get; init; } = SqlDialect.TSql;
    public LetterCase? BatchCase { get; init; }
    public bool BlankLineBetweenStatements { get; init; } = true;
    public bool BlankLineAfterGo { get; init; } = true;
    public bool BlankLineAfterVariableGroup { get; init; } = true;
    public bool DeclareAssignmentNewLine { get; init; }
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

    public static bool IsFormatterOption(string key) => key.StartsWith("sql_", StringComparison.Ordinal)
        || key is "indent_style" or "indent_size" or "tab_width" or "insert_final_newline" or "end_of_line" or "max_line_length";

    public static Style FromOptions(IReadOnlyDictionary<string, string> values)
    {
        var style = new Style();
        int tabWidth = values.TryGetValue("tab_width", out var width) ? Number("tab_width", width, 1, 256)
            : values.TryGetValue("indent_size", out var size) && size != "tab" ? Number("indent_size", size, 1, 256) : style.TabWidth;
        style = style with { TabWidth = tabWidth };
        foreach (var item in values)
        {
            var key = item.Key;
            var value = item.Value;
            style = key switch
            {
                "indent_style" => style with { UseTabs = Choice(key, value, "tab", "space") },
                "indent_size" => style with { IndentSize = value == "tab" ? tabWidth : Number(key, value, 1, 256) },
                "end_of_line" => style with { Newline = value switch { "lf" => "\n", "crlf" => "\r\n", "cr" => "\r", _ => throw Invalid(key, value, "'lf', 'crlf' or 'cr'") } },
                "insert_final_newline" => style with { FinalNewline = Choice(key, value, "true", "false") },
                "max_line_length" => style with { LineLength = value == "off" ? int.MaxValue : Number(key, value, 1) },
                "sql_keyword_case" => style with { Keywords = Casing(key, value) },
                "sql_function_case" => style with { Functions = Casing(key, value) },
                "sql_type_case" => style with { Types = Casing(key, value) },
                "sql_clause_alignment" => style with { RightAlign = Choice(key, value, "right", "left") },
                "sql_blank_line_between_statements" => style with { BlankLineBetweenStatements = Choice(key, value, "true", "false") },
                "sql_join_indentation" => style with { ScopedJoins = Choice(key, value, "scoped", "flat") },
                "sql_join_condition_order" => style with { JoinedColumnFirst = Choice(key, value, "joined_first", "preserve") },
                "sql_dml_collapse_length" => style with { DmlLength = Number(key, value) },
                "sql_subquery_collapse_length" => style with { SubqueryLength = Number(key, value) },
                "sql_parentheses_collapse_length" => style with { ParenthesesLength = Number(key, value) },
                "sql_ddl_collapse_length" => style with { DdlLength = Number(key, value) },
                "sql_dialect" => style with { Dialect = Choice(key, value, "standard", "tsql") ? SqlDialect.Standard : SqlDialect.TSql },
                "sql_tsql_control_flow_collapse_length" => style with { ControlFlowLength = Number(key, value) },
                "sql_tsql_batch_separator_case" => style with { BatchCase = Casing(key, value) },
                "sql_tsql_blank_line_after_go" => style with { BlankLineAfterGo = Choice(key, value, "true", "false") },
                "sql_tsql_blank_line_after_variable_group" => style with { BlankLineAfterVariableGroup = Choice(key, value, "true", "false") },
                "sql_tsql_declare_assignment_new_line" => style with { DeclareAssignmentNewLine = Choice(key, value, "true", "false") },
                "sql_case_collapse_length" => style with { CaseLength = Number(key, value) },
                _ when key.StartsWith("sql_", StringComparison.Ordinal) => throw new SettingException(key, $"Unknown SQL setting '{key}'."),
                _ => style
            };
        }
        if (style.UseTabs && !values.ContainsKey("indent_size"))
            style = style with { IndentSize = tabWidth };
        return style;
    }

    private static SettingException Invalid(string key, string value, string expected) =>
        new(key, $"Invalid {key} value '{value}'. Expected {expected}.");
    private static bool Choice(string key, string value, string yes, string no)
    {
        if (value == yes) return true;
        if (value == no) return false;
        throw Invalid(key, value, $"'{yes}' or '{no}'");
    }
    private static LetterCase Casing(string key, string value) => value switch
        { "upper" => LetterCase.Upper, "lower" => LetterCase.Lower, "preserve" => LetterCase.Preserve, _ => throw Invalid(key, value, "'upper', 'lower' or 'preserve'") };
    private static int Number(string key, string value, int min = 0, int max = int.MaxValue) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max
            ? n : throw Invalid(key, value, $"an integer from {min} to {max}" + (key switch
            {
                "indent_size" => " or 'tab'",
                "max_line_length" => " or 'off'",
                _ => ""
            }));
}
