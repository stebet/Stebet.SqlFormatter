# Stebet.SqlFormatter

Format and lint standard SQL and SQL Server T-SQL with the same EditorConfig rules on your workstation and in CI.

## Install

Use the .NET 11 SDK to install the tool. The SDK chooses a native binary for Windows, Linux (glibc), or macOS on x64 or ARM64, with a managed fallback for other compatible platforms.

```console
dotnet tool install --global Stebet.SqlFormatter
sqlformat --version
```

## Format and check SQL

Start with a preview. Use `format` without `--diff` to apply the changes in place.

```console
sqlformat format --diff database
sqlformat format database
sqlformat lint database
```

Directory searches include subdirectories by default. Use `--no-recursive` to check only the top level. In CI, `lint` exits with 0 for clean input, 1 for formatting differences or 2 for errors. It leaves files unchanged.

To work with a single file or an unsaved editor buffer, write the formatted result to stdout.

```console
sqlformat format --stdout database/Orders.sql
echo "select id,name from Customers" | sqlformat format - --stdin-filename database/Customers.sql
```

## Configure formatting

Use the [EditorConfig builder](https://sqlformat.stebet.net/) to preview settings or add a section like this to your `.editorconfig`.

```ini
[*.sql]
sql_dialect = tsql
sql_keyword_case = upper
indent_style = space
indent_size = 2
```

Run `sqlformat config database/Orders.sql` to see which settings apply and where they came from. Run `sqlformat --help` for all commands.

For diagnostics and code fixes in C# and Visual Basic projects, install [Stebet.SqlFormatter.Analyzers](https://www.nuget.org/packages/Stebet.SqlFormatter.Analyzers).

For editor integration, run `sqlformat lsp` over stdio. The [VS Code extension](https://github.com/stebet/Stebet.SqlFormatter/blob/main/docs/vscode.md) includes the native server, live diagnostics, formatting and Quick Fixes.

## Tab completion

Run the command for your shell or add it to your shell profile. In Zsh, run it after `compinit`.

| Shell | Command |
| --- | --- |
| PowerShell | `sqlformat completions powershell \| Out-String \| Invoke-Expression` |
| Bash | `source <(sqlformat completions bash)` |
| Zsh | `source <(sqlformat completions zsh)` |
| Fish | `sqlformat completions fish \| source` |

Try pressing Tab after `sqlformat fo` or `sqlformat format --d`. Your shell handles file and directory names.

## License

The software is licensed under MIT. The Stebet logo is excluded from the software license.
