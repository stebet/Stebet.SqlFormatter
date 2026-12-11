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
        sqlformat format [options] <file-or-directory> [...]   Format files in place.
        sqlformat lint   [options] <file-or-directory> [...]   Report the first style difference in each file.

        -r, --recursive   Search directories and their descendants for .sql files (default).
        --no-recursive    Search only the named directories' top level.
        --                Treat all following arguments as paths.

        Settings come from each file's .editorconfig hierarchy.
        Exit status: 0 clean or formatted, 1 lint differences, 2 error.
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args is ["--help"] or ["-h"]) { stdout.WriteLine(Usage); return 0; }
        if (args.Length < 2 || args[0] is not ("format" or "lint"))
        { stderr.WriteLine(Usage); return 2; }
        bool recursive = true;
        int separator = Array.IndexOf(args, "--", 1);
        int optionEnd = separator < 0 ? args.Length : separator;
        int pathCount = args.Length - 1;
        if (separator >= 0) pathCount--;
        for (int i = 1; i < optionEnd; i++)
        {
            switch (args[i])
            {
                case "-r" or "--recursive": recursive = true; break;
                case "--no-recursive": recursive = false; break;
                default:
                    if (!args[i].StartsWith('-')) continue;
                    stderr.WriteLine($"Unknown option '{args[i]}'.");
                    return 2;
            }
            pathCount--;
        }
        if (pathCount == 0) { stderr.WriteLine(Usage); return 2; }

        var configuration = new Configuration();
        var seen = pathCount > 1 ? new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal) : null;
        int status = 0;
        for (int i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (i == separator || i < optionEnd && arg.StartsWith('-')) continue;
            try
            {
                var path = Path.GetFullPath(arg);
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
        return status;

        void Process(string path)
        {
            if (seen is not null && !seen.Add(path)) return;
            try
            {
                var style = configuration.Resolve(path);
                Span<char> smallFile = stackalloc char[1024];
                using var file = SqlFile.Read(path, smallFile);
                try
                {
                    bool format = args[0] == "format";
                    using var result = SqlFormatter.Process(file.Text, style, format);
                    if (result.Difference < 0) return;
                    if (format)
                    {
                        file.Replace(path, result.Text);
                        stdout.WriteLine(path);
                    }
                    else
                    {
                        var (line, column) = Locate(file.Text, result.Difference);
                        stdout.WriteLine($"{path}({line},{column}): SQL001 formatting differs");
                        status = Math.Max(1, status);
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
