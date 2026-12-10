# INSERT columns and values

Column and value lists stay compact while they fit. Longer lists can place each item on its own line inside the parentheses. The layout applies to both dialects. This example uses T-SQL variables and a width of 30 columns.

## T-SQL example

```ini
[*.sql]
sql_dialect = tsql
max_line_length = 30
```

**Before**

```sql
insert into AuditLog (AccountId,EventType,EventTime) values (@AccountId,@EventType,@EventTime);
```

**After**

```sql
INSERT INTO AuditLog (
  AccountId,
  EventType,
  EventTime
)
VALUES (
  @AccountId,
  @EventType,
  @EventTime
);
```

[Configuration index](index.md)
