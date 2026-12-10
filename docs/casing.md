# Casing and spacing

`sql_keyword_case`, `sql_function_case`, and `sql_type_case` each default to `upper`. Choose `upper`, `lower`, or `preserve` independently. Casing applies to the selected dialect’s vocabulary. For example, standard mode recognizes `CHAR_LENGTH`, while T-SQL mode recognizes `LEN`. Identifiers and string contents retain their spelling. Binary operators have surrounding spaces, a comma has one following space, and a unary sign stays with its operand.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
```

**Before**

```sql
select cast(LineTotal-1 as decimal(9,2)),abs(-3) from "Order";
```

**After**

```sql
SELECT CAST(LineTotal - 1 AS DECIMAL(9, 2)), ABS(-3) FROM "Order";
```

[Configuration index](index.md)
