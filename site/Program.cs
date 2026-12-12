using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text;
using Stebet.SqlFormat;

[SupportedOSPlatform("browser")]
public static partial class Program
{
    public static void Main() { }

    // Browsers can silently strip the leading dot from a download name.
    [JSExport]
    public static byte[] Download(string config)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        using (var file = zip.CreateEntry(".editorconfig", CompressionLevel.NoCompression).Open())
            file.Write(Encoding.UTF8.GetBytes(config));
        return output.ToArray();
    }

    [JSExport]
    public static string Format(string sql, string[] keys, string[] values)
    {
        var options = new Dictionary<string, string>();
        for (int i = 0; i < keys.Length; i++)
            options.Add(keys[i], values[i]);

        return SqlFormatter.Format(sql, Style.FromOptions(options));
    }

    // Use the same dialect vocabulary for syntax colors as for formatting.
    [JSExport]
    public static string Highlight(string sql, bool standard)
    {
        var tokens = new TokenBuffer(stackalloc Token[64], sql.Length);
        try
        {
            Lexer.Scan(sql, standard ? SqlDialect.Standard : SqlDialect.TSql, ref tokens);
            var html = new StringBuilder();
            int offset = 0;
            foreach (var token in tokens.Items)
            {
                string? color = token.Kind switch
                {
                    Kind.LineComment or Kind.BlockComment => "comment",
                    Kind.Literal => "literal",
                    Kind.Number => "number",
                    Kind.Batch => "keyword",
                    Kind.Word when token.Word == Word.Function => "function",
                    Kind.Word when token.Word == Word.DataType => "type",
                    Kind.Word when token.Word != Word.None => "keyword",
                    Kind.Word when sql[token.Start] == '@' => "variable",
                    _ => null
                };
                if (color is null) continue;
                html.Append(WebUtility.HtmlEncode(sql[offset..token.Start]));
                // Keep each line independently renderable, even inside block comments.
                int start = token.Start;
                while (start < token.End)
                {
                    int length = sql.AsSpan(start, token.End - start).IndexOfAny('\r', '\n');
                    int end = length < 0 ? token.End : start + length;
                    html.Append("<span class=\"").Append(color).Append("\">");
                    html.Append(WebUtility.HtmlEncode(sql[start..end]));
                    html.Append("</span>");
                    start = end;
                    while (start < token.End && sql[start] is '\r' or '\n')
                        html.Append(sql[start++]);
                }
                offset = token.End;
            }
            return html.Append(WebUtility.HtmlEncode(sql[offset..])).ToString();
        }
        finally { tokens.Dispose(); }
    }
}
