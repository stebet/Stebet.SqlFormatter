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

Test("Identifier boundaries across vector lanes and scalar tails", () =>
{
    foreach (var dialect in new[] { SqlDialect.TSql, SqlDialect.Standard })
    {
        for (int length = 1; length <= 33; length++)
        {
            string name = "Az_09"[..Math.Min(length, 5)].PadRight(length, 'x');
            CheckTokens(dialect, name);
            CheckTokens(dialect, name, ",", name + "é\u0301雪", "+", "more_text");
            if (dialect == SqlDialect.TSql)
                CheckTokens(dialect, name + "@#$_9", ".", name, "$(Schema)", ".", "TableName");
            else
                CheckTokens(dialect, ":" + name + "é", ",", name, "$", "suffix_name");
        }
    }
});

Test("Number boundaries across vector lanes and scalar tails", () =>
{
    for (int length = 1; length <= 33; length++)
    {
        string digits = new('9', length);
        string hex = "0x" + new string('f', length) + "Ac09";
        CheckTokens(SqlDialect.TSql, hex, "G", ",", digits, "+", hex);
        CheckTokens(SqlDialect.Standard, "." + digits, ",", digits + "." + digits + "e-" + digits, ";", digits);
        CheckTokens(SqlDialect.TSql, digits, "e", "+", "other_value");
    }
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

Test("T-SQL DECLARE assignments stay inline unless explicitly split", () =>
{
    const string sql = "declare @x int=1;";
    Equal("DECLARE @x INT = 1;\n", SqlFormatter.Format(sql, style));
    var split = Style.FromOptions(new Dictionary<string, string> { ["sql_tsql_declare_assignment_new_line"] = "true" });
    Equal("DECLARE @x INT\n  = 1;\n", SqlFormatter.Format(sql, split));
});

Test("Statement spacing separates declaration and assignment groups", () =>
{
    const string input = "declare @a int; declare @b int; set @a=1; set @b=2; select * from A; update B set x=@a;";
    const string expected = "DECLARE @a INT;\nDECLARE @b INT;\n\nSET @a = 1;\nSET @b = 2;\n\nSELECT *\n  FROM A;\n\nUPDATE B\n   SET x = @a;\n";
    var expanded = style with { DmlLength = 0 };
    Equal(expected, SqlFormatter.Format(input, expanded));
    Equal(-1, SqlFormatter.FirstDifference(expected, expanded));
    Equal(expected.Replace(";", ""), SqlFormatter.Format(input.Replace("; ", "\n").TrimEnd(';'), expanded));
    Equal("BEGIN\n  SELECT 1;\n\n  SELECT 2;\nEND;\n", SqlFormatter.Format("begin select 1; select 2; end;", style));
    Equal("SELECT 1;\n\n-- second\nSELECT 2;\n", SqlFormatter.Format("select 1;\n-- second\nselect 2;", style));
    var off = Style.FromOptions(new Dictionary<string, string> { ["sql_blank_line_between_statements"] = "false" });
    Equal("SELECT 1;\nSELECT 2;\n", SqlFormatter.Format("select 1; select 2;", off));
    Equal("DECLARE @a INT;\nSET @a = 1;\n\nSELECT @a;\n", SqlFormatter.Format("declare @a int; set @a=1; select @a;", off));
    Equal("SELECT 1;\nSELECT 2;\n", SqlFormatter.Format("select 1; select 2;", off with { Dialect = SqlDialect.Standard }));
});

Test("T-SQL variable groups and batch spacing", () => InDirectory(dir =>
{
    var path = Path.Combine(dir, "group.sql");
    var config = Path.Combine(dir, ".editorconfig");
    const string input = "set nocount on; declare @x int; set @x=1 -- assigned\nset @x=2; print @x;\ngo 2 -- replay\n\n\nselect 'GO';\ngo";
    const string expected = "SET NOCOUNT ON;\n\nDECLARE @x INT;\n\nSET @x = 1 -- assigned\nSET @x = 2;\n\nPRINT @x;\nGO 2 -- replay\n\nSELECT 'GO';\nGO";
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
    Equal("BEGIN\n  DECLARE @n INT\n\n  SET @n = 1\n\n  PRINT @n\nEND\n", SqlFormatter.Format("begin declare @n int set @n=1 print @n end", style));
    Equal("UPDATE t SET n = 1;\n\nSELECT n FROM t;\n", SqlFormatter.Format("update t set n=1; select n from t;", style));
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

Test("ORDER BY and GROUP BY align on the first keyword", () =>
{
    const string sql = "select top 5 [Name], [ListPrice] from [Production].[Product] order by [ListPrice] desc;";
    Equal("SELECT TOP 5 [Name], [ListPrice]\n  FROM [Production].[Product]\n ORDER BY [ListPrice] DESC;\n",
        SqlFormatter.Format(sql, style));
    var narrow = style with { DmlLength = 0, LineLength = 18 };
    const string grouped = "select a from t group by Alpha,Beta order by Alpha,Beta;";
    Equal("SELECT a\n  FROM t\n GROUP BY Alpha,\n          Beta\n ORDER BY Alpha,\n          Beta;\n",
        SqlFormatter.Format(grouped, narrow));
    Equal("SELECT a\nFROM t\nGROUP BY Alpha, Beta\nORDER BY Alpha, Beta;\n",
        SqlFormatter.Format(grouped, style with { DmlLength = 0, RightAlign = false }));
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

Test("Expanded CASE aligns to its opening keyword and expands the surrounding query", () =>
{
    const string input = "select case Status when 5 then 'Sent' else 'Open' end from Orders;";
    const string expected = "SELECT CASE Status\n         WHEN 5 THEN 'Sent'\n         ELSE 'Open'\n       END\n  FROM Orders;\n";
    var expanded = style with { CaseLength = 0 };
    Equal(expected, SqlFormatter.Format(input, expanded));
    Equal(-1, SqlFormatter.FirstDifference(expected, expanded));
    Equal("SELECT CASE Status WHEN 5 THEN 'Sent' ELSE 'Open' END FROM Orders;\n", SqlFormatter.Format(input, style));
    Equal("SELECT id, CASE x\n               WHEN 1 THEN 2\n           END AS n\n  FROM t;\n",
        SqlFormatter.Format("select id, case x when 1 then 2 end as n from t;", expanded with { IndentSize = 4 }));
});

Test("CASE, control blocks, semicolon-free statements", () =>
{
    var expanded = style with { CaseLength = 0, ControlFlowLength = 0, DmlLength = 0, RightAlign = false };
    var sql = SqlFormatter.Format("if 1=1 begin select case x when 1 then 'a' else 'b' end from t; print 'done'; end;\nselect 2\nselect 3", expanded);
    Contains("\nBEGIN\n  SELECT CASE x\n           WHEN 1 THEN 'a'\n           ELSE 'b'\n         END\n  FROM t;\n\n  PRINT 'done';\nEND;", sql);
    Contains("SELECT 2\n\nSELECT 3\n", sql);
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

Test("CLI version and command help", () =>
{
    var version = RunCli("--version");
    Equal(0, version.Status);
    Equal("", version.Error);
    Equal(true, version.Output.StartsWith("sqlformat ", StringComparison.Ordinal));
    var displayed = Version.Parse(version.Output["sqlformat ".Length..].Trim());
    Equal(typeof(Cli).Assembly.GetName().Version!.ToString(3), displayed.ToString(3));
    foreach (var command in new[] { "format", "lint" })
    {
        var help = RunCli(command, "--help");
        Equal(0, help.Status);
        Equal("", help.Error);
        Contains($"sqlformat {command} ", help.Output);
        Contains("--no-recursive", help.Output);
        Contains("--diff", help.Output);
        Equal(help.Output, RunCli(command, "-h").Output);
        Equal(2, RunCli(command).Status);
    }
    Contains("--version", RunCli("--help").Output);
    Contains("--check", RunCli("--help").Output);
});

Test("Shell completion scripts and help", () =>
{
    Contains("sqlformat completions", RunCli("--help").Output);
    Contains("powershell", RunCli("completions", "--help").Output);
    foreach (var (shell, registration) in new[] {
        ("powershell", "Register-ArgumentCompleter"), ("bash", "complete -o default"),
        ("zsh", "compdef"), ("fish", "complete -c sqlformat") })
    {
        var script = RunCli("completions", shell);
        Equal(0, script.Status);
        Equal("", script.Error);
        Contains(registration, script.Output);
        Contains("sqlformat __complete", script.Output);
        Equal(false, script.Output.Contains('\r'));
    }
    Equal(2, RunCli("completions").Status);
    Equal(2, RunCli("completions", "unknown").Status);
    Equal(2, RunCli("completions", "bash", "extra").Status);
});

Test("Completion follows the command and leaves path completion to the shell", () =>
{
    static string[] Suggest(params string[] words)
    {
        var result = RunCli(["__complete", .. words]);
        Equal(0, result.Status);
        Equal("", result.Error);
        return result.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
    }

    Equal("format lint config lsp completions --check --version --help -h", string.Join(' ', Suggest()));
    Equal("--stdio --help -h", string.Join(' ', Suggest("lsp")));
    Contains("sqlformat lsp", RunCli("lsp", "--help").Output);
    Equal("powershell bash zsh fish", string.Join(' ', Suggest("completions")));
    Equal("--help -h", string.Join(' ', Suggest("config")));
    Equal(true, Suggest("format", "with spaces.sql").Contains("--stdout"));
    Equal(true, Suggest("format").Contains("--check"));
    foreach (var command in new[] { "lint", "--check" })
    {
        var flags = Suggest(command);
        Equal(true, flags.Contains("--diff"));
        Equal(false, flags.Contains("--stdout"));
        Equal(false, flags.Contains("--check"));
    }
    Equal(false, Suggest("format", "--check").Contains("--stdout"));
    Equal(false, Suggest("format", "--diff").Contains("--stdout"));
    Equal(false, Suggest("format", "--stdout").Contains("--diff"));
    Equal(false, Suggest("lint", "-r").Contains("--no-recursive"));
    Equal(false, Suggest("lint", "-", "--stdin-filename=buffer.sql").Contains("--stdin-filename"));
    Equal(0, Suggest("format", "--stdin-filename").Length);
    Equal(0, Suggest("lint", "--", "path.sql").Length);
    Equal(0, Suggest("config", "file.sql").Length);
    Equal(0, Suggest("unknown").Length);
});

Test("Check aliases, summaries and fix suggestions preserve traversal and paths", () => InDirectory(dir =>
{
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n");
    var empty = RunCli("lint", dir);
    Equal(0, empty.Status);
    Equal("", empty.Output);
    Contains("No SQL files found", empty.Error);
    var file = Path.Combine(dir, "order details.sql");
    File.WriteAllText(file, "select 1;");
    File.WriteAllText(Path.Combine(dir, "clean.sql"), "SELECT 1;\n");
    foreach (string[] command in new string[][] { ["lint"], ["--check"], ["format", "--check"] })
    {
        var check = RunCli([.. command, "--no-recursive", "--", file]);
        Equal(1, check.Status);
        Equal($"{file}(1,1): SQL001 formatting differs{Environment.NewLine}", check.Output);
        Contains("Checked 1 file in ", check.Error);
        Contains("1 needs formatting", check.Error);
        Contains($"sqlformat format --no-recursive -- '{file}'", check.Error);
        Equal("select 1;", File.ReadAllText(file));
    }
    var formatted = RunCli("format", dir, file);
    Equal(0, formatted.Status);
    Equal(file + Environment.NewLine, formatted.Output);
    Contains("Checked 2 files in ", formatted.Error);
    Contains("1 formatted", formatted.Error);
    var clean = RunCli("--check", dir);
    Equal(0, clean.Status);
    Equal("", clean.Output);
    Contains("0 need formatting", clean.Error);
    Equal(false, clean.Error.Contains("sqlformat format"));
    File.WriteAllText(file, "select 1;");
    var mixed = RunCli("--check", file, Path.Combine(dir, "missing.sql"));
    Equal(2, mixed.Status);
    Contains("1 needs formatting, 1 error", mixed.Error);
    Equal(false, mixed.Error.Contains("sqlformat format"));
}));

Test("Stdin and stdout only emit formatted SQL and never modify the source", () => InDirectory(dir =>
{
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n[*.sql]\nend_of_line=lf\n[order details.sql]\nsql_keyword_case=lower\n");
    string file = Path.Combine(dir, "order details.sql");
    const string dirty = "SELECT  N'雪🌿';";
    const string expected = "select N'雪🌿';\n";
    Equal((0, expected, ""), Pipe("\uFEFF" + dirty, "format", "-", "--stdin-filename", file));
    Equal(false, File.Exists(file));
    File.WriteAllText(file, dirty, Encoding.Unicode);
    var bytes = File.ReadAllBytes(file);
    Equal((0, expected, ""), RunCli("format", "--stdout", file));
    Equal((0, expected, ""), Pipe(expected, "format", $"--stdin-filename={file}", "-"));
    Equal((0, "select 2;\n", ""), Pipe("Select  2;", "format", "-", "--stdin-filename", file));
    Equal((0, "", ""), Pipe("", "format", "-"));
    Equal(true, bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)));
    File.WriteAllText(file, expected);
    Equal((0, expected, ""), RunCli("format", file, "--stdout"));
}));

Test("Stdin diagnostics and diffs use the supplied path", () => InDirectory(dir =>
{
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n");
    string file = Path.Combine(dir, "query.sql");
    var lint = Pipe("select 1;", "lint", "--stdin-filename", file, "-");
    Equal(1, lint.Status);
    Contains($"{file}(1,1): SQL001", lint.Output);
    Equal(false, lint.Error.Contains("sqlformat format"));
    Equal(0, Pipe("SELECT 1;\n", "--check", "--stdin-filename", file, "-").Status);
    var diff = Pipe("select 1;\n", "format", "--diff", "--stdin-filename", file, "-");
    Equal(1, diff.Status);
    Contains("query.sql\n@@ -1 +1 @@\n-select 1;\n+SELECT 1;\n", diff.Output);
    var bad = Pipe("select 'broken", "format", "-", "--stdin-filename", file);
    Equal(2, bad.Status);
    Equal("", bad.Output);
    Contains($"{file}(1,", bad.Error);
    Equal(2, Pipe("select\0", "format", "-").Status);
    Equal(false, File.Exists(file));
}));

Test("Invalid pipe and config combinations fail before processing", () => InDirectory(dir =>
{
    string file = Path.Combine(dir, "test.sql");
    File.WriteAllText(file, "select 1;");
    foreach (string[] command in new string[][]
    {
        ["format", file, "-"], ["format", "-", "-"], ["format", "--stdout", dir],
        ["format", "--stdout", file, file], ["format", "--stdout", "--diff", file],
        ["lint", "--stdout", file], ["format", "--stdin-filename", file, file],
        ["format", "-", "--stdin-filename"], ["format", "--stdin-filename=", "-"],
        ["config", file, file], ["config", dir], ["config", "--diff", file]
    })
    {
        var result = Pipe("select 2;", command);
        Equal(2, result.Status);
        Equal("", result.Output);
    }
    Equal("select 1;", File.ReadAllText(file));
}));

Test("Config shows effective values, sources, defaults, unset and derived options for unsaved files", () => InDirectory(dir =>
{
    var sub = Directory.CreateDirectory(Path.Combine(dir, "sub")).FullName;
    string root = Path.Combine(dir, ".editorconfig"), local = Path.Combine(sub, ".editorconfig");
    File.WriteAllText(root, "root=true\n[*.sql]\nsql_dialect=standard\nsql_keyword_case=lower\nsql_type_case=lower\nindent_size=4\n");
    File.WriteAllText(local, "[*.sql]\nsql_type_case=unset\nmax_line_length=off\n[test.sql]\nsql_keyword_case=preserve\n");
    var path = Path.Combine(sub, "test.sql");
    var info = RunCli("config", path);
    Equal(0, info.Status);
    Equal("", info.Error);
    Equal(false, File.Exists(path));
    var lines = info.Output.Split('\n');
    void CheckRow(string name, string value, string source)
    {
        var row = lines.Single(l => l.StartsWith(name + " ", StringComparison.Ordinal));
        Equal(value, row.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
        Contains(source, row);
    }
    CheckRow("sql_dialect", "standard", $"{root}(3)");
    CheckRow("sql_keyword_case", "preserve", $"{local}(5)");
    CheckRow("sql_type_case", "upper", $"unset at {local}(2)");
    CheckRow("sql_blank_line_between_statements", "true", "(default)");
    CheckRow("sql_tsql_declare_assignment_new_line", "false", "(default) (inactive for standard SQL)");
    CheckRow("sql_tsql_batch_separator_case", "preserve", "from sql_keyword_case (inactive for standard SQL)");
    CheckRow("indent_size", "4", $"{root}(6)");
    CheckRow("tab_width", "4", "from indent_size");
    CheckRow("end_of_line", "auto", "(default)");
    CheckRow("max_line_length", "off", $"{local}(3)");
    File.WriteAllText(local, "[*.sql]\nsql_dialect=invalid");
    var invalid = RunCli("config", path);
    Equal(2, invalid.Status);
    Equal("", invalid.Output);
    Contains($"{local}(2): Invalid sql_dialect", invalid.Error);
}));

Test("Diff previews the same changes as format without writing files", () => InDirectory(dir =>
{
    File.WriteAllText(Path.Combine(dir, ".editorconfig"), "root=true\n[*.sql]\nsql_keyword_case=lower\n");
    string file = Path.Combine(dir, "order details.sql");
    string clean = Path.Combine(dir, "clean.sql");
    File.WriteAllText(file, "SELECT  1;", Encoding.Unicode);
    File.WriteAllText(clean, "select 2;\n");
    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-2));
    var stamp = File.GetLastWriteTimeUtc(file);
    var bytes = File.ReadAllBytes(file);
    var name = Path.GetRelativePath(Environment.CurrentDirectory, file).Replace(Path.DirectorySeparatorChar, '/');
    string expected = $"--- a/{name}\n+++ b/{name}\n@@ -1 +1 @@\n-SELECT  1;\n\\ No newline at end of file\n+select 1;\n";
    foreach (string[] command in new string[][] { ["format"], ["lint"], ["--check"], ["format", "--check"] })
    {
        var preview = RunCli([.. command, "--diff", "--no-recursive", "--", dir, file]);
        Equal(1, preview.Status);
        Equal(expected, preview.Output);
        Contains("Checked 2 files", preview.Error);
        Contains("sqlformat format --no-recursive -- ", preview.Error);
        Equal(stamp, File.GetLastWriteTimeUtc(file));
        Equal(true, bytes.AsSpan().SequenceEqual(File.ReadAllBytes(file)));
    }
    var bad = Path.Combine(dir, "bad.sql");
    File.WriteAllText(bad, "select 'unclosed");
    var mixed = RunCli("format", "--diff", dir);
    Equal(2, mixed.Status);
    Equal(expected, mixed.Output);
    Contains("bad.sql(", mixed.Error);
    Equal("select 'unclosed", File.ReadAllText(bad));
    Equal(0, RunCli("format", file).Status);
    Equal("select 1;\n", File.ReadAllText(file));
    var unchanged = RunCli("format", file, "--diff");
    Equal(0, unchanged.Status);
    Equal("", unchanged.Output);
}));

Test("Unified diff splits distant edits and merges touching context", () =>
{
    string original = string.Concat(Enumerable.Range(1, 15).Select(i => $"{i}\n"));
    var after = original.Replace("2\n3\n", "two\nextra\n3\n").Replace("11\n12\n", "12\n");
    Equal("@@ -1,5 +1,6 @@\n 1\n-2\n+two\n+extra\n 3\n 4\n 5\n" +
        "@@ -8,7 +9,6 @@\n 8\n 9\n 10\n-11\n 12\n 13\n 14\n", DiffBody(original, after));
    Equal("@@ -1,8 +1,8 @@\n-a\n+A\n 1\n 2\n 3\n 4\n 5\n 6\n-b\n+B\n",
        DiffBody("a\n1\n2\n3\n4\n5\n6\nb\n", "A\n1\n2\n3\n4\n5\n6\nB\n"));
});

Test("Unified diff handles empty sides, line endings and extensive rewrites", () =>
{
    Equal("@@ -0,0 +1 @@\n+one\n", DiffBody("", "one\n"));
    Equal("@@ -1 +0,0 @@\n-one\n", DiffBody("one\n", ""));
    Equal("@@ -1 +1 @@\n-one\r\n+one\n", DiffBody("one\r\n", "one\n"));
    Equal("@@ -1 +1 @@\n-one\n+one\n\\ No newline at end of file\n", DiffBody("one\n", "one"));
    string many = string.Concat(Enumerable.Repeat("old\n", 600));
    Equal("@@ -1,600 +1,600 @@\n" + many.Replace("old", "-old") + many.Replace("old", "+new"),
        DiffBody(many, many.Replace("old", "new")));
});

Test("Configuration diagnostics identify the winning section and accepted values", () => InDirectory(dir =>
{
    var sub = Directory.CreateDirectory(Path.Combine(dir, "sub")).FullName;
    var file = Path.Combine(sub, "test.sql");
    File.WriteAllText(file, "select 1;");
    var config = Path.Combine(dir, ".editorconfig");
    File.WriteAllText(config, "root=true\n[*.sql]\nsql_keyword_case=lower\n[sub/*.sql]\nsql_keyword_case=uppercase\n[other.sql]\nsql_keyword_case=typo");
    var invalid = RunCli("--check", file);
    Equal(2, invalid.Status);
    Contains($"{config}(5): Invalid sql_keyword_case value 'uppercase'. Expected 'upper', 'lower' or 'preserve'.", invalid.Error);
    Equal(false, invalid.Error.Contains("No SQL files found"));
    var local = Path.Combine(sub, ".editorconfig");
    foreach (var (key, expected) in new[]
    {
        ("sql_dialect", "'standard' or 'tsql'"), ("indent_size", "1 to 256 or 'tab'"),
        ("max_line_length", "or 'off'"), ("end_of_line", "'lf', 'crlf' or 'cr'"),
        ("insert_final_newline", "'true' or 'false'"), ("sql_case_collapse_length", "an integer from 0")
    })
    {
        File.WriteAllText(local, $"[*.sql]\nsql_keyword_case=unset\n{key}=typo");
        var result = RunCli("format", file);
        Equal(2, result.Status);
        Contains($"{local}(3): Invalid {key}", result.Error);
        Contains(expected, result.Error);
        Equal("select 1;", File.ReadAllText(file));
    }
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

static void CheckTokens(SqlDialect dialect, params string[] expected)
{
    string sql = string.Concat(expected);
    Span<Token> storage = stackalloc Token[expected.Length];
    var tokens = new TokenBuffer(storage, sql.Length);
    try
    {
        Lexer.Scan(sql, dialect, ref tokens);
        Equal(expected.Length, tokens.Count);
        for (int i = 0; i < expected.Length; i++)
            Equal(expected[i], sql.Substring(tokens[i].Start, tokens[i].Length));
    }
    finally { tokens.Dispose(); }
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

static string DiffBody(string before, string after)
{
    var output = new StringWriter();
    UnifiedDiff.Write(output, "example.sql", before, after);
    const string header = "--- a/example.sql\n+++ b/example.sql\n";
    string diff = output.ToString();
    Equal(true, diff.StartsWith(header, StringComparison.Ordinal));
    return diff[header.Length..];
}

static (int Status, string Output, string Error) RunCli(params string[] args)
    => Pipe("", args);

static (int Status, string Output, string Error) Pipe(string input, params string[] args)
{
    var stdout = new StringWriter();
    var stderr = new StringWriter();
    return (Cli.Run(args, stdout, stderr, new StringReader(input)), stdout.ToString(), stderr.ToString());
}

static void InDirectory(Action<string> action)
{
    var temp = Directory.CreateTempSubdirectory("sqlformat-tests-");
    try { action(temp.FullName); }
    finally { temp.Delete(recursive: true); }
}
