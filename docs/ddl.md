# Table definitions and constraints

`sql_ddl_collapse_length` defaults to `200`. Expanded table definitions align column names, types, and constraints. Composite keys put each column on a separate line. This example sets the threshold to `0`.

## Standard SQL example

```ini
[*.sql]
sql_dialect = standard
sql_ddl_collapse_length = 0
```

**Before**

```sql
create table Stock (ShopId integer not null,ItemCode varchar(12) not null,primary key (ShopId,ItemCode));
```

**After**

```sql
CREATE TABLE Stock
(
  ShopId   INTEGER     NOT NULL,
  ItemCode VARCHAR(12) NOT NULL,
  PRIMARY KEY (
    ShopId,
    ItemCode
  )
);
```

[Configuration index](index.md)
