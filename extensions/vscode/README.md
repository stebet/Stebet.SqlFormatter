# Stebet SQL Formatter

Format standard SQL and SQL Server T-SQL using the same rules as [Stebet.SqlFormatter](https://github.com/stebet/Stebet.SqlFormatter) in CI. The extension runs locally in your workspace and bundles the native formatter. No .NET SDK or database connection is required.

## Getting started

Open a SQL file in a trusted workspace. Run **Format Document With…** and select **Stebet SQL Formatter**. You can also use **Format Selection** on a self-contained SQL statement.

To format SQL automatically when saving, add this to your VS Code settings.

```json
{
  "[sql]": {
    "editor.defaultFormatter": "stebet.sqlformatter",
    "editor.formatOnSave": true
  }
}
```

## Diagnostics and fixes

- **SQL001** marks the first formatting difference. Use **Quick Fix → Format SQL file** to apply all formatting changes to the open buffer. The **Fix all SQL formatting** source action also operates on the current file.
- **SQL002** reports invalid settings or input such as an unterminated string or an unmatched parenthesis. Correct the error before formatting. Use your database engine to check syntax and semantics.

## Configuration

Use **Stebet SQL Formatter: Show Effective Configuration** to inspect a SQL file's settings and where each came from. The extension checks unsaved SQL using the file's `.editorconfig` hierarchy. For example, add these rules to your project's `.editorconfig` to use standard SQL.

```ini
[*.sql]
sql_dialect = standard
sql_keyword_case = upper
indent_style = space
indent_size = 2
```

The default dialect is T-SQL. [Build an EditorConfig](https://sqlformat.stebet.net/) or [browse the rule reference](https://github.com/stebet/Stebet.SqlFormatter/blob/main/docs/index.md).

## Supported platforms

Windows, macOS and Linux (glibc) on x64 and Arm64. For remote workspaces, install the extension on the workspace host. The native server requires a trusted workspace and a desktop or remote extension host.

The software is licensed under MIT. The Stebet logo is excluded from the software license.
