# Statements and clause alignment

`sql_dml_collapse_length` defaults to `75`. Short statements fit on one line. Longer statements put major clauses on separate lines. `sql_clause_alignment` defaults to `right`, which aligns the last letter of each clause’s first keyword. For `GROUP BY` and `ORDER BY`, the alignment ends at `GROUP` and `ORDER`. Set it to `left` to align the first letters.

`sql_blank_line_between_statements` defaults to `true` in both dialects. It inserts one empty line between statements, including inside blocks. Set it to `false` for adjacent statements. T-SQL groups consecutive declarations and consecutive assignments separately. The [variable spacing](tsql-control-flow.md) and [batch spacing](tsql-batches.md) settings control the gap after the last variable group and after `GO`.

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
