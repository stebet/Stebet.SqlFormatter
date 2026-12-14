using System.Diagnostics;
using System.Text;
using Stebet.SqlFormat;

internal static class Benchmarks
{
    public static void RunDirectory(string directory)
    {
        var configuration = new Configuration();
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive };
        var files = Directory.EnumerateFiles(Path.GetFullPath(directory), "*.sql", options).Order(StringComparer.Ordinal).Select(path =>
        {
            string input = File.ReadAllText(path);
            var style = configuration.Resolve(path);
            string clean = SqlFormatter.Format(input, style);
            if (SqlFormatter.FirstDifference(clean, style) >= 0) throw new InvalidDataException($"Unstable output for {path}");
            return (Input: input, Clean: clean, Style: style);
        }).ToArray();
        if (files.Length == 0) throw new InvalidDataException("The benchmark directory contains no SQL files.");
        Console.WriteLine($"{files.Length} files. One operation processes the whole directory in memory.");
        long originalBytes = files.Sum(f => (long)Encoding.UTF8.GetByteCount(f.Input));
        long cleanBytes = files.Sum(f => (long)Encoding.UTF8.GetByteCount(f.Clean));
        Measure("original lint", originalBytes, () => Sweep(clean: false, format: false), 12);
        Measure("clean lint", cleanBytes, () => Sweep(clean: true, format: false), 12);
        Measure("original pooled format", originalBytes, () => Sweep(clean: false, format: true), 12);

        int Sweep(bool clean, bool format)
        {
            int differences = 0;
            foreach (var file in files)
            {
                using var result = SqlFormatter.Process(clean ? file.Clean : file.Input, file.Style, format);
                if (result.Difference >= 0) differences++;
            }
            return differences;
        }
    }

    public static void Run(string fixtures)
    {
        var style = new Style();
        Console.WriteLine("Median of five samples, after warmup. B/op counts managed allocations on this thread.");
        string mixed = Corpus(fixtures);
        Engine("T-SQL", mixed, style);
        Engine("standard", Corpus(Path.Combine(fixtures, "standard")), style with { Dialect = SqlDialect.Standard });
        var join = new StringBuilder("select * from T0 a0");
        for (int i = 1; i <= 32; i++) join.Append($" join T{i} a{i} on a{i / 2}.id=a{i}.id");
        Engine("32 joins", join.Append(';').ToString(), style);
        Engine("identifiers", "select OrderHistoryTransactionId,ProductCategoryReference from OrderHistoryTransactions where ProductCategoryReference=1;", style);
        Engine("numbers", "select 123456789123456789.1234567890,0x" + new string('A', 256) + ";", style);

        string small = SqlFormatter.Format("select A,B from Sales where Id=42;", style);
        Measure("short clean lint", small.Length, () => SqlFormatter.FirstDifference(small, style), 40_000);
        var dir = Directory.CreateTempSubdirectory("sqlformat-benchmark-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, ".editorconfig"), "root=true\n[*.sql]\nsql_keyword_case=upper");
            for (int i = 0; i < 64; i++) File.WriteAllText(Path.Combine(dir.FullName, $"{i}.sql"), small);
            string[] args = ["lint", dir.FullName];
            Measure("64-file CLI lint", 64 * small.Length, () => Cli.Run(args, TextWriter.Null, TextWriter.Null), 12);
            File.AppendAllText(Path.Combine(dir.FullName, ".editorconfig"), "\n[**/{0,1}*.sql]\nsql_dialect=standard");
            Measure("64-file glob config", 64 * small.Length, () => Cli.Run(args, TextWriter.Null, TextWriter.Null), 12);
        }
        finally { dir.Delete(recursive: true); }
    }

    private static string Corpus(string directory) =>
        string.Join('\n', Directory.GetFiles(directory, "*.input.sql").Order().Select(File.ReadAllText));

    private static void Engine(string name, string sample, Style style)
    {
        string dirty = string.Concat(Enumerable.Repeat(sample + "\n", Math.Max(1, 96_000 / sample.Length)));
        string clean = SqlFormatter.Format(dirty, style);
        if (SqlFormatter.FirstDifference(clean, style) != -1) throw new InvalidDataException("Unstable benchmark corpus.");
        Measure($"{name} clean lint", Encoding.UTF8.GetByteCount(clean), () => SqlFormatter.FirstDifference(clean, style));
        Measure($"{name} dirty lint", Encoding.UTF8.GetByteCount(dirty), () => SqlFormatter.FirstDifference(dirty, style));
        Measure($"{name} clean format", Encoding.UTF8.GetByteCount(clean), () => SqlFormatter.Format(clean, style).Length);
        Measure($"{name} dirty format", Encoding.UTF8.GetByteCount(dirty), () => SqlFormatter.Format(dirty, style).Length);
        Measure($"{name} pooled format", Encoding.UTF8.GetByteCount(dirty), () =>
        {
            using var result = SqlFormatter.Process(dirty, style, true);
            return result.Text.Length;
        });
    }

    private static void Measure(string name, long bytes, Func<int> run, int iterations = 75)
    {
        var warmup = Stopwatch.StartNew();
        while (warmup.ElapsedMilliseconds < 300) run();
        Span<double> times = stackalloc double[5];
        long allocated = 0;
        for (int sample = 0; sample < times.Length; sample++)
        {
            long start = Stopwatch.GetTimestamp(), before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++) run();
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            times[sample] = Stopwatch.GetElapsedTime(start).TotalSeconds / iterations;
        }
        times.Sort();
        double seconds = times[times.Length / 2];
        Console.WriteLine($"{name,-22} {bytes / seconds / (1024 * 1024),7:F1} MiB/s {seconds * 1e6,9:F2} us/op {allocated / (iterations * times.Length),9:N0} B/op");
    }
}
