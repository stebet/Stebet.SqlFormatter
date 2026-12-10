# Comments

Trailing comments on adjacent select-list items align. The next item starts under the first, and comment text is copied verbatim. Multiline comment interiors and SQL string contents retain their whitespace.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
```

**Before**

```sql
select a, -- key
AccountReference, -- display name
Region from dbo.Customers where Active=1;
```

**After**

```sql
SELECT a,                -- key
       AccountReference, -- display name
       Region
  FROM dbo.Customers
 WHERE Active = 1;
```

[Configuration index](index.md)
