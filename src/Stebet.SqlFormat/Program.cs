using System.Buffers;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Stebet.SqlFormat;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args is ["lsp"] or ["lsp", "--stdio"])
            return new LanguageServer().Run(Console.OpenStandardInput(), Console.OpenStandardOutput());
        if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
        return Cli.Run(args, Console.Out, Console.Error);
    }
}

internal static class Cli
{
    private const string FormatUsage = """
        sqlformat format [options] <file-or-directory> [...]   Format files in place.
        sqlformat format --stdout <file>                      Write formatted SQL to stdout.
        sqlformat format - [--stdin-filename <file>]          Format stdin to stdout.
        """;
    private const string ConfigUsage = """
        sqlformat config <file>                               Show effective settings and their sources.
        """;
    private const string LspUsage = "sqlformat lsp [--stdio]                               Start the SQL language server over stdin and stdout.";
    private const string LintUsage = """
        sqlformat lint   [options] <file-or-directory> [...]   Report the first style difference in each file.
        sqlformat --check [options] <file-or-directory> [...]  Alias for lint.
        """;
    private const string Options = """

        -                 Read SQL from stdin as the only input.
        --stdin-filename <file>
                          Resolve settings and label stdin using this path (default: stdin.sql).
        --diff            Preview changes as a unified diff without writing files.
        -r, --recursive   Search directories and their descendants for .sql files (default).
        --no-recursive    Search only the named directories' top level.
        --                Treat all following arguments as paths.
        -h, --help        Show help.

        Settings come from each file's .editorconfig hierarchy.
        Exit status: 0 clean or formatted, 1 lint or diff found changes, 2 error.
        """;

    private static void Help(TextWriter output, string? command = null)
    {
        if (command is null or "format") output.WriteLine(FormatUsage);
        if (command is null or "lint" or "--check") output.WriteLine(LintUsage);
        if (command is null or "config") output.WriteLine(ConfigUsage);
        if (command is null or "lsp") output.WriteLine(LspUsage);
        if (command is null) output.WriteLine(Completions.Usage);
        if (command is "config" or "lsp") return;
        if (command is null) output.WriteLine("sqlformat --version                                   Show the sqlformat version.");
        if (command == "format") output.WriteLine("  --check         Check formatting without changing files (same as lint).");
        output.WriteLine(Options);
    }

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, TextReader? stdin = null)
    {
        if (args is ["--help"] or ["-h"]) { Help(stdout); return 0; }
        if (args is ["lsp", "--help" or "-h"]) { Help(stdout, "lsp"); return 0; }
        if (args is ["completions", ..]) return Completions.WriteScript(args, stdout, stderr);
        if (args is ["__complete", ..])
        {
            Completions.Suggest(args.AsSpan(1), stdout);
            return 0;
        }
        if (args is ["--version"])
        {
            var version = typeof(Cli).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            stdout.WriteLine($"sqlformat {version.Split('+')[0]}");
            return 0;
        }
        if (args.Length == 0 || args[0] is not ("format" or "lint" or "--check" or "config"))
        { Help(stderr); return 2; }
        bool explain = args[0] == "config";
        bool format = args[0] == "format";
        bool diff = false, readStdin = false, writeSql = false;
        string? stdinFilename = null;
        bool recursive = true;
        int separator = Array.IndexOf(args, "--", 1);
        int optionEnd = separator < 0 ? args.Length : separator;
        var paths = new List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (i == separator) continue;
            if (i > optionEnd || !args[i].StartsWith('-')) { paths.Add(args[i]); continue; }
            switch (args[i])
            {
                case "-h" or "--help": Help(stdout, args[0]); return 0;
                case var option when explain: return InvalidArgument($"Unknown config option '{option}'.");
                case "-": readStdin = true; paths.Add("-"); break;
                case "--stdout": writeSql = true; break;
                case var option when option == "--stdin-filename" || option.StartsWith("--stdin-filename=", StringComparison.Ordinal):
                    if (stdinFilename is not null) return InvalidArgument("Specify --stdin-filename only once.");
                    if (option == "--stdin-filename")
                    {
                        if (++i >= optionEnd || args[i].StartsWith('-')) return InvalidArgument("--stdin-filename requires a path.");
                        stdinFilename = args[i];
                    }
                    else stdinFilename = option["--stdin-filename=".Length..];
                    if (string.IsNullOrWhiteSpace(stdinFilename)) return InvalidArgument("--stdin-filename requires a path.");
                    break;
                case "--check" when args[0] == "format": format = false; break;
                case "--diff": diff = true; format = false; break;
                case "-r" or "--recursive": recursive = true; break;
                case "--no-recursive": recursive = false; break;
                default: return InvalidArgument($"Unknown option '{args[i]}'.");
            }
        }
        if (paths.Count == 0) { Help(stderr, args[0]); return 2; }
        if (stdinFilename is not null && !readStdin) return InvalidArgument("--stdin-filename requires '-' as the input.");
        if (writeSql && !format) return InvalidArgument("--stdout requires format without --check or --diff.");
        if ((readStdin || writeSql || explain) && paths.Count != 1)
            return InvalidArgument("Specify a single input for stdin, --stdout or config.");
        if (readStdin)
        {
            paths[0] = stdinFilename ?? "stdin.sql";
            writeSql = format;
        }

        long start = Stopwatch.GetTimestamp();
        var configuration = new Configuration();
        var seen = paths.Count > 1 ? new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal) : null;
        int processed = 0, changed = 0, errors = 0;
        foreach (var arg in paths)
        {
            try
            {
                var path = Path.GetFullPath(arg);
                if ((readStdin || writeSql || explain) && (Directory.Exists(path) || Path.EndsInDirectorySeparator(path)))
                    return InvalidArgument($"Expected a file path, got directory '{arg}'.");
                if (Directory.Exists(path))
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = recursive, IgnoreInaccessible = false,
                        AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive
                    };
                    foreach (var file in Directory.EnumerateFiles(path, "*.sql", options)) Process(file);
                }
                else Process(path);
            }
            catch (Exception e) when (Handled(e)) { Error(arg, e); }
        }
        if (writeSql || explain) return errors == 0 ? 0 : 2;
        if (processed == 0)
        {
            if (errors > 0) return 2;
            stderr.WriteLine("Warning: No SQL files found.");
            return 0;
        }
        var elapsed = Stopwatch.GetElapsedTime(start);
        string outcome = format ? $"{changed} formatted" : changed == 1 ? "1 needs formatting" : $"{changed} need formatting";
        string failures = errors == 0 ? "" : errors == 1 ? ", 1 error" : $", {errors} errors";
        stderr.WriteLine($"Checked {processed} {(processed == 1 ? "file" : "files")} in {elapsed.TotalMilliseconds:F0} ms. {outcome}{failures}.");
        if (errors > 0) return 2;
        if (format || changed == 0) return 0;
        if (!readStdin) stderr.WriteLine(FixHint(args, optionEnd));
        return 1;

        int InvalidArgument(string message)
        {
            stderr.WriteLine(message);
            return 2;
        }

        void Process(string path)
        {
            if (seen is not null && !seen.Add(path)) return;
            try
            {
                if (explain) { configuration.Explain(path, stdout); return; }
                var style = configuration.Resolve(path);
                Span<char> smallFile = stackalloc char[1024];
                using var file = readStdin ? SqlFile.ReadStandardInput(stdin) : SqlFile.Read(path, smallFile);
                try
                {
                    using var result = SqlFormatter.Process(file.Text, style, format || diff);
                    if (writeSql) stdout.Write(result.Text);
                    else if (result.Difference >= 0)
                    {
                        if (diff)
                        {
                            UnifiedDiff.Write(stdout, path, file.Text, result.Text);
                        }
                        else if (format)
                        {
                            file.Replace(path, result.Text);
                            stdout.WriteLine(path);
                        }
                        else
                        {
                            var (line, column) = Locate(file.Text, result.Difference);
                            stdout.WriteLine($"{path}({line},{column}): SQL001 formatting differs");
                        }
                        changed++;
                    }
                    processed++;
                }
                catch (SqlException ex)
                {
                    var (line, column) = Locate(file.Text, ex.Offset);
                    stderr.WriteLine($"{path}({line},{column}): {ex.Message}");
                    errors++;
                }
            }
            catch (SettingException e) { Error(configuration.SettingLocation(path, e.Key), e); }
            catch (Exception e) when (Handled(e)) { Error(path, e); }
        }

        void Error(string path, Exception e)
        {
            stderr.WriteLine($"{path}: {e.Message}");
            errors++;
        }
    }

    private static string FixHint(string[] args, int optionEnd)
    {
        var command = new StringBuilder().AppendLine("To apply these changes, run").Append("  sqlformat format");
        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (i < optionEnd && arg is "--check" or "--diff") continue;
            // Avoid suggesting shell syntax for unusual filenames.
            if (arg.Any(c => !char.IsLetterOrDigit(c) && !"./_- :\\".Contains(c)))
                return "Run sqlformat format with the same paths and traversal options to fix.";
            command.Append(' ');
            if (arg.Contains(' ') || arg.Contains('\\')) command.Append('\'').Append(arg).Append('\'');
            else command.Append(arg);
        }
        return command.ToString();
    }

    private static bool Handled(Exception e) => e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or RegexMatchTimeoutException;

    private static (int Line, int Column) Locate(ReadOnlySpan<char> text, int offset)
    {
        int line = 1, column = 1;
        for (int i = 0; i < offset; i++)
        {
            if (text[i] == '\r' || text[i] == '\n')
            {
                if (text[i] == '\r' && i + 1 < offset && text[i + 1] == '\n') i++;
                line++; column = 1;
            }
            else column++;
        }
        return (line, column);
    }
}

internal readonly ref struct SqlFile(ReadOnlySpan<char> text, Encoding encoding, char[]? rentedChars)
{
    public readonly ReadOnlySpan<char> Text = text;
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding[] WithBom = [
        new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
        new UTF8Encoding(true, true), new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true)
    ];

    public static SqlFile ReadStandardInput(TextReader? input)
    {
        using var redirected = input is null && Console.IsInputRedirected
            ? new StreamReader(Console.OpenStandardInput(), Utf8, detectEncodingFromByteOrderMarks: false)
            : null;
        var text = (input ?? redirected ?? Console.In).ReadToEnd().AsSpan();
        if (!text.IsEmpty && text[0] == '\uFEFF') text = text[1..];
        if (text.Contains('\0')) throw new FormatException("Unexpected NUL character. Use UTF-8 for stdin.");
        return new(text, Utf8, null);
    }

    public static SqlFile Read(string path, Span<char> scratch)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
        long length = RandomAccess.GetLength(handle);
        if (length > Array.MaxLength) throw new IOException("SQL file is too large to process in memory.");
        byte[]? rented = null;
        Span<byte> bytes = length <= 2048 ? stackalloc byte[(int)length] : (rented = ArrayPool<byte>.Shared.Rent((int)length)).AsSpan(0, (int)length);
        try
        {
            for (int offset = 0; offset < bytes.Length;)
            {
                int read = RandomAccess.Read(handle, bytes[offset..], offset);
                if (read == 0) throw new EndOfStreamException("The file changed while being read.");
                offset += read;
            }
            if (RandomAccess.GetLength(handle) != length) throw new IOException("The file changed while being read.");
            var encoding = Utf8;
            if (!bytes.IsEmpty && bytes[0] is 0 or 0xef or 0xfe or 0xff)
                foreach (var candidate in WithBom)
                    if (bytes.StartsWith(candidate.Preamble)) { encoding = candidate; break; }
            var payload = bytes[encoding.Preamble.Length..];
            int capacity = encoding.CodePage is 65001 ? payload.Length : payload.Length / 2;
            char[]? chars = null;
            Span<char> target = capacity <= scratch.Length ? scratch : chars = ArrayPool<char>.Shared.Rent(capacity);
            try
            {
                int written = encoding.GetChars(payload, target);
                var decoded = target[..written];
                if (decoded.Contains('\0')) throw new FormatException("Unexpected NUL character. UTF-16/32 input requires a byte-order mark.");
                return new(decoded, encoding, chars);
            }
            catch { if (chars is not null) ArrayPool<char>.Shared.Return(chars); throw; }
        }
        finally { if (rented is not null) ArrayPool<byte>.Shared.Return(rented); }
    }

    public void Dispose()
    {
        if (rentedChars is not null) ArrayPool<char>.Shared.Return(rentedChars);
    }

    public void Replace(string path, ReadOnlySpan<char> formatted)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Pass the target file directly to format a symbolic link.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        var handle = File.OpenHandle(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (handle)
            {
                var bom = encoding.Preamble;
                int length = checked(bom.Length + encoding.GetByteCount(formatted));
                byte[]? rented = null;
                Span<byte> bytes = length <= 2048 ? stackalloc byte[length] : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
                try
                {
                    bom.CopyTo(bytes);
                    encoding.GetBytes(formatted, bytes[bom.Length..]);
                    RandomAccess.Write(handle, bytes, 0);
                }
                finally { if (rented is not null) ArrayPool<byte>.Shared.Return(rented); }
            }
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
            File.Replace(temp, path, null);
        }
        catch { File.Delete(temp); throw; }
    }
}
