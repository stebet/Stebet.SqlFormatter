using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Stebet.SqlFormat.Analyzers;

using var workspace = new AdhocWorkspace();
string folder = Path.Combine(Path.GetTempPath(), "sql-workspace");
var project = workspace.AddProject("Consumer", LanguageNames.CSharp);
project = project.AddAnalyzerConfigDocument(".editorconfig", SourceText.From("""
    root = true
    [*.sql]
    sql_dialect = standard
    sql_keyword_case = lower
    end_of_line = lf
    [broken.sql]
    sql_keyword_case = typo
    """), filePath: Path.Combine(folder, ".editorconfig")).Project;
var source = SourceText.From("select 1;\nSELECT  2;", Encoding.Unicode);
var sql = project.AddAdditionalDocument("test.sql", source, filePath: Path.Combine(folder, "test.sql"));
project = sql.Project;
var diagnostics = await Analyze(project);
var drift = diagnostics.Single();
Check(drift.Id == "SQL001" && drift.Location.GetLineSpan().Path == sql.FilePath
    && drift.Location.GetLineSpan().StartLinePosition == new LinePosition(1, 0), "per-file config and location");
Check(drift.Descriptor.HelpLinkUri.EndsWith("/docs/roslyn.md#sql001", StringComparison.Ordinal), "formatting help link");

var fixes = new List<CodeAction>();
var fixer = new SqlFileCodeFix();
await fixer.RegisterCodeFixesAsync(new CodeFixContext(sql, drift, (action, _) => fixes.Add(action), default));
var operations = await fixes.Single().GetOperationsAsync(default);
var updated = operations.OfType<ApplyChangesOperation>().Single().ChangedSolution.GetAdditionalDocument(sql.Id)!;
var result = await updated.GetTextAsync();
Check(result.ToString() == "select 1;\n\nselect 2;\n" && result.Encoding == source.Encoding, "workspace code fix and encoding");
Check((await Analyze(updated.Project)).IsEmpty, "fixed document passes lint");
project = updated.Project.AddAdditionalDocument("bad.SQL", SourceText.From("select 'incomplete"), filePath: Path.Combine(folder, "bad.SQL")).Project;
project = project.AddAdditionalDocument("broken.sql", SourceText.From("select 1"), filePath: Path.Combine(folder, "broken.sql")).Project;
project = project.AddAdditionalDocument("notes.txt", SourceText.From("select 'incomplete"), filePath: Path.Combine(folder, "notes.txt")).Project;
var errors = await Analyze(project);
Check(errors.Length == 2 && errors.All(d => d.Id == "SQL002") && errors.Any(d => d.GetMessage().Contains("sql_keyword_case")),
    "invalid SQL, invalid config and non-SQL exclusion");
Check(errors.All(d => d.Descriptor.HelpLinkUri.EndsWith("/docs/roslyn.md#sql002", StringComparison.Ordinal)), "input error help link");
Check(errors.Any(d => d.GetMessage().Contains("Expected 'upper', 'lower' or 'preserve'.")), "valid settings in diagnostic");
Check(!fixer.FixableDiagnosticIds.Contains("SQL002"), "malformed input has no formatting fix");
Console.WriteLine("Roslyn analyzer and additional-document code fix passed.");

static async Task<ImmutableArray<Diagnostic>> Analyze(Project project)
{
    var compilation = await project.GetCompilationAsync() ?? throw new InvalidOperationException("Compilation unavailable.");
    return await compilation.WithAnalyzers([new SqlFileAnalyzer()], project.AnalyzerOptions).GetAnalyzerDiagnosticsAsync();
}

static void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException(name);
}
