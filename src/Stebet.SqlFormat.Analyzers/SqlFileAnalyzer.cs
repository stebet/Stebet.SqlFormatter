using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Stebet.SqlFormat.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp, LanguageNames.VisualBasic)]
public sealed class SqlFileAnalyzer : DiagnosticAnalyzer
{
    internal const string FormattingId = "SQL001";
    private const string Help = "https://github.com/stebet/Stebet.SqlFormatter/blob/main/docs/roslyn.md#";
    private static readonly DiagnosticDescriptor Formatting = new(FormattingId, "Format SQL file",
        "SQL formatting differs", "Formatting", DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: Help + "sql001");
    private static readonly DiagnosticDescriptor Invalid = new("SQL002", "Invalid SQL input or formatter settings",
        "{0}", "Formatting", DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: Help + "sql002");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Formatting, Invalid];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterAdditionalFileAction(Analyze);
    }

    private static void Analyze(AdditionalFileAnalysisContext context)
    {
        var file = context.AdditionalFile;
        if (!file.Path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)) return;
        var text = file.GetText(context.CancellationToken);
        if (text is null)
        {
            context.ReportDiagnostic(Diagnostic.Create(Invalid, Location.Create(file.Path, default, default), "Could not read SQL file."));
            return;
        }
        try
        {
            var style = ReadStyle(context.Options.AnalyzerConfigOptionsProvider.GetOptions(file));
            int difference = SqlFormatter.FirstDifference(text.ToString(), style);
            if (difference >= 0) context.ReportDiagnostic(Diagnostic.Create(Formatting, At(difference)));
        }
        catch (FormatException e)
        {
            context.ReportDiagnostic(Diagnostic.Create(Invalid, At(e is SqlException sql ? sql.Offset : 0), e.Message));
        }

        Location At(int offset)
        {
            var span = new TextSpan(offset, offset < text.Length ? 1 : 0);
            return Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
        }
    }

    internal static Style ReadStyle(AnalyzerConfigOptions options)
    {
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in options.Keys)
        {
            string name = key.ToLowerInvariant();
            if (!Style.IsFormatterOption(name)) continue;
            if (options.TryGetValue(key, out string? value) && !value.Equals("unset", StringComparison.OrdinalIgnoreCase))
                settings[name] = value.ToLowerInvariant();
        }
        if (settings.TryGetValue("sql_control_flow_collapse_length", out string? legacy))
        {
            settings.Remove("sql_control_flow_collapse_length");
            if (!settings.ContainsKey("sql_tsql_control_flow_collapse_length")) settings.Add("sql_tsql_control_flow_collapse_length", legacy);
        }
        return Style.FromOptions(settings);
    }
}
