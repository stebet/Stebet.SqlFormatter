# T-SQL declarations and control flow

`sql_tsql_declare_assignment_new_line` defaults to `true`. It places `=` and the assigned value on an indented line in `DECLARE`. Set it to `false` for `DECLARE @state INT = 1;` on one line. `sql_tsql_control_flow_collapse_length` defaults to `100` and controls the layout of `IF`, `WHILE`, and `BEGIN` blocks. The older `sql_control_flow_collapse_length` spelling remains an alias, including for inheritance and `unset`.

## T-SQL example

`sql_tsql_blank_line_after_variable_group` defaults to `true`. Consecutive `DECLARE` and `SET @variable` statements form one group. One empty line separates the group from the next statement or standalone comment. The group can end at the end of a file or block without a trailing empty line. Session settings such as `SET NOCOUNT ON` and the `SET` clause of an `UPDATE` are outside this rule. Set the option to `false` to disable the group spacing.

A `WHILE` condition starts on its own line. When it follows another statement, one empty line separates them, including in a short `BEGIN` block. A single statement controlled by `IF`, `ELSE`, or `WHILE` begins on an indented line. [Loop example](../tests/Stebet.SqlFormat.Tests/Fixtures/control-generate-token.expected.sql)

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
