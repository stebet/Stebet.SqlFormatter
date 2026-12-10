# T-SQL batches and SQLCMD

`sql_tsql_batch_separator_case` controls standalone `GO`, including a separator with a repeat count or trailing comment. It inherits `sql_keyword_case` unless set to `upper`, `lower`, or `preserve`. T-SQL mode also recognizes bracketed identifiers, `@` variables, `#` temporary names, SQLCMD directive lines, and substitutions. Extra blank lines between statements and batches are removed.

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
