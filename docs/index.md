# Configuration and formatting rules

Set the dialect for each group of files in `.editorconfig`. T-SQL is the default for compatibility with the original HIBP profile. This example selects standard SQL for the project and T-SQL under `sqlserver/`.

```ini
root = true

[*.sql]
sql_dialect = standard
indent_size = 2

[sqlserver/**/*.sql]
sql_dialect = tsql
sql_tsql_batch_separator_case = upper
```

`standard` handles common SQL queries and DDL, including double-quoted identifiers, concatenation, typed literals, Boolean expressions, recursive CTEs, and `OFFSET` / `FETCH`. `tsql` selects SQL Server vocabulary and script conventions such as bracket-delimited names, `TOP`, `GO`, and SQLCMD. Dialect selection is explicit and applies to both CLI commands. Shared `sql_*` rules apply to both dialects. The effects of `sql_tsql_*` rules are confined to T-SQL. [SQL keyword reference](https://www.postgresql.org/docs/current/sql-keywords-appendix.html)

## Rule categories

These rules also run on SQL additional files in Roslyn projects. [Analyzer and code fix setup](roslyn.md)

| Category | Settings or behavior |
| --- | --- |
| [Casing and spacing](casing.md) | Keyword, function and type casing |
| [Statements and clause alignment](statements.md) | Statement spacing, DML collapse threshold and clause alignment |
| [Join indentation and column order](joins.md) | Parent indentation and joined-column-first comparisons |
| [Lists and predicates](lists.md) | List width, boolean operators, function arguments, and IN lists |
| [INSERT columns and values](insert.md) | Column and value list layout |
| [CTEs and subqueries](subqueries.md) | CTE indentation and subquery collapse threshold |
| [Parenthesized expressions](parentheses.md) | Expression collapse threshold |
| [Table definitions and constraints](ddl.md) | DDL collapse threshold and column alignment |
| [CASE expressions](case.md) | CASE collapse threshold |
| [T-SQL declarations and control flow](tsql-control-flow.md) | Variable-group spacing, DECLARE assignments and control-flow layout |
| [Comments](comments.md) | Trailing, line and block comments |
| [T-SQL batches and SQLCMD](tsql-batches.md) | GO casing, blank lines after GO, repeat counts and SQLCMD |
| [Whitespace and line endings](whitespace.md) | Indentation, tabs, final newline, line endings and line width |

## How settings are resolved

Run `sqlformat config path/to/query.sql` to see the settings for a specific path. The CLI resolves the same sections it uses for formatting without opening the SQL file. Each row shows the winning file and line, a built-in default or the setting that supplies the value. An `unset` annotation shows where an inherited value was cleared. For `end_of_line`, `auto` means the formatter uses the first line ending in the input and falls back to LF.

The nearest applicable setting wins. The CLI reads parent configurations first and matching sections from top to bottom. `root = true` stops the directory search. `unset` removes the inherited value and restores the built-in behavior. Supported globs include `*`, `**`, `?`, character classes, and alternatives such as `{views,tables}`. Numeric brace ranges are outside the supported subset. Invalid values for supported SQL settings and unknown `sql_*` keys produce exit code 2. [EditorConfig specification](https://spec.editorconfig.org/)

The built-in style takes its casing, alignment and collapse thresholds from the HIBP Redgate profile. The formatter uses object-name spelling from the script and copies multiline comment interiors verbatim. Thresholds count UTF-16 code units in the compact SQL spelling, including normalized spaces. Reaching the threshold enables expanded layout. Zero forces expansion for eligible constructs. The profile leaves line width unspecified, so the default is 120 columns. [Repository configuration](../.editorconfig) · [HIBP profile](../HIBP-SQL-Format.json) · [SQL Style Guide](https://www.sqlstyle.guide/#query-syntax)

## SQL file handling

UTF-8 files may include a byte-order mark. UTF-16 and UTF-32 files require one. Formatting preserves encoding and BOM, rejects invalid byte sequences and unterminated literals, and replaces each changed file from a temporary file in the same directory. Directory traversal skips reparse points.

For measured file-processing times and allocation costs, see the [performance report](performance.md).
