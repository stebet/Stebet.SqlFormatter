using System.Collections.Immutable;
using System.Composition;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Stebet.SqlFormat.Analyzers;

[ExportCodeFixProvider(LanguageNames.CSharp, LanguageNames.VisualBasic, Name = nameof(SqlFileCodeFix),
    DocumentKinds = [nameof(TextDocumentKind.AdditionalDocument)]), Shared]
public sealed class SqlFileCodeFix : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => [SqlFileAnalyzer.FormattingId];
    public override FixAllProvider? GetFixAllProvider() => null;

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var document = context.TextDocument;
        var project = document.Project;
        var file = project.AnalyzerOptions.AdditionalFiles.FirstOrDefault(f => f.Path == document.FilePath);
        if (file is not null && file.Path.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
        {
            context.RegisterCodeFix(CodeAction.Create("Format SQL file", async cancellation =>
            {
                var text = await document.GetTextAsync(cancellation).ConfigureAwait(false);
                var style = SqlFileAnalyzer.ReadStyle(project.AnalyzerOptions.AnalyzerConfigOptionsProvider.GetOptions(file));
                string formatted = SqlFormatter.Format(text.ToString(), style);
                var change = new Microsoft.CodeAnalysis.Text.TextChange(new(0, text.Length), formatted);
                return project.Solution.WithAdditionalDocumentText(document.Id, text.WithChanges(change));
            }, equivalenceKey: SqlFileAnalyzer.FormattingId), context.Diagnostics);
        }
        return Task.CompletedTask;
    }
}
