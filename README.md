# Stebet.SqlFormatter

A dependency-free .NET 11 command-line formatter and style linter for standard SQL and SQL Server T-SQL. Use `sqlformat lint` in CI and `sqlformat format` to apply the same rules locally. Each file uses the dialect and settings from its EditorConfig hierarchy. [Configuration and rule examples](docs/index.md)

## VS Code

[Install Stebet SQL Formatter from a VSIX](docs/vscode.md) to format SQL documents and selections, see live diagnostics and apply **Quick Fix → Format SQL file**. The extension bundles the native language server and uses the same EditorConfig settings as the CLI. Other editors can start the server with `sqlformat lsp` over stdio.

## EditorConfig builder

The [browser wizard](https://sqlformat.stebet.net) lets you choose formatting options side by side using AdventureWorks examples or your own SQL. It runs the same .NET formatter locally in WebAssembly. Copy the resulting SQL section into an existing EditorConfig or extract the downloaded ZIP in your project. [Build and deployment details](site/README.md)

## Example

**Before**

```sql
select * from dbo.TableA A inner join dbo.TableB B on A.Id=B.Id inner join dbo.TableC C on B.Id=C.Id inner join dbo.TableD D on A.Id=D.Id;
```

**After**

```sql
SELECT *
  FROM dbo.TableA A
    INNER JOIN dbo.TableB B ON B.Id = A.Id
      INNER JOIN dbo.TableC C ON C.Id = B.Id
    INNER JOIN dbo.TableD D ON D.Id = A.Id;
```

By default, each join nests under the table it references. The formatter puts the joined column first in simple comparisons. Set `sql_join_condition_order = preserve` to keep the original order. [Join settings](docs/joins.md)

## Install

Install [Stebet.SqlFormatter from NuGet](https://www.nuget.org/packages/Stebet.SqlFormatter) with the .NET 11 SDK.

```console
dotnet tool install --global Stebet.SqlFormatter
sqlformat --version
sqlformat --help
```

The SDK selects a trimmed, single-executable Native AOT implementation for Windows, Linux (glibc), and macOS on x64 or ARM64. The package set also includes an `any` framework-dependent implementation for other compatible .NET 11 runtimes. For standalone use, extract the executable from the matching **binary-<rid>** artifact. [Tool packaging](https://learn.microsoft.com/en-us/dotnet/core/tools/rid-specific-tools)

## Tab completion

Run the command for your shell or add it to your shell profile. In Zsh, run it after `compinit`.

| Shell | Command |
| --- | --- |
| PowerShell | `sqlformat completions powershell \| Out-String \| Invoke-Expression` |
| Bash | `source <(sqlformat completions bash)` |
| Zsh | `source <(sqlformat completions zsh)` |
| Fish | `sqlformat completions fish \| source` |

Try pressing Tab after `sqlformat fo` or `sqlformat format --d`. Your shell handles file and directory names.

## Usage

For build diagnostics and an editor code fix in C# and Visual Basic projects, run `dotnet add package Stebet.SqlFormatter.Analyzers`. Set `SqlFormatIncludeSqlFiles` to `true` to discover SQL files automatically. [Roslyn setup](docs/roslyn.md)

```console
sqlformat lint database
sqlformat --check database
sqlformat format --diff database
sqlformat format --recursive database
sqlformat format database/migrations database/views/CurrentOrders.sql
```

`sqlformat --check` and `sqlformat format --check` are aliases for `sqlformat lint`. All three leave files unchanged. Use `sqlformat lint --help` or `sqlformat format --help` for command-specific options.

Both commands search directories recursively for `.sql` files by default. Use `--recursive` (short form `-r`) to request this explicitly, or `--no-recursive` to process only files directly inside each named directory. Use `--` before a path that starts with a dash.

Lint reports the first difference per file as `path(line,column): SQL001 formatting differs`. Formatting prints changed paths and preserves the timestamps of clean files. Lint checks formatting and lexical structure. Use your database engine for syntax and semantic validation.

### Pipes and editor integrations

```console
echo "select 1" | sqlformat format -
sqlformat format --stdout database/Users.sql
sqlformat format - --stdin-filename database/Users.sql
```

Use `-` to read UTF-8 SQL from stdin or `--stdout` to format one file without modifying it. Both formatting modes write only the resulting SQL to stdout, even when the input is already formatted. Redirected output is UTF-8 without a BOM.

For an unsaved editor buffer, pipe its text to the third command. The filename selects the EditorConfig hierarchy and labels diagnostics and diffs. The CLI never reads or writes that file. The default path is `stdin.sql` in the working directory. Stdin also works with `lint`, `--check` and `--diff`.

### Explain settings

Run `sqlformat config database/Users.sql` to see each effective value and the `.editorconfig` file and line that set it. The report also identifies defaults, derived values and rules that are inactive for the selected dialect. The file can be an unsaved path. [Settings and inheritance](docs/index.md#how-settings-are-resolved)

### Preview changes

Run `sqlformat format --diff database` to see what would change without writing any files. Each changed file gets a unified diff with three lines of context. Clean files produce no diff. You can also use `--diff` with `lint` or `--check` to see the proposed edits in place of the first-difference diagnostic.

```diff
--- a/database/Users.sql
+++ b/database/Users.sql
@@ -1 +1 @@
-select id,name from Users where Active=1;
+SELECT id, name FROM Users WHERE Active = 1;
```

### Output and exit codes

The CLI writes results to stdout and errors to stderr. File operations and checks also print a summary to stderr. A directory search that finds no SQL files produces a warning and exits successfully.

| Exit code | Meaning |
| --- | --- |
| 0 | No changes needed, successful formatting or a configuration report |
| 1 | Lint or diff found formatting differences |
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

The test executable checks paired SQL fixtures, second-pass stability, and CLI behavior. GitHub Actions reports formatter line and branch coverage and builds the tool package set. [SQL fixtures](tests/Stebet.SqlFormat.Tests/Fixtures) · [CI workflow](.github/workflows/package.yml)

### Releases

Each successful push build on `main` creates a [GitHub Release](https://github.com/stebet/Stebet.SqlFormatter/releases) at the tested commit. Its notes link to the non-merge commits since the previous release. The first release includes the full non-merge history. Download the NuGet packages, native CLI archives, VSIX files, EditorConfig builder site, coverage report and `SHA256SUMS` from the release assets.

NuGet.org trusted publishing checks the entire push. CLI project changes publish the tool selector, portable fallback and six native packages together. Analyzer or code fix changes publish only the Roslyn package. Shared engine and common build changes publish both families. Documentation, tests, site, workflow and VS Code client changes alone skip NuGet.org. Pull requests, other branches and manual runs only build and verify the NuGet packages.

For a local feed, download all `.nupkg` files and `NuGet.Config` from one release into `./packages`, or extract the **nuget-tool** Actions artifact there. Pass `--configfile ./packages/NuGet.Config` to `dotnet tool install`. [VS Code packages have a separate manual Marketplace release](docs/vscode.md#publish-to-visual-studio-marketplace).

All NuGet packages in a run share `YYMM.ddHH.mmss.buildnumber`, using the run's UTC creation time and GitHub Actions run number. Run 1 at 21:36:00 UTC on December 14, 2026 produces `2612.1421.3600.1`. NuGet removes leading zeros from numeric fields. The CLI displays the original timestamp.

The performance report compares native CLI timings, engine throughput, and managed allocations on standard SQL, T-SQL and join-heavy queries. [Benchmarks and results](docs/performance.md)

## License

The software is licensed under the [MIT License](LICENSE). The Stebet logo and the site's Aurora background are excluded from the software license. The [sample SQL and fonts](site/README.md#example-and-fonts) retain their own licenses.
