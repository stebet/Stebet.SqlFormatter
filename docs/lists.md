# Lists and predicates

Long clauses can break after commas and before `AND` or `OR`. Function arguments, literal `IN` lists, and the two bounds of `BETWEEN` stay together. This example uses a width of 35 columns.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
max_line_length = 35
```

**Before**

```sql
select CustomerId,coalesce(LastName,FirstName) from Customers where RegionId in (1,2,3) and Spend between 10 and 20;
```

**After**

```sql
SELECT CustomerId,
       COALESCE(LastName, FirstName)
  FROM Customers
 WHERE RegionId IN (1, 2, 3)
       AND Spend BETWEEN 10 AND 20;
```

[Configuration index](index.md)
