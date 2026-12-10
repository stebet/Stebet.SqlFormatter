# Statements and clause alignment

`sql_dml_collapse_length` defaults to `75`. Short statements fit on one line. Longer statements put major clauses on separate lines. `sql_clause_alignment` defaults to `right`, which aligns their last letters. Set it to `left` to align their first letters. Standard SQL examples include typed literals, double-quoted identifiers, `||`, and `FETCH FIRST`.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
```

**Before**

```sql
select "Display Name"||'!' from People where Active=true order by "Display Name" fetch first 2 rows only;
```

**After**

```sql
  SELECT "Display Name" || '!'
    FROM People
   WHERE Active = TRUE
ORDER BY "Display Name"
   FETCH FIRST 2 ROWS ONLY;
```

[Configuration index](index.md)
