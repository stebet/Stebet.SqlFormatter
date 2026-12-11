using System.Text;
using Stebet.SqlFormat;

var style = new Style();
var fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");
if (args is ["--benchmark", var directory])
{
    Benchmarks.RunDirectory(directory);
    return 0;
}
if (args is ["--benchmark"])
{
    Benchmarks.Run(fixtures);
    return 0;
}

int passed = 0, failed = 0;
foreach (var file in Directory.GetFiles(fixtures, "*.input.sql", SearchOption.AllDirectories).Order())
{
    Test(Path.GetFileName(file), () =>
    {
        var input = File.ReadAllText(file);
        var expected = File.ReadAllText(file.Replace(".input.sql", ".expected.sql", StringComparison.Ordinal));
        var fixtureStyle = Path.GetDirectoryName(file) == Path.Combine(fixtures, "standard")
            ? style with { Dialect = SqlDialect.Standard } : style;
        Equal(expected, SqlFormatter.Format(input, fixtureStyle));
        Equal(-1, SqlFormatter.FirstDifference(expected, fixtureStyle));
        Equal(true, ReferenceEquals(expected, SqlFormatter.Format(expected, fixtureStyle)));
    });
}

Test("Dialect-specific vocabulary and string boundaries", () =>
{
    var standard = style with { Dialect = SqlDialect.Standard };
    const string query = "select getdate(),current_timestamp from t;";
    Equal("SELECT getdate(), CURRENT_TIMESTAMP FROM t;\n", SqlFormatter.Format(query, standard));
    Equal("SELECT GETDATE(), CURRENT_TIMESTAMP FROM t;\n", SqlFormatter.Format(query, style));
    Equal("SELECT go FROM t;\n", SqlFormatter.Format("select\ngo\nfrom t;", standard));
    Equal("SELECT\nGO\n\nFROM t;\n", SqlFormatter.Format("select\ngo\nfrom t;", style));
    Equal("SELECT 'one'\n' two', U&\"d\\0061t\", X'0a', ARRAY[1, 2];\n",
        SqlFormatter.Format("select 'one'\n' two',U&\"d\\0061t\",X'0a',array[1,2];", standard));
});

Test("Mixed dialect directory, T-SQL overrides and legacy settings", () => InDirectory(dir =>
{
    string server = Directory.CreateDirectory(Path.Combine(dir, "server")).FullName;
    var configPath = Path.Combine(dir, ".editorconfig");
    File.WriteAllText(configPath, """
        root = true
        [*.sql]
        sql_dialect = standard
        sql_control_flow_collapse_length = 2
        sql_tsql_batch_separator_case = lower
        sql_tsql_declare_assignment_new_line = false
        [server/*.sql]
        sql_dialect = tsql
        sql_tsql_control_flow_collapse_length = 80
        """);
    string portable = Path.Combine(dir, "portable.sql"), tsql = Path.Combine(server, "batch.sql");
    File.WriteAllText(portable, "select top, getdate() from t fetch first 1 row only;");
    File.WriteAllText(tsql, "declare @x int=1;\nGO 3");
    Equal(1, Cli.Run(["lint", dir], TextWriter.Null, Console.Error));
    Equal(0, Cli.Run(["format", dir], TextWriter.Null, Console.Error));
    Equal("SELECT top, getdate() FROM t FETCH FIRST 1 ROW ONLY;\n", File.ReadAllText(portable));
    Equal("DECLARE @x INT = 1;\n\ngo 3\n", File.ReadAllText(tsql));
    Equal(0, Cli.Run(["lint", dir], TextWriter.Null, Console.Error));
    Equal(80, new Configuration().Resolve(tsql).ControlFlowLength);
    File.AppendAllText(configPath, "\n[server/*.sql]\nsql_control_flow_collapse_length=unset");
    Equal(100, new Configuration().Resolve(tsql).ControlFlowLength);
    File.AppendAllText(configPath, "\n[*.sql]\nsql_dialect=unknown");
    Equal(2, Cli.Run(["lint", portable], TextWriter.Null, TextWriter.Null));
}));

Test("Join parents, scope boundaries and comparison direction", () =>
{
    foreach (var dialect in new[] { SqlDialect.Standard, SqlDialect.TSql })
    {
        var options = style with { Dialect = dialect, LineLength = 300 };
        const string sql = "select * from A join B on A.x<B.x and A.y<>B.y join C on (B.x>=C.x) join D on A.x+1=D.x;";
        var result = SqlFormatter.Format(sql, options);
        Contains("\n    JOIN B ON B.x > A.x AND B.y <> A.y\n      JOIN C ON (C.x <= B.x)\n    JOIN D ON A.x + 1 = D.x;", result);
        Equal(-1, SqlFormatter.FirstDifference(result, options));
        const string shadow = "select * from A join B on A.k=B.k join D on A.k=D.k and exists (select 1 from X B join Y on B.k=Y.k);";
        result = SqlFormatter.Format(shadow, options);
        Contains("\n    JOIN D ON D.k = A.k", result);
        Contains("JOIN Y ON Y.k = B.k", result);
        Equal(-1, SqlFormatter.FirstDifference(result, options));
        const string derived = "select * from A join (select k from T) as \"Child\" on A.k=\"Child\".k join NextTable N on \"Child\".k=N.k;";
        result = SqlFormatter.Format(derived, options);
        Contains("\"Child\" ON \"Child\".k = A.k\n      JOIN NextTable N ON N.k = \"Child\".k", result);
        Equal(-1, SqlFormatter.FirstDifference(result, options));
        result = SqlFormatter.Format(sql, options with { JoinedColumnFirst = false, ScopedJoins = false });
        Contains("\n  JOIN B ON A.x < B.x AND A.y <> B.y\n  JOIN C ON (B.x >= C.x)", result);
    }
});

Test("T-SQL variable groups and batch spacing", () => InDirectory(dir =>
{
    var path = Path.Combine(dir, "group.sql");
    var config = Path.Combine(dir, ".editorconfig");
    const string input = "set nocount on; declare @x int; set @x=1 -- assigned\nset @x=2; print @x;\ngo 2 -- replay\n\n\nselect 'GO';\ngo";
    const string expected = "SET NOCOUNT ON;\nDECLARE @x INT;\nSET @x = 1 -- assigned\nSET @x = 2;\n\nPRINT @x;\nGO 2 -- replay\n\nSELECT 'GO';\nGO";
    foreach (string newline in new[] { "\n", "\r\n" })
    {
        var options = style with { Newline = newline, FinalNewline = false };
        var result = SqlFormatter.Format(input, options);
        Equal(expected.Replace("\n", newline), result);
        Equal(-1, SqlFormatter.FirstDifference(result, options));
    }
    File.WriteAllText(config, "root=true\n[*.sql]\nsql_tsql_blank_line_after_go=false\nsql_tsql_blank_line_after_variable_group=false");
    var off = new Configuration().Resolve(path);
    Equal("DECLARE @n INT;\nPRINT @n;\nGO\nSELECT 1;\n", SqlFormatter.Format("declare @n int; print @n;\ngo\nselect 1;", off));
    Equal("BEGIN\n  DECLARE @n INT\n  SET @n = 1\n\n  PRINT @n\nEND\n", SqlFormatter.Format("begin declare @n int set @n=1 print @n end", style));
    Equal("UPDATE t SET n = 1;\nSELECT n FROM t;\n", SqlFormatter.Format("update t set n=1; select n from t;", style));
    Equal("SET @x = 1\n\nSELECT @x\n", SqlFormatter.Format("set @x=1 select @x", style));
}));

Test("APPLY follows its table-valued function's parent", () =>
{
    const string query = "select a.id from A a join B b on a.id=b.id cross apply dbo.f(b.id) f outer apply dbo.g(a.id) g where g.id=1;";
    string result = SqlFormatter.Format(query, style);
    Contains("\n  FROM A a\n    JOIN B b ON b.id = a.id\n      CROSS APPLY dbo.f(b.id) f\n    OUTER APPLY dbo.g(a.id) g\n WHERE ", result);
    Equal(-1, SqlFormatter.FirstDifference(result, style));
});

Test("Casing and protected identifiers", () =>
{
    var lower = style with { Keywords = LetterCase.Lower, Functions = LetterCase.Lower, Types = LetterCase.Lower, DmlLength = 200 };
    Equal("select count(MixedCase), dbo.MyFunc([Order]), cast(x as bigint) from [Table];\n",
        SqlFormatter.Format("SELECT COUNT(MixedCase), dbo.MyFunc([Order]), CAST(x AS BIGINT) FROM [Table];", lower));
    Equal("SELECT count, d.date, dbo.count(1), N'select', \"from\" FROM dbo.Source;\n",
        SqlFormatter.Format("select count,d.date,dbo.count(1),N'select',\"from\" from dbo.Source;", style));
    Equal("sElEcT cOuNt(*) fRoM t;\n", SqlFormatter.Format("sElEcT cOuNt(*) fRoM t;", style with
        { Functions = LetterCase.Preserve, Keywords = LetterCase.Preserve }));
});

Test("Nested queries, function arguments and IN lists", () =>
{
    var narrow = style with { DmlLength = 0, SubqueryLength = 0, LineLength = 18, RightAlign = false };
    const string input = "select concat(a,b,c,d) from (select a,b,c,d from t) as q where a in (1,2,3,4) and b between 1 and 9;";
    var output = SqlFormatter.Format(input, narrow);
    Contains("CONCAT(a, b, c, d)", output);
    Contains("FROM (\n  SELECT", output);
    Contains("IN (1, 2, 3, 4)\n  AND b BETWEEN 1 AND 9", output);
    Equal(-1, SqlFormatter.FirstDifference(output, narrow));
});

Test("Type positions, aliases, SQLCMD substitutions and unary signs", () =>
{
    var compact = style with { DmlLength = 300 };
    const string input = "select convert(int, x) as date, char(65), - -2 from dbo.Table$(Suffix);";
    Equal("SELECT CONVERT(INT, x) AS date, CHAR(65), - -2 FROM dbo.Table$(Suffix);\n", SqlFormatter.Format(input, compact));
    Equal("CREATE TABLE dbo.T (id INT, created DATE);\n", SqlFormatter.Format("create table dbo.T (id int,created date);", compact));
});

Test("Pooled buffers, nested CASE and excessive nesting", () =>
{
    string many = "select " + string.Join(',', Enumerable.Repeat("case when a=1 then case when b=2 then 3 end else 4 end", 100)) + " from t;";
    string actual = SqlFormatter.Format(many, style);
    Equal(-1, SqlFormatter.FirstDifference(actual, style));
    Contains("CASE WHEN a = 1 THEN CASE WHEN b = 2 THEN 3 END ELSE 4 END", actual);
    try { SqlFormatter.Format("select " + new string('(', 201) + "1" + new string(')', 201), style); }
    catch (SqlException) { return; }
    throw new Exception("Expected the nesting limit to be enforced.");
});

Test("CASE, control blocks, semicolon-free statements", () =>
{
    var expanded = style with { CaseLength = 0, ControlFlowLength = 0, DmlLength = 0, RightAlign = false };
    var sql = SqlFormatter.Format("if 1=1 begin select case x when 1 then 'a' else 'b' end from t; print 'done'; end;\nselect 2\nselect 3", expanded);
    Contains("\nBEGIN\n  SELECT CASE x\n    WHEN 1 THEN 'a'\n    ELSE 'b'\n  END\n  FROM t;\n  PRINT 'done';\nEND;", sql);
    Contains("SELECT 2\nSELECT 3\n", sql);
    Equal(-1, SqlFormatter.FirstDifference(sql, expanded));
});

Test("Short T-SQL loops, trigger predicates and conditional DDL", () =>
{
    var crlf = style with { Newline = "\r\n" };
    Equal("WHILE 1 = 1\r\n  BREAK;\r\n", SqlFormatter.Format("while 1=1 break;", crlf));
    string block = SqlFormatter.Format("begin set @i=0 while @i<3 set @i=@i+1 end", crlf);
    Equal("BEGIN\r\n  SET @i = 0\r\n\r\n  WHILE @i < 3\r\n    SET @i = @i + 1\r\nEND\r\n", block);
    Equal(-1, SqlFormatter.FirstDifference(block, crlf));
    string guarded = SqlFormatter.Format("if update(Price) print 'while' else if @x=0 return;", style);
    Contains("IF UPDATE", guarded);
    Contains("\n  PRINT 'while'\nELSE IF @x = 0\n  RETURN;", guarded);
    Equal(-1, SqlFormatter.FirstDifference(guarded, style));
    Equal("DROP TABLE IF EXISTS dbo.T;\n", SqlFormatter.Format("drop table if exists dbo.T;", style));
});

Test("Comments, literals, operators and batch boundaries", () =>
{
    const string sql = "select 1 - -2, .5, @a, @@rowcount, 6.1E+02 /* a /* b */ c */; -- tail\r\n\r\ngo 5\r\nselect N'one\r\ntwo', [go], go from T;";
    var output = SqlFormatter.Format(sql, style with { Newline = "\n" });
    Contains("1 - -2, .5, @a, @@rowcount, 6.1E+02 /* a /* b */ c */;", output);
    Contains("-- tail\nGO 5\n\nSELECT N'one\r\ntwo', [go], go FROM T;", output);
    Equal(-1, SqlFormatter.FirstDifference(output, style with { Newline = "\n" }));
});

Test("Thresholds and line endings", () =>
{
    const string flat = "SELECT 1 FROM t;";
    Equal(flat, SqlFormatter.Format(flat, style with { DmlLength = flat.Length + 1, FinalNewline = false }));
    Equal("SELECT 1\r  FROM t;\r", SqlFormatter.Format(flat, style with { DmlLength = flat.Length, Newline = "\r" }));
    Equal("", SqlFormatter.Format(" \r\n\t", style));
    Equal(8, SqlFormatter.FirstDifference("SELECT 1  ", style with { FinalNewline = false }));
});

Test("Formatting stabilizes across layout settings", () =>
{
    string[] scripts = [
        "if @value = 1 select x,y from T where y > 4;",
        "create or alter view dbo.v as select x,y,z from dbo.Orders where OrderId>5;",
        "create procedure dbo.p @n int as begin set nocount on; if @n>0 select @n; end;",
        "select a from t union all select b from u order by a;",
        "insert into dbo.Archive(CustomerName,CreatedDate) select CustomerName,CreatedDate from dbo.CurrentCustomers;",
        "with x(id) as (select Id from dbo.Log) update x set id=1;",
        "select n, sum(n) over (partition by a order by b) from t order by n offset 1 rows fetch next 1 rows only;",
        "begin try begin transaction; select 1; commit; end try begin catch throw; end catch;",
        "select 'ABC' as Result, case when @x=3 then 'three' else 'other' end from dbo.Input;",
        "select a, -- first\n b, -- next\n c from dbo.LongTableName;",
        "select * from dbo.T where exists (select 1 from dbo.S where x in (1,2,3,4));"
    ];
    foreach (var sql in scripts)
        foreach (var length in new[] { 0, 32, 75, 200 })
        {
            var options = style with { DmlLength = length, DdlLength = length, ControlFlowLength = length, LineLength = 60 };
            var formatted = SqlFormatter.Format(sql, options);
            Equal(formatted, SqlFormatter.Format(formatted, options));
        }
});

Test("EditorConfig precedence, glob sections, unset and root", () => InDirectory(dir =>
{
    var sub = Directory.CreateDirectory(Path.Combine(dir, "ddl", "archive")).FullName;
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), """
        root = true
        [*.sql]
        sql_keyword_case = lower
        sql_function_case = lower
        end_of_line = crlf
        [ddl/**/{a,b}?.sql]
        indent_size = 6
        """);
    File.WriteAllText(Path.Combine(sub, ".editorconfig"), """
        [a[12].sql]
        sql_keyword_case = unset
        indent_style = TAB
        tab_width = 3
        """);
    var config = new Configuration();
    var actual = config.Resolve(Path.Combine(sub, "a1.sql"));
    Equal((LetterCase.Upper, LetterCase.Lower, 6, 3, true, "\r\n"),
        (actual.Keywords, actual.Functions, actual.IndentSize, actual.TabWidth, actual.UseTabs, actual.Newline));
    Equal(2, config.Resolve(Path.Combine(sub, "z1.sql")).IndentSize);
    File.WriteAllText(Path.Combine(sub, ".editorconfig"), "root=true\n[*.sql]\nindent_style=tab\nindent_size=tab\ntab_width=4");
    actual = new Configuration().Resolve(Path.Combine(sub, "a1.sql"));
    Equal((4, LetterCase.Upper, null as string), (actual.IndentSize, actual.Functions, actual.Newline));
}));

Test("CLI lint, format, traversal, unchanged files and BOM", () => InDirectory(dir =>
{
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n[*.sql]\nsql_keyword_case=lower\n");
    var sub = Directory.CreateDirectory(Path.Combine(dir, "nested")).FullName;
    var file = Path.Combine(sub, "a.sql");
    File.WriteAllText(file, "Select   1;\r\n", Encoding.Unicode);
    var before = File.ReadAllBytes(file);
    var stdout = new StringWriter();
    Equal(1, Cli.Run(["lint", dir], stdout, Console.Error));
    Contains("a.sql(1,1): SQL001", stdout.ToString());
    Equal(true, before.AsSpan().SequenceEqual(File.ReadAllBytes(file)));
    Equal(0, Cli.Run(["format", dir, file], TextWriter.Null, Console.Error));
    Equal("select 1;\r\n", File.ReadAllText(file));
    Equal(true, File.ReadAllBytes(file).AsSpan().StartsWith(Encoding.Unicode.Preamble));
    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-5));
    var stamp = File.GetLastWriteTimeUtc(file);
    Equal(0, Cli.Run(["format", file], TextWriter.Null, Console.Error));
    Equal(stamp, File.GetLastWriteTimeUtc(file));
    Equal(0, Cli.Run(["lint", dir], TextWriter.Null, Console.Error));
}));

Test("Recursive and top-level directory options", () => InDirectory(dir =>
{
    const string dirty = "select   1;";
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n");
    string top = Path.Combine(dir, "top.sql");
    string nested = Directory.CreateDirectory(Path.Combine(dir, "one", "two")).FullName;
    string deep = Path.Combine(nested, "deep.SQL"), other = Path.Combine(nested, "notes.txt");
    foreach (string file in new[] { top, deep, other }) File.WriteAllText(file, dirty);

    Equal(2, Cli.Run(["format", "--recursive"], TextWriter.Null, TextWriter.Null));
    Equal(2, Cli.Run(["format", dir, "--recursiv"], TextWriter.Null, TextWriter.Null));
    Equal(dirty, File.ReadAllText(top));
    Equal(0, Cli.Run(["format", dir, "--no-recursive"], TextWriter.Null, Console.Error));
    Equal("SELECT 1;\n", File.ReadAllText(top));
    Equal(dirty, File.ReadAllText(deep));
    Equal(0, Cli.Run(["lint", "--no-recursive", dir], TextWriter.Null, Console.Error));
    foreach (string flag in new[] { "-r", "--recursive" })
    {
        File.WriteAllText(deep, dirty);
        Equal(1, Cli.Run(["lint", flag, dir], TextWriter.Null, Console.Error));
        Equal(0, Cli.Run(["format", flag, "--", dir], TextWriter.Null, Console.Error));
        Equal("SELECT 1;\n", File.ReadAllText(deep));
    }
    Equal(dirty, File.ReadAllText(other));
}));

Test("Malformed input stays intact and errors win over drift", () => InDirectory(dir =>
{
    var bad = Path.Combine(dir, "bad.sql");
    var good = Path.Combine(dir, "good.sql");
    File.WriteAllText(good, "select 1;");
    foreach (var invalid in new[] { "select N'oops", "select [name", "select /*a /*b*/", "select (1", "select 1)" })
    {
        File.WriteAllText(bad, invalid);
        Equal(2, Cli.Run(["format", bad], TextWriter.Null, TextWriter.Null));
        Equal(invalid, File.ReadAllText(bad));
        Equal(2, Cli.Run(["lint", bad, good], TextWriter.Null, TextWriter.Null));
    }
    File.WriteAllBytes(bad, [0xff, 0xfe, 0, 0, 0xff]);
    Equal(2, Cli.Run(["format", bad], TextWriter.Null, TextWriter.Null));
    Equal(2, Cli.Run(["lint", Path.Combine(dir, "missing.sql")], TextWriter.Null, TextWriter.Null));
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "[*.sql]\nsql_keyword_case=invalid");
    Equal(2, Cli.Run(["format", good], TextWriter.Null, TextWriter.Null));
    Equal("select 1;", File.ReadAllText(good));
}));

Test("Pooled output matches string output without per-call allocations", () =>
{
    string input = string.Concat(Enumerable.Repeat("select a.id from A a join B b on a.id=b.id;\n", 50));
    string expected = SqlFormatter.Format(input, style);
    for (int i = 0; i < 5; i++) Check();
    long before = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 10; i++) Check();
    Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);

    void Check()
    {
        using var change = SqlFormatter.Process(input, style, true);
        if (change.Difference < 0 || !change.Text.SequenceEqual(expected)) throw new Exception("Pooled output differs.");
        if (SqlFormatter.FirstDifference(expected, style) != -1) throw new Exception("Formatted input should be clean.");
    }
});

Test("Dirty prefix preserves later errors and pooled Unicode file round trips", () => InDirectory(dir =>
{
    string path = Path.Combine(dir, "large.sql");
    string input = string.Concat(Enumerable.Repeat("select N'雪🌿', [MiX];\n", 250));
    string expected = SqlFormatter.Format(input, style);
    foreach (var encoding in new Encoding[] { new UTF8Encoding(false, true), Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, new UTF32Encoding(true, true) })
    {
        File.WriteAllText(path, input, encoding);
        Equal(0, Cli.Run(["format", path], TextWriter.Null, Console.Error));
        byte[] expectedBytes = [.. encoding.Preamble, .. encoding.GetBytes(expected)];
        Equal(true, File.ReadAllBytes(path).AsSpan().SequenceEqual(expectedBytes));
    }
    File.WriteAllText(path, "select 1;\nselect " + new string('(', 200) + "1" + new string(')', 200));
    Equal(2, Cli.Run(["lint", path], TextWriter.Null, TextWriter.Null));
    File.WriteAllText(path, "select 1;\nselect 'unterminated");
    Equal(2, Cli.Run(["lint", path], TextWriter.Null, TextWriter.Null));
}));

Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

void Test(string name, Action action)
{
    try { action(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { failed++; Console.Error.WriteLine($"FAIL {name}\n{e}"); }
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected:\n<{expected}>\nActual:\n<{actual}>");
}

static void Contains(string fragment, string text)
{
    if (!text.Contains(fragment, StringComparison.Ordinal)) throw new Exception($"Missing <{fragment}> in\n{text}");
}

static void InDirectory(Action<string> action)
{
    var temp = Directory.CreateTempSubdirectory("sqlformat-tests-");
    try { action(temp.FullName); }
    finally { temp.Delete(recursive: true); }
}
