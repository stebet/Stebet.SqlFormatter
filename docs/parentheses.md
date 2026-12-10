# Parenthesized expressions

`sql_parentheses_collapse_length` defaults to `100`. Setting it to `0` expands even a short grouped calculation. Function calls and literal `IN` lists have their own compact layout.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
sql_parentheses_collapse_length = 0
```

**Before**

```sql
select (Price-Discount)*Quantity from Sales;
```

**After**

```sql
SELECT (
  Price - Discount
) * Quantity FROM Sales;
```

[Configuration index](index.md)
