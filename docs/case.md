# CASE expressions

`sql_case_collapse_length` defaults to `100` in both dialects. A short expression stays compact. An expanded simple `CASE` indents `WHEN` and `ELSE` one level from the opening `CASE` and aligns `END` with it. The surrounding query places each clause on its own line even if the query is short.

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
       END
  FROM Tickets;
```

[Configuration index](index.md)
