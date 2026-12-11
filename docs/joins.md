# Join indentation and column order

`sql_join_indentation = scoped` expands joined queries. Each join sits one indentation level below the deepest earlier table referenced in its `ON` clause. A sibling returns to the same indentation as its peers. A join without a matching reference, including `CROSS JOIN` and `JOIN … USING`, starts one level below `FROM`. Each subquery has its own alias scope.

`sql_join_condition_order = joined_first` puts the new table’s qualified column on the left of a direct comparison with an earlier table. Swapping a directional comparison also reverses its operator, so `A.Start < B.Finish` becomes `B.Finish > A.Start`. Expressions, comments within a comparison, and nested subqueries keep their operand order in the enclosing predicate. Set the options to `flat` or `preserve` respectively to turn off each behavior. Both rules apply to both dialects.

## T-SQL example

`CROSS APPLY` and `OUTER APPLY` use the same indentation as joins. A table-valued function nests under the deepest earlier table referenced by its arguments. In a multiline derived table, the inner query starts one indent inside its `FROM` or join, and the closing parenthesis returns to that clause. Each query aligns its own `SELECT`, `FROM`, and `WHERE` according to `sql_clause_alignment`. [Derived table and CROSS APPLY example](../tests/Stebet.SqlFormat.Tests/Fixtures/derived-apply.expected.sql)

```ini
[*.sql]
sql_dialect = tsql
```

**Before**

```sql
select * from dbo.TableA A inner join dbo.TableB B on A.Id=B.Id inner join dbo.TableC C on B.Id=C.Id inner join dbo.TableD D on A.Id=D.Id;
```

**After**

```sql
SELECT *
  FROM dbo.TableA A
    INNER JOIN dbo.TableB B ON B.Id = A.Id
      INNER JOIN dbo.TableC C ON C.Id = B.Id
    INNER JOIN dbo.TableD D ON D.Id = A.Id;
```

[Configuration index](index.md)
