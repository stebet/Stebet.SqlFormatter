# CTEs and subqueries

`sql_subquery_collapse_length` defaults to `100`. Each CTE starts on a new line below `WITH` or `WITH RECURSIVE`. Its body is indented inside aligned parentheses. Short subqueries can stay inline. Joined queries use the configured join indentation.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
```

**Before**

```sql
with recursive seq(n) as (values (1) union all select n+1 from seq where n<3) select n from seq;
```

**After**

```sql
WITH RECURSIVE
  seq(n) AS
  (
    VALUES (1) UNION ALL SELECT n + 1 FROM seq WHERE n < 3
  )
SELECT n
  FROM seq;
```

[Configuration index](index.md)
