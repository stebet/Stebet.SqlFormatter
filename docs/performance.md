# Formatter performance

## HIBP database

This pass used a local copy of 194 SQL files totaling 2,116,294 bytes, with the upstream EditorConfig. The native tool rewrote 188 files. All 194 results matched the baseline byte for byte and passed lint after one format. [Baseline commit](https://github.com/stebet/Stebet.SqlFormatter/commit/59368cd9ffa27f8dca09a6375c407be2393a2c78)

| Whole-directory operation | Before | After |
| --- | ---: | ---: |
| Native CLI, lint original files | 54.16 ms | 51.21 ms |
| Native CLI, lint formatted files | 59.22 ms | 55.73 ms |
| Native CLI, format original files | 411.31 ms | 385.72 ms |
| In-memory engine, lint original files | 5.82 ms | 4.66 ms |
| In-memory engine, lint formatted files | 13.62 ms | 11.01 ms |
| In-memory engine, format original files into pooled buffers | 12.89 ms | 11.23 ms |

The Windows x64 Native AOT comparison took the median of 15 timed pairs after a warmup pair, alternating which executable ran first. Each command launched a fresh process, used the same directory for both versions, and included reading configuration, traversing directories and writing output. The harness restored the original bytes before each timed format. Filesystem caches were warm. Disk timings varied between runs.

For the engine comparison, each operation processed all files using their own settings. Values are medians of three runs per build, each reporting the median of five batches of 12 sweeps after warmup, with tiered compilation disabled on SDK 11.0.101. All three engine operations measured **0 managed bytes per sweep** after warmup. The directory benchmark loads inputs and constructs the clean corpus before timing.

In the baseline sampled-thread profile, the lexer accounted for 37% of exclusive samples and the layout renderer’s `Region` method for 25%. The lexer now fills pooled token slots directly and stores spacing decisions in each 24-byte token. Scripts without joins, contextual keywords, blocks or deep nesting skip the extra layout scan. The CLI also skips unrelated EditorConfig sections and the redundant temporary-file deletion after a successful atomic replacement.

To run the read-only engine benchmark against another directory, pass its path after `--benchmark`.

```console
dotnet run --project tests/Stebet.SqlFormat.Tests -c Release -- --benchmark path/to/Database
```

## Earlier native single-file comparison

These Windows x64 measurements include process startup, EditorConfig discovery, file I/O, and formatting or linting. Each command ran in a new process. The input repeated the T-SQL fixtures 800 times, totaling 1,140,800 bytes before formatting and 1,303,200 bytes afterward. Both executables produced identical formatted text.

| Command | Before | After |
| --- | ---: | ---: |
| Lint a clean file | 52.30 ms | 53.82 ms |
| Lint a file with an early difference | 54.32 ms | 43.88 ms |
| Format and replace a changed file | 66.56 ms | 60.45 ms |

Times are medians of nine runs per executable after one warmup. The binaries alternated order on each pair, and the harness restored the input before starting the clock. Clean lint took about 1.5 ms longer in this run. Small end-to-end differences varied between runs on this host.

## Engine throughput and allocations

The dependency-free benchmark runs in Release on .NET 11. It measures the median of five timed batches after warmup and uses `GC.GetAllocatedBytesForCurrentThread()` for managed allocations. The comparison used the same Windows x64 host and .NET SDK 11.0.101 with `DOTNET_TieredCompilation=0` for both builds. The baseline predates the pooled file I/O and formatter optimizations. [Baseline commit](https://github.com/stebet/Stebet.SqlFormatter/commit/7952aedc257e3e47c180085c46d931f857969e28) · [Benchmark source and workloads](../tests/Stebet.SqlFormat.Tests/Benchmarks.cs)

| Workload | Before, MiB/s | After, MiB/s | After, managed bytes/op |
| --- | ---: | ---: | ---: |
| T-SQL clean lint | 61.8 | 73.8 | 0 |
| T-SQL dirty lint | 57.0 | 100.3 | 0 |
| Standard SQL clean lint | 69.1 | 81.1 | 0 |
| Standard SQL dirty lint | 64.7 | 171.1 | 0 |
| 32-join tree clean lint | 43.2 | 50.8 | 0 |
| 32-join tree dirty lint | 30.9 | 99.7 | 0 |
| T-SQL dirty format to string | 51.4 | 42.5 | 215,056 |
| Standard SQL dirty format to string | 59.0 | 73.3 | 215,304 |
| 32-join tree dirty format to string | 27.4 | 32.5 | 272,368 |
| T-SQL dirty format to pooled output | — | 64.8 | 0 |
| Standard SQL dirty format to pooled output | — | 70.2 | 0 |
| 32-join tree dirty format to pooled output | — | 32.9 | 0 |

The CLI consumes pooled output directly. Returning a changed string requires one result allocation, and that path slowed down for the T-SQL fixture mix. Lint tokenizes the whole file to catch lexical errors, then stops rendering when it finds the first formatting difference. The location of that difference affects throughput.

Linting a directory of 64 short, clean SQL files in one process used **41,768 managed bytes**, down from **81,112**. Elapsed time rose from 4.12 to 4.28 ms. Paths, file handles, configuration discovery, initial pool growth and process startup still incur costs. The allocation regression test covers repeated in-memory formatting and linting with warmed buffers.

Run the benchmark from the repository root with this command. It reports the full workload matrix, including clean formatting, short statements and wildcard EditorConfig sections.

```console
dotnet run --project tests/Stebet.SqlFormat.Tests -c Release -- --benchmark
```
