# T-SQL declarations and control flow

`sql_tsql_declare_assignment_new_line` defaults to `false`, keeping `DECLARE @state INT = 1;` on one line. Set it to `true` to place `=` and the assigned value on an indented line.

## Variable groups

Consecutive `DECLARE` statements form one group and consecutive `SET @variable` statements form another. [Statement spacing](statements.md) controls the empty line between the two groups. `sql_tsql_blank_line_after_variable_group` defaults to `true` and controls the empty line after the last group before another statement or standalone comment. Neither rule adds a trailing blank line at the end of a file or block.

Session settings such as `SET NOCOUNT ON` and the `SET` clause of an `UPDATE` are outside these groups.

```sql
DECLARE @id INT;
DECLARE @qty INT;

SET @id = 707;
SET @qty = 6;

SELECT * FROM Stock WHERE ProductID = @id;

UPDATE Stock SET Quantity = @qty WHERE ProductID = @id;
```

## Control flow

`sql_tsql_control_flow_collapse_length` defaults to `100` and controls the layout of `IF`, `WHILE`, and `BEGIN` blocks. The older `sql_control_flow_collapse_length` spelling remains an alias, including for inheritance and `unset`.

A `WHILE` condition starts on its own line. A single statement controlled by `IF`, `ELSE`, or `WHILE` begins on an indented line. [Loop example](../tests/Stebet.SqlFormat.Tests/Fixtures/control-generate-token.expected.sql)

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
DECLARE @state INT = 1;

IF @state > 0
BEGIN
  SELECT CASE @state
           WHEN 1 THEN 'open'
           ELSE 'closed'
         END;
END;
```

[Configuration index](index.md)
