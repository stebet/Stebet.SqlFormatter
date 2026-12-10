# Whitespace and line endings

`indent_style` defaults to `space` and also accepts `tab`. `indent_size` defaults to `2` columns and accepts `1`–`256` or `tab`. `tab_width` defaults to the indent size and accepts `1`–`256`. `end_of_line` accepts `lf`, `crlf`, or `cr`. Without a setting the first line ending wins, with LF for files containing none. `insert_final_newline` defaults to `true`. An empty output stays empty.

`max_line_length` defaults to `120`, accepts a positive integer or `off`, and guides layout at clause and list boundaries. Literals and indivisible items can exceed it. Here a four-space indent is visible inside the expression.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
indent_style = space
indent_size = 4
sql_parentheses_collapse_length = 0
```

**Before**

```sql
select (a+b) from Totals;
```

**After**

```sql
SELECT (
    a + b
) FROM Totals;
```

[Configuration index](index.md)
