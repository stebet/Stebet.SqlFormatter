# CASE expressions

`sql_case_collapse_length` defaults to `100` in both dialects. A short expression stays compact. An expanded simple `CASE` indents each `WHEN` and keeps its `THEN` result on the same line.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
sql_case_collapse_length = 0
```

**Before**

```sql
select case Status when 1 then 'open' else 'closed' end from Tickets;
```

**After**

```sql
SELECT CASE Status
  WHEN 1 THEN 'open'
  ELSE 'closed'
END FROM Tickets;
```

[Configuration index](index.md)
