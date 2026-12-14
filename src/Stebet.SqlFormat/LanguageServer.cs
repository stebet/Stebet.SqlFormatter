using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Stebet.SqlFormat;

internal sealed class LanguageServer
{
    private readonly Dictionary<string, SqlDocument> documents = new(StringComparer.Ordinal);
    private bool initialized, shutdown, versionedEdits;
    private string? root;

    public int Run(Stream input, Stream output)
    {
        var connection = new LspConnection(input, output);
        try
        {
            while (true)
            {
                JsonObject? message;
                try { message = connection.Read(); }
                catch (JsonException) { connection.Error(null, -32700, "Invalid JSON."); continue; }
                if (message is null) return 0;
                var id = message["id"];
                try
                {
                    string? method = (string?)message["method"];
                    if (method == "exit") return shutdown ? 0 : 1;
                    if (method is null || shutdown || (initialized && method == "initialize"))
                    {
                        if (id is not null) connection.Error(id, -32600, "Invalid request.");
                        continue;
                    }
                    if (!initialized && method != "initialize")
                    {
                        if (id is not null) connection.Error(id, -32002, "Server not initialized.");
                        continue;
                    }
                    var args = message["params"]?.AsObject() ?? new JsonObject();
                    if (id is null) Notify(connection, method, args);
                    else
                    {
                        var result = Request(method, args);
                        connection.Send(new() { ["id"] = id.DeepClone(), ["result"] = result });
                    }
                }
                catch (NotSupportedException) { if (id is not null) connection.Error(id, -32601, "Method not found."); }
                catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException or JsonException or KeyNotFoundException)
                {
                    if (id is not null) connection.Error(id, -32602, "Invalid request parameters.");
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    private JsonNode? Request(string method, JsonObject args)
    {
        switch (method)
        {
            case "initialize":
                versionedEdits = (bool?)args["capabilities"]?["workspace"]?["workspaceEdit"]?["documentChanges"] == true;
                root = LocalPath((string?)args["rootUri"]);
                initialized = true;
                return new JsonObject
                {
                    ["capabilities"] = new JsonObject
                    {
                        // Full sync lets the client coalesce edits and flush before a formatting request.
                        ["textDocumentSync"] = new JsonObject { ["openClose"] = true, ["change"] = 1 },
                        ["documentFormattingProvider"] = true,
                        ["documentRangeFormattingProvider"] = true,
                        ["codeActionProvider"] = new JsonObject
                        {
                            ["codeActionKinds"] = new JsonArray("quickfix", SqlDocument.FixAll)
                        }
                    }
                };
            case "shutdown":
                shutdown = true;
                return null;
            case "textDocument/formatting":
            case "textDocument/rangeFormatting":
            case "textDocument/codeAction":
            case "sqlformat/config":
                var document = documents[Required(args["textDocument"], "uri")];
                try
                {
                    return method switch
                    {
                        "sqlformat/config" => document.Explain(),
                        "textDocument/codeAction" => document.Actions(args["context"]?.AsObject() ?? throw new ArgumentException(), versionedEdits),
                        "textDocument/rangeFormatting" => document.Edits(args["range"]?.AsObject() ?? throw new ArgumentException()),
                        _ => document.Edits()
                    };
                }
                catch (Exception e) when (IsInputError(e))
                {
                    // The diagnostic explains why the text cannot safely be formatted.
                    if (method == "sqlformat/config") return e.Message;
                    return new JsonArray();
                }
            default: throw new NotSupportedException();
        }
    }

    private void Notify(LspConnection connection, string method, JsonObject args)
    {
        if (method is "workspace/didChangeWatchedFiles" or "workspace/didChangeConfiguration")
        {
            foreach (var open in documents.Values) Publish(connection, open);
            return;
        }

        if (method is not ("textDocument/didOpen" or "textDocument/didChange" or "textDocument/didClose")) return;
        var item = args["textDocument"];
        string uri = Required(item, "uri");
        if (method == "textDocument/didClose")
        {
            if (documents.Remove(uri, out var closed)) Publish(connection, closed, clear: true);
            return;
        }

        int version = (int?)item?["version"] ?? throw new ArgumentException();
        SqlDocument document;
        if (method == "textDocument/didOpen")
        {
            var path = LocalPath(uri);
            if (path is null && uri.StartsWith("untitled:", StringComparison.OrdinalIgnoreCase) && root is not null)
                path = Path.Combine(root, "untitled.sql");
            document = new(uri, path, version, Required(item, "text"));
        }
        else
        {
            if (!documents.TryGetValue(uri, out var current) || version <= current.Version) return;
            if (args["contentChanges"] is not JsonArray { Count: > 0 } changes || changes[^1]?["range"] is not null) return;
            document = current with { Version = version, Text = Required(changes[^1], "text") };
        }
        documents[uri] = document;
        Publish(connection, document);
    }

    private static void Publish(LspConnection connection, SqlDocument document, bool clear = false)
    {
        JsonNode? diagnostic = null;
        if (!clear)
        {
            try { diagnostic = document.Diagnostic(); }
            catch (Exception e) when (IsInputError(e))
            {
                diagnostic = document.Error(e);
            }
        }
        connection.Send(new()
        {
            ["method"] = "textDocument/publishDiagnostics",
            ["params"] = new JsonObject
            {
                ["uri"] = document.Uri, ["version"] = document.Version,
                ["diagnostics"] = diagnostic is null ? new JsonArray() : new JsonArray(diagnostic)
            }
        });
    }

    private static string Required(JsonNode? node, string key) => (string?)node?[key] ?? throw new ArgumentException();

    private static string? LocalPath(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var value) || !value.IsFile) return null;
        var path = value.LocalPath;
        // VS Code escapes the drive colon (file:///c%3A/...). Uri.LocalPath then
        // leaves the extra leading slash and forward separators on Windows.
        if (OperatingSystem.IsWindows() && path is ['/', _, ':', '/', ..]) path = path[1..];
        return Path.GetFullPath(path);
    }

    private static bool IsInputError(Exception e) =>
        e is FormatException or IOException or UnauthorizedAccessException or RegexMatchTimeoutException or ArgumentException;
}
