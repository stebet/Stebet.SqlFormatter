# Stebet.SqlFormatter

A dependency-free .NET 11 command-line formatter and style linter for standard SQL and SQL Server T-SQL. Use `sqlformat lint` in CI and `sqlformat format` to apply the same rules locally. Each file uses the dialect and settings from its EditorConfig hierarchy. [Configuration and rule examples](docs/index.md)

## Install

Download the **nuget-tool** artifact from a successful GitHub Actions run, extract its packages into a directory, and install from that directory with the .NET 11 SDK.

```console
dotnet tool install --global Stebet.SqlFormatter --configfile ./packages/NuGet.Config
sqlformat --help
```

The SDK selects a trimmed, single-executable Native AOT implementation for Windows, Linux (glibc), and macOS on x64 or ARM64. The package set also includes an `any` framework-dependent implementation for other compatible .NET 11 runtimes. For standalone use, extract the executable from the matching **binary-<rid>** artifact. [Tool packaging](https://learn.microsoft.com/en-us/dotnet/core/tools/rid-specific-tools)

## Usage

For build diagnostics and an editor code fix on SQL files in C# and Visual Basic projects, install the separate analyzer package. [Roslyn setup](docs/roslyn.md)

```console
sqlformat lint database
sqlformat format --recursive database
sqlformat format database/migrations database/views/CurrentOrders.sql
```

Both commands search directories recursively for `.sql` files by default. Use `--recursive` (short form `-r`) to request this explicitly, or `--no-recursive` to process only files directly inside each named directory. Use `--` before a path that starts with a dash.

Lint reports the first difference per file as `path(line,column): SQL001 formatting differs`. Formatting prints changed paths and preserves the timestamps of clean files. Lint checks formatting and lexical structure. Use your database engine for syntax and semantic validation.

| Exit code | Meaning |
| --- | --- |
| 0 | Clean lint or successful formatting |
| 1 | Lint found a formatting difference |
| 2 | Invalid arguments, settings, input, or file access error |

## Build and test

```console
dotnet test Stebet.SqlFormat.slnx -c Release
dotnet run --project src/Stebet.SqlFormat -- lint database
dotnet run --project tests/Stebet.SqlFormat.Tests -c Release -- --benchmark
```

To create a local package feed, pack the selector and fallback, then pack your host RID into the same directory. This example targets Windows x64. Native builds require the host platform’s compiler and linker. [Native AOT prerequisites](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)

```console
dotnet pack src/Stebet.SqlFormat -c Release -o artifacts/packages
dotnet pack src/Stebet.SqlFormat -c Release -r win-x64 -o artifacts/packages
dotnet tool install --tool-path artifacts/tools --add-source ./artifacts/packages Stebet.SqlFormatter
```

The test executable checks paired SQL fixtures, second-pass stability, and CLI behavior. GitHub Actions reports formatter line and branch coverage and builds the tool package set. [SQL fixtures](tests/Stebet.SqlFormat.Tests/Fixtures) · [CI workflow](.github/workflows/ci.yml)

The performance report compares native CLI timings, engine throughput, and managed allocations on standard SQL, T-SQL and join-heavy queries. [Benchmarks and results](docs/performance.md)
