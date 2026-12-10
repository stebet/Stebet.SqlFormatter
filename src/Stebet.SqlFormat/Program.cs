using System.Text;
using System.Text.RegularExpressions;
using System.Buffers;

namespace Stebet.SqlFormat;

internal static class Program
{
    private static int Main(string[] args) => Cli.Run(args, Console.Out, Console.Error);
}

internal static class Cli
{
    private const string Usage = """
        sqlformat format <file-or-directory> [...]   Format files in place.
        sqlformat lint   <file-or-directory> [...]   Report the first style difference in each file.

        Directories are searched recursively for .sql files. Settings come from each file's
        .editorconfig hierarchy. Exit status: 0 clean or formatted, 1 lint differences, 2 error.
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args is ["--help"] or ["-h"]) { stdout.WriteLine(Usage); return 0; }
        if (args.Length < 2 || args[0] is not ("format" or "lint"))
        { stderr.WriteLine(Usage); return 2; }
        var configuration = new Configuration();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        int status = 0;
        foreach (var arg in args.AsSpan(1))
        {
            try
            {
                var path = Path.GetFullPath(arg);
                if (Directory.Exists(path))
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true, IgnoreInaccessible = false,
                        AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive
                    };
                    foreach (var file in Directory.EnumerateFiles(path, "*.sql", options)) Process(file);
                }
                else Process(path);
            }
            catch (Exception e) when (Handled(e)) { Error(arg, e); }
        }
        return status;

        void Process(string path)
        {
            if (!seen.Add(path)) return;
            try
            {
                var style = configuration.Resolve(path);
                var file = SqlFile.Read(path);
                try
                {
                    if (args[0] == "lint")
                    {
                        int offset = SqlFormatter.FirstDifference(file.Text, style);
                        if (offset >= 0)
                        {
                            var (line, column) = Locate(file.Text, offset);
                            stdout.WriteLine($"{path}({line},{column}): SQL001 formatting differs");
                            status = Math.Max(1, status);
                        }
                    }
                    else
                    {
                        var formatted = SqlFormatter.Format(file.Text, style);
                        if (!ReferenceEquals(file.Text, formatted))
                        {
                            file.Replace(path, formatted);
                            stdout.WriteLine(path);
                        }
                    }
                }
                catch (SqlException ex)
                {
                    var (line, column) = Locate(file.Text, ex.Offset);
                    stderr.WriteLine($"{path}({line},{column}): {ex.Message}");
                    status = 2;
                }
            }
            catch (Exception e) when (Handled(e)) { Error(path, e); }
        }

        void Error(string path, Exception e)
        {
            stderr.WriteLine($"{path}: {e.Message}");
            status = 2;
        }
    }

    private static bool Handled(Exception e) => e is IOException or UnauthorizedAccessException or FormatException or ArgumentException or RegexMatchTimeoutException;

    private static (int Line, int Column) Locate(string text, int offset)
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

internal readonly record struct SqlFile(string Text, Encoding Encoding)
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding[] WithBom = [
        new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
        new UTF8Encoding(true, true), new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true)
    ];

    public static SqlFile Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        long length = stream.Length;
        if (length > Array.MaxLength) throw new IOException("SQL file is too large to process in memory.");
        byte[]? rented = null;
        Span<byte> bytes = length <= 2048 ? stackalloc byte[(int)length] : (rented = ArrayPool<byte>.Shared.Rent((int)length)).AsSpan(0, (int)length);
        try
        {
            stream.ReadExactly(bytes);
            if (stream.Length != length) throw new IOException("The file changed while being read.");
            var encoding = Utf8;
            foreach (var candidate in WithBom)
                if (bytes.StartsWith(candidate.Preamble)) { encoding = candidate; break; }
            var text = encoding.GetString(bytes[encoding.Preamble.Length..]);
            if (text.Contains('\0')) throw new FormatException("Unexpected NUL character. UTF-16/32 input requires a byte-order mark.");
            return new(text, encoding);
        }
        finally { if (rented is not null) ArrayPool<byte>.Shared.Return(rented); }
    }

    public void Replace(string path, string formatted)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Pass the target file directly to format a symbolic link.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try
            {
                using var writer = new StreamWriter(stream, Encoding, leaveOpen: true);
                writer.Write(formatted);
            }
            catch { stream.Dispose(); File.Delete(temp); throw; }
        }
        try
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
            File.Replace(temp, path, null);
        }
        finally { File.Delete(temp); }
    }
}
