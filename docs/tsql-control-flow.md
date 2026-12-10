# T-SQL declarations and control flow

`sql_tsql_declare_assignment_new_line` defaults to `true`. It places `=` and the assigned value on an indented line in `DECLARE`. Set it to `false` for `DECLARE @state INT = 1;` on one line. `sql_tsql_control_flow_collapse_length` defaults to `100` and controls the layout of `IF`, `WHILE`, and `BEGIN` blocks. The older `sql_control_flow_collapse_length` spelling remains an alias, including for inheritance and `unset`.

## T-SQL example

```ini
[*.sql]
sql_dialect = tsql
sql_tsql_control_flow_collapse_length = 0
sql_case_collapse_length = 0
```

**Before**

```sql
declare @state int=1;
if @state>0 begin select case @state when 1 then 'open' else 'closed' end; end;
```

**After**

```sql
DECLARE @state INT
  = 1;
IF @state > 0
BEGIN
  SELECT CASE @state
    WHEN 1 THEN 'open'
    ELSE 'closed'
  END;
END;
```

[Configuration index](index.md)
