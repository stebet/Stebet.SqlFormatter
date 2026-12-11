# T-SQL batches and SQLCMD

`sql_tsql_batch_separator_case` controls standalone `GO`, including a separator with a repeat count or trailing comment. It inherits `sql_keyword_case` unless set to `upper`, `lower`, or `preserve`. T-SQL mode also recognizes bracketed identifiers, `@` variables, `#` temporary names, SQLCMD directive lines, and substitutions.

`sql_tsql_blank_line_after_go` defaults to `true`. It puts one empty line between a batch separator and the next line of SQL, a comment, or a SQLCMD directive. Set it to `false` to keep those lines adjacent. A final `GO` follows the file’s `insert_final_newline` setting.

## T-SQL example

```ini
[*.sql]
sql_dialect = tsql
sql_tsql_batch_separator_case = lower
```

**Before**

```sql
:setvar Schema "dbo"
select N'go  -- literal' as [Batch Name];

go 2 -- repeat

select Id from $(Schema).Log;
```

**After**

```sql
:setvar Schema "dbo"
SELECT N'go  -- literal' AS [Batch Name];
go 2 -- repeat

SELECT Id FROM $(Schema).Log;
```

[Configuration index](index.md)
