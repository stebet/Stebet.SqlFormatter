namespace Stebet.SqlFormat;

internal static class SqlFormatter
{
    public static string Format(string sql, Style style)
    {
        using var result = Process(sql, style, true);
        return result.Difference < 0 ? sql : result.Text.ToString();
    }

    public static int FirstDifference(ReadOnlySpan<char> sql, Style style)
    {
        using var result = Process(sql, style, false);
        return result.Difference;
    }

    public static Output Process(ReadOnlySpan<char> sql, Style style, bool materialize)
    {
        Span<Token> initial = stackalloc Token[Math.Min(64, sql.Length)];
        var buffer = new TokenBuffer(initial, sql.Length);
        var renderer = new Renderer(sql, style, materialize);
        try
        {
            var (prepareLayout, hasLineComments) = Lexer.Scan(sql, style.Dialect, ref buffer);
            return renderer.Render(buffer.Items, prepareLayout, hasLineComments);
        }
        catch { renderer.Dispose(); throw; }
        finally { buffer.Dispose(); }
    }
}

internal enum Layout { Statement, Expression, Columns, Constraint, Case }

internal ref struct Renderer(ReadOnlySpan<char> source, Style style, bool materialize)
{
    private readonly ReadOnlySpan<char> sql = source;
    private readonly Lexer.Lexicon vocabulary = Lexer.For(style.Dialect);
    private Output output = new(source, materialize, style);
    private bool stopAtDifference = !materialize;
    private bool analyzeJoins;
    private bool hasLineComments;

    public Output Render(scoped Span<Token> tokens, bool prepareLayout, bool lineComments)
    {
        hasLineComments = lineComments;
        if (prepareLayout) PrepareLayout(tokens);
        Statements(tokens, 0, tokens.Length, 0, 0);
        output.Finish();
        return output;
    }

    private void PrepareLayout(scoped Span<Token> tokens)
    {
        int activeBlock = -1, blocks = 0, parentheses = 0;
        bool hasJoins = false;
        for (int i = 0; i < tokens.Length; i++)
        {
            // These grammar words can also be case-sensitive, unquoted object names.
            if (style.Dialect == SqlDialect.TSql && tokens[i].Word is Word.Contextual or Word.Apply or Word.Partition or Word.Using or Word.Output or Word.Offset or Word.Throw)
            {
                tokens[i].Word = ContextualWord(tokens, i);
                if (i + 1 < tokens.Length && tokens[i + 1].Kind == Kind.Open)
                    tokens[i + 1].SpaceBefore = Lexer.Space(tokens[i], tokens[i + 1]);
            }
            hasJoins |= tokens[i].Word is Word.Join or Word.Apply;
            if (tokens[i].Word == Word.Case || tokens[i].Word == Word.Begin && OpensBlock(tokens, i))
            {
                tokens[i].Pair = activeBlock;
                activeBlock = i;
                blocks++;
            }
            else if (tokens[i].Word == Word.End && activeBlock >= 0)
            {
                int parent = tokens[activeBlock].Pair;
                tokens[activeBlock].Pair = i;
                activeBlock = parent;
                blocks--;
            }
            else if (tokens[i].Kind == Kind.Batch) { activeBlock = -1; blocks = 0; }
            if (tokens[i].Kind == Kind.Open) parentheses++;
            else if (tokens[i].Kind == Kind.Close) parentheses--;
            // At the recursion limit, run the full renderer so a later depth error
            // still takes priority over any earlier style difference.
            if (parentheses + blocks > 192) stopAtDifference = false;
        }
        analyzeJoins = hasJoins && (style.ScopedJoins || style.JoinedColumnFirst);
    }

    private Word ContextualWord(scoped ReadOnlySpan<Token> tokens, int i)
    {
        Token previous = i > 0 ? tokens[i - 1] : default;
        Token next = i + 1 < tokens.Length ? tokens[i + 1] : default;
        var word = tokens[i].Word;
        bool grammar = word switch
        {
            Word.Apply => previous.Word is Word.Cross or Word.Outer,
            Word.Partition => next.Word == Word.By,
            Word.Output => next.Length > 0 && (Text(next).Equals("inserted", StringComparison.OrdinalIgnoreCase) || Text(next).Equals("deleted", StringComparison.OrdinalIgnoreCase)),
            Word.Offset => next.Kind == Kind.Number || next.Length > 0 && Text(next)[0] == '@',
            Word.Using => previous.Word is not (Word.Select or Word.From or Word.As) && previous.Kind == Kind.Word && next.Kind is Kind.Word or Kind.Open,
            Word.Throw => (i == 0 || previous.Kind is Kind.Semi or Kind.Batch || previous.Word is Word.Begin or Word.Else
                || i >= 2 && tokens[i - 2].Word == Word.Begin && IsTryCatch(previous))
                && (next.Kind is Kind.Semi or Kind.Number || next.Length > 0 && Text(next)[0] == '@'),
            _ => previous.Word is Word.Begin or Word.End && IsTryCatch(tokens[i]) || previous.Word == Word.Set || next.Word == Word.Group
        };
        return grammar ? word : Word.None;
    }

    private bool OpensBlock(scoped ReadOnlySpan<Token> tokens, int i)
    {
        if (i + 1 == tokens.Length) return false;
        var next = Text(tokens[i + 1]);
        return !(next.Equals("tran", StringComparison.OrdinalIgnoreCase) || next.Equals("transaction", StringComparison.OrdinalIgnoreCase)
            || next.Equals("distributed", StringComparison.OrdinalIgnoreCase) || next.Equals("dialog", StringComparison.OrdinalIgnoreCase)
            || next.Equals("conversation", StringComparison.OrdinalIgnoreCase));
    }

    private void Statements(scoped Span<Token> tokens, int start, int limitIndex, int indent, int depth)
    {
        bool tsql = style.Dialect == SqlDialect.TSql;
        bool afterBatch = false, afterStatement = false;
        Word previousGroup = Word.None;
        while (start < limitIndex)
        {
            if (stopAtDifference && output.Difference >= 0) return;
            var (end, body) = StatementRange(tokens, start, limitIndex);
            var first = tokens[start];
            Word group = tsql && IsVariableStatement(tokens, start, end) ? first.Word : Word.None;
            bool separator = first.Kind is Kind.Batch or Kind.Directive;
            bool continuation = first.Word == Word.Else || tsql && first.Word == Word.Begin && start + 1 < end
                && Text(tokens[start + 1]).Equals("catch", StringComparison.OrdinalIgnoreCase);
            bool blankLine = previousGroup != Word.None && group == Word.None
                ? style.BlankLineAfterVariableGroup
                : style.BlankLineBetweenStatements && !separator && (group == Word.None || group != previousGroup);
            if (afterBatch || afterStatement && !continuation && blankLine)
                output.Line(0);
            afterBatch = first.Kind == Kind.Batch && style.BlankLineAfterGo;
            previousGroup = group;
            // Keep standalone comments with the statement they introduce.
            afterStatement = !separator && !(end == start + 1 && first.Kind is Kind.LineComment or Kind.BlockComment);
            if (depth == 0 && analyzeJoins) JoinLayout.Analyze(sql, tokens, start, end, style);
            var range = tokens[start..end];
            var head = Head(range);
            int limit = head is Word.Create or Word.Alter or Word.Drop ? style.DdlLength
                : head is Word.Begin or Word.If or Word.While or Word.Declare ? style.ControlFlowLength : style.DmlLength;
            bool expanded = Width(range) >= limit || Width(range) > style.LineLength || head == Word.With
                || HasExpandedCase(tokens, start, end);
            if (body > start && (tokens[body].Word != Word.Begin || head == Word.While))
            {
                Region(tokens, start, body, indent, depth, Layout.Statement, expanded, true);
                int bodyIndent = tokens[body].Word == Word.Begin ? indent : indent + style.IndentSize;
                Region(tokens, body, end, bodyIndent, depth, Layout.Statement,
                    Width(tokens[body..end]) >= Math.Min(style.DmlLength, style.LineLength) || HasExpandedCase(tokens, body, end), true);
            }
            else Region(tokens, start, end, indent, depth, Layout.Statement, expanded, true);
            start = end;
        }
    }

    private bool IsVariableStatement(scoped ReadOnlySpan<Token> tokens, int start, int end)
    {
        if (tokens[start].Word == Word.Declare) return true;
        if (tokens[start].Word != Word.Set) return false;
        int i = start + 1;
        while (i < end && tokens[i].Kind is Kind.LineComment or Kind.BlockComment) i++;
        return i < end && tokens[i].Kind == Kind.Word && sql[tokens[i].Start] == '@';
    }

    private (int End, int Body) StatementRange(scoped ReadOnlySpan<Token> tokens, int start, int limit)
    {
        var first = tokens[start];
        if (first.Kind is Kind.Batch or Kind.Directive || first.Kind is Kind.LineComment or Kind.BlockComment
            && (start + 1 == limit || tokens[start + 1].LineBefore)) return (start + 1, -1);

        bool tsql = style.Dialect == SqlDialect.TSql;
        bool variable = tsql && IsVariableStatement(tokens, start, limit);
        bool control = first.Word is Word.If or Word.While or Word.Else;
        int body = -1, end = start;
        while (end < limit && tokens[end].Kind is not (Kind.Batch or Kind.Directive))
        {
            var word = tokens[end].Word;
            if (tsql && end > start)
            {
                if (variable && tokens[end].Kind is Kind.LineComment or Kind.BlockComment && tokens[end].LineBefore)
                {
                    int next = end + 1;
                    while (next < limit && tokens[next].Kind is Kind.LineComment or Kind.BlockComment) next++;
                    if (next == limit || tokens[next].Kind is Kind.Batch or Kind.Directive ||
                        StartsStatement(tokens, start, next, end - 1, variable)) break;
                    end = next;
                    continue;
                }
                // UPDATE(column) is a trigger predicate. UPDATE table is a statement.
                bool triggerPredicate = control && body < 0 && word == Word.Update && end + 1 < limit && tokens[end + 1].Kind == Kind.Open;
                if (control && body < 0 && !triggerPredicate && StartsControlBody(tokens[end]))
                    body = end;
                else if (!triggerPredicate && StartsStatement(tokens, body >= 0 ? body : start, end, end - 1, variable)) break;
            }
            int groupEnd = SkipGroup(tokens, end, limit);
            if (tsql && word == Word.Begin && groupEnd > end)
            {
                // Close the range at END even when comments or another statement follow.
                bool labeled = IsTryCatch(tokens[end + 1]);
                end = groupEnd + 1;
                if (labeled && end < limit && IsTryCatch(tokens[end])) end++;
                if (end < limit && tokens[end].Kind == Kind.Semi) end++;
                break;
            }
            end = groupEnd + 1;
            if (tokens[groupEnd].Kind == Kind.Semi) break;
        }
        if (end < limit && tokens[end].Kind == Kind.LineComment && !tokens[end].LineBefore) end++;
        return (end, body);
    }

    private bool StartsControlBody(Token token) => token.Word switch
    {
        Word.Set or Word.Select or Word.Insert or Word.Update or Word.Delete or Word.Merge or Word.Exec or Word.Execute
            or Word.Declare or Word.Print or Word.Return or Word.Throw or Word.Begin => true,
        Word.Keyword => vocabulary.Cased(token.Spelling, LetterCase.Upper) is "BREAK" or "CONTINUE" or "GOTO" or "RAISERROR" or "WAITFOR",
        _ => false
    };

    private bool StartsStatement(scoped ReadOnlySpan<Token> tokens, int start, int i, int previous, bool variable)
    {
        var t = tokens[i];
        while (variable && previous > start && tokens[previous].Kind is Kind.LineComment or Kind.BlockComment) previous--;
        var prev = tokens[previous];
        if (prev.Kind == Kind.Dot) return false;
        if (t.Word is Word.While or Word.Else or Word.Return) return true;
        if (t.Word == Word.If)
            return prev.Word != Word.Else && !(i >= 2 && tokens[i - 2].Word == Word.Drop && i + 1 < tokens.Length && tokens[i + 1].Word == Word.Exists);
        if (variable && t.Word is Word.Select or Word.Update && Text(prev).Equals("for", StringComparison.OrdinalIgnoreCase))
            return false; // DECLARE cursor or SET @cursor = CURSOR FOR SELECT ... FOR UPDATE.
        if (variable && prev.Word is not (Word.Union or Word.All or Word.Except or Word.Intersect) && StartsControlBody(t)) return true;
        if (!t.LineBefore || prev.Kind is Kind.LineComment or Kind.BlockComment) return false;
        if (t.Word is Word.Declare or Word.Print or Word.Throw or Word.Exec or Word.Execute or Word.Use) return true;
        if (t.Word is not (Word.Select or Word.Insert or Word.Update or Word.Delete or Word.Set or Word.Create or Word.Alter or Word.Drop)) return false;
        var head = tokens[start].Word;
        if (head == Word.With || head == Word.Merge || t.Word == Word.Set && head == Word.Update) return false;
        if (head == Word.Declare && t.Word == Word.Select && Text(prev).Equals("for", StringComparison.OrdinalIgnoreCase)) return false;
        if (prev.Word is Word.Union or Word.All or Word.Intersect or Word.Except or Word.As or Word.Else or Word.Begin
            || t.Word == Word.Select && head == Word.Insert) return false;
        return true;
    }

    private static Word Head(ReadOnlySpan<Token> range)
    {
        foreach (var t in range)
            if (t.Kind is not (Kind.LineComment or Kind.BlockComment)) return t.Word;
        return Word.None;
    }

    private static int Width(ReadOnlySpan<Token> range) =>
        range.IsEmpty ? 0 : range[^1].FlatEnd - range[0].FlatEnd + range[0].Length;

    private readonly int Clause(scoped ReadOnlySpan<Token> tokens, int i, int start, int end)
    {
        var t = tokens[i];
        if (i > start && tokens[i - 1].Kind == Kind.Dot) return 0;
        return t.Word switch
        {
            Word.Using when style.Dialect == SqlDialect.Standard && tokens[start].Word != Word.Merge => 0,
            Word.Group or Word.Order when i + 1 < end && tokens[i + 1].Word == Word.By => t.Length,
            Word.Select or Word.From or Word.Where or Word.Having or Word.Union or Word.Except or Word.Intersect
                or Word.Insert or Word.Update or Word.Delete or Word.Values or Word.Set or Word.Output
                or Word.Offset or Word.Fetch or Word.Option or Word.Using or Word.Merge or Word.Window => t.Length,
            _ => 0
        };
    }

    private static int SkipGroup(ReadOnlySpan<Token> tokens, int i, int end) =>
        (tokens[i].Kind == Kind.Open || tokens[i].Word is Word.Case or Word.Begin) && tokens[i].Pair > i && tokens[i].Pair < end ? tokens[i].Pair : i;

    private bool HasExpandedCase(scoped ReadOnlySpan<Token> tokens, int start, int end)
    {
        if (Width(tokens[start..end]) < style.CaseLength) return false;
        for (int i = start; i < end; i++)
            if (tokens[i].Word == Word.Case && tokens[i].Pair > i && tokens[i].Pair < end
                && Width(tokens[i..(tokens[i].Pair + 1)]) >= style.CaseLength) return true;
        return false;
    }

    private static bool JoinStart(ReadOnlySpan<Token> tokens, int i, int start, int end)
    {
        if (i > start && tokens[i - 1].Word is Word.Inner or Word.Left or Word.Right or Word.Full or Word.Cross or Word.Outer or Word.Natural) return false;
        return tokens[i].Word is Word.Join or Word.Natural || (i + 1 < end && tokens[i].Word is Word.Left or Word.Right or Word.Inner or Word.Full or Word.Cross or Word.Outer
            && tokens[i + 1].Word is Word.Outer or Word.Join or Word.Apply);
    }

    private void Region(scoped Span<Token> tokens, int start, int end, int indent, int depth, Layout layout, bool expanded, bool newLine)
    {
        if (start >= end) return;
        if (depth > 192) throw new SqlException("SQL nesting exceeds 192 levels.", tokens[start].Start);
        bool statement = layout == Layout.Statement;
        if (statement && !expanded && analyzeJoins && style.ScopedJoins) expanded = HasScopedJoin(tokens, start, end);
        bool measureClauses = expanded || statement && hasLineComments;
        bool cte = statement && Head(tokens[start..end]) == Word.With;
        bool declaration = style.Dialect == SqlDialect.TSql && style.DeclareAssignmentNewLine && statement && Head(tokens[start..end]) == Word.Declare;
        if (!expanded && !cte && !declaration && layout is Layout.Statement or Layout.Expression or Layout.Columns
            && CanWriteFlat(tokens[start..end]))
        {
            if (newLine) output.Line(indent);
            for (int i = start; i < end; i++)
            {
                if (i > start && tokens[i].SpaceBefore) output.Inline(" ");
                Emit(tokens, i, tokens[i].Word == Word.DataType && IsTypePosition(tokens, start, i, layout));
                if (stopAtDifference && output.Difference >= 0) return;
            }
            return;
        }
        int rail = 0, columnWidth = 0, typeWidth = 0, relationIndent = indent;
        if (expanded && statement && style.RightAlign)
            for (int j = start; j < end; j = SkipGroup(tokens, j, end) + 1)
                rail = Math.Max(rail, Clause(tokens, j, start, end));
        if (expanded && layout == Layout.Columns)
            for (int j = start; j + 1 < end; j = SkipGroup(tokens, j, end) + 1)
                if ((j == start || tokens[j - 1].Kind == Kind.Comma) && IsColumn(tokens[j]))
                {
                    columnWidth = Math.Max(columnWidth, tokens[j].Length);
                    int lastType = j + 2 < end && tokens[j + 2].Kind == Kind.Open ? tokens[j + 2].Pair : j + 1;
                    typeWidth = Math.Max(typeWidth, Width(tokens[(j + 1)..(lastType + 1)]));
                }

        int clauseStart = start, clauseEnd = start, continuation = indent, constraintIndex = -1, constraintPad = 0, commentColumn = 0;
        bool longClause = false, between = false, cteNames = cte;
        for (int i = start; i < end; i++)
        {
            if (stopAtDifference && output.Difference >= 0) return;
            Token t = tokens[i], prev = i > start ? tokens[i - 1] : default;
            if (expanded && layout == Layout.Columns && (i == start || prev.Kind == Kind.Comma) && IsColumn(t) && i + 1 < end)
            {
                int lastType = i + 2 < end && tokens[i + 2].Kind == Kind.Open ? tokens[i + 2].Pair : i + 1;
                constraintIndex = lastType + 1;
                constraintPad = typeWidth - Width(tokens[(i + 1)..constraintIndex]) + 1;
            }
            int clause = statement && measureClauses ? Clause(tokens, i, start, end) : 0;
            if (measureClauses && i >= clauseEnd)
            {
                clauseStart = i;
                clauseEnd = SkipGroup(tokens, i, end) + 1;
                bool inlineComments = false;
                while (clauseEnd < end && (!statement || Clause(tokens, clauseEnd, start, end) == 0))
                {
                    inlineComments |= tokens[clauseEnd].Kind == Kind.LineComment && !tokens[clauseEnd].LineBefore;
                    clauseEnd = SkipGroup(tokens, clauseEnd, end) + 1;
                }
                // BY follows the alignment column, but wrapped items start after it.
                int suffix = clause > 0 && t.Word is Word.Group or Word.Order ? " BY".Length : 0;
                continuation = indent + (rail > 0 ? rail + suffix + 1 : style.IndentSize);
                longClause = (long)indent + Math.Max(0, rail - clause) + Width(tokens[i..clauseEnd]) > style.LineLength;
                commentColumn = 0;
                if (inlineComments && statement && t.Word is Word.Select or Word.Group or Word.Order or Word.Set)
                {
                    continuation = indent + Math.Max(rail, clause) + suffix + 1;
                    commentColumn = TrailingCommentColumn(tokens, i, clauseEnd, continuation, indent + Math.Max(0, rail - clause), expanded && longClause);
                }
            }
            bool join = expanded && statement && (style.ScopedJoins ? t.JoinDepth > 0 : JoinStart(tokens, i, start, end));
            bool line = i == start && newLine;
            int margin = indent;
            if (expanded && clause > 0)
            {
                line = true;
                margin += Math.Max(0, rail - clause);
                if (i > start) cteNames = false;
            }
            else if (expanded && join)
            {
                line = true;
                margin += style.ScopedJoins && t.JoinDepth > 0
                    ? Math.Max(0, rail - "FROM".Length) + style.IndentSize * t.JoinDepth : style.IndentSize;
            }
            else if (cteNames && i > start && (prev.Word == Word.With && t.Word != Word.Recursive || prev.Word == Word.Recursive || prev.Kind == Kind.Comma || prev.Word == Word.As && t.Kind == Kind.Open))
            { line = true; margin += style.IndentSize; }
            else if (i > start && prev.Kind == Kind.Comma && (layout == Layout.Constraint || expanded && (layout == Layout.Columns || longClause)))
            { line = true; margin = statement ? continuation : indent; }
            else if (expanded && longClause && t.Word is Word.And or Word.Or && !between)
            { line = true; margin = continuation; }
            else if (layout == Layout.Case && i != start && t.Word is Word.Else or Word.When)
            { line = true; margin += style.IndentSize; }
            else if (layout == Layout.Case && t.Word == Word.End) line = true;
            else if (declaration && t.Kind == Kind.Operator && Text(t) is "=")
            { line = true; margin += style.IndentSize; }
            else if (expanded && i > start && t.Word is Word.Begin or Word.End)
                line = true;
            if (i > start && (prev.Kind == Kind.LineComment || t.LineBefore && (t.Kind is Kind.LineComment or Kind.BlockComment || prev.Kind == Kind.BlockComment))) line = true;
            // Standard SQL allows adjacent string segments separated by a newline.
            if (style.Dialect == SqlDialect.Standard && i > start && t.LineBefore && t.Kind == Kind.Literal && prev.Kind == Kind.Literal) line = true;
            if (commentColumn > 0 && i >= start + 2 && prev.Kind == Kind.LineComment && tokens[i - 2].Kind == Kind.Comma)
                margin = continuation;
            if (t.Kind == Kind.LineComment && i > start && !t.LineBefore) line = false;
            if (t.Kind is Kind.Batch or Kind.Directive || i > start && prev.Kind is Kind.Batch or Kind.Directive)
            { line = true; margin = indent; }

            bool tableBody = statement && t.Kind == Kind.Open && IsTableBody(tokens, start, i);
            if (t.Word == Word.From || join) relationIndent = margin;
            bool expandedTable = tableBody && expanded;
            if (expandedTable) { line = true; margin = indent; }
            if (line) output.Line(margin);
            else if (i > start && t.SpaceBefore)
            {
                int padding = layout == Layout.Columns && (i == start + 1 || i >= start + 2 && tokens[i - 2].Kind == Kind.Comma) && IsColumn(prev)
                    ? columnWidth - prev.Length + 1 : i == constraintIndex ? constraintPad : 1;
                if (t.Kind == Kind.LineComment && commentColumn > 0) padding = commentColumn - output.Column;
                output.Pad(Math.Max(1, padding));
            }

            if (t.Word == Word.Case && t.Pair > i && t.Pair < end)
            {
                int close = t.Pair;
                int caseColumn = output.Column;
                Emit(tokens, i);
                bool multiline = Width(tokens[i..(close + 1)]) >= style.CaseLength;
                output.Write(" ");
                Region(tokens, i + 1, close + 1, multiline ? caseColumn : indent, depth + 1,
                    multiline ? Layout.Case : Layout.Expression, false, false);
                i = close;
                continue;
            }
            if (t.Word == Word.Begin && t.Pair > i && t.Pair < end)
            {
                WriteBlock(tokens, i, t.Pair, indent, depth);
                i = t.Pair;
                continue;
            }
            if (t.Kind == Kind.Open)
            {
                bool insertList = statement && tokens[start].Word == Word.Insert
                    && (prev.Word == Word.Values || prev.Kind is Kind.Word or Kind.Quoted && clauseStart == start);
                var group = tableBody ? Layout.Columns : layout == Layout.Columns && HasConstraint(tokens, start, i)
                    ? Layout.Constraint : Layout.Expression;
                int before = i - 1;
                while (before >= start && tokens[before].Kind is Kind.LineComment or Kind.BlockComment) before--;
                int groupIndent = before >= start && tokens[before].Word is Word.From or Word.Join or Word.Apply ? relationIndent : indent;
                WriteParentheses(tokens, i, groupIndent, depth, group, expandedTable, cteNames && prev.Word == Word.As, insertList);
                i = t.Pair;
                continue;
            }
            bool typePosition = t.Word == Word.DataType && IsTypePosition(tokens, start, i, layout);
            Emit(tokens, i, typePosition);
            if (t.Word == Word.Between) between = true;
            else if (t.Word == Word.And || clause > 0) between = false;
        }
    }

    private static bool CanWriteFlat(ReadOnlySpan<Token> tokens)
    {
        // Groups and comments can introduce their own alignment or line breaks.
        foreach (var t in tokens)
            if (t.Kind is Kind.Open or Kind.LineComment or Kind.BlockComment or Kind.Batch or Kind.Directive ||
                t.Word is Word.Case or Word.Begin || t.LineBefore && t.Kind == Kind.Literal) return false;
        return true;
    }

    private void WriteBlock(scoped Span<Token> tokens, int open, int close, int indent, int depth)
    {
        Emit(tokens, open);
        int body = open + 1;
        if (body < close && IsTryCatch(tokens[body])) { output.Write(" "); Emit(tokens, body++); }
        bool expanded = Width(tokens[open..(close + 1)]) >= style.ControlFlowLength || HasExpandedCase(tokens, body, close) ||
            style.BlankLineBetweenStatements && body < close && StatementRange(tokens, body, close).End < close ||
            style.Dialect == SqlDialect.TSql && NeedsStatementLayout(tokens, body, close);
        if (body < close)
        {
            if (expanded) Statements(tokens, body, close, indent + style.IndentSize, depth + 1);
            else
            {
                output.Write(" ");
                Region(tokens, body, close, indent, depth + 1, Layout.Expression, false, false);
            }
        }
        if (expanded || tokens[close - 1].Kind == Kind.LineComment) output.Line(indent);
        else output.Write(" ");
        Emit(tokens, close);
    }

    private bool NeedsStatementLayout(scoped ReadOnlySpan<Token> tokens, int start, int end)
    {
        for (int i = start; i < end; i = SkipGroup(tokens, i, end) + 1)
        {
            if (tokens[i].Word is Word.While or Word.If) return true;
            if (style.BlankLineAfterVariableGroup && IsVariableStatement(tokens, i, end) && StatementRange(tokens, i, end).End < end)
                return true;
        }
        return false;
    }

    private void WriteParentheses(scoped Span<Token> tokens, int open, int indent, int depth, Layout layout, bool expandedTable, bool cteBody, bool insertList)
    {
        int close = tokens[open].Pair;
        var contents = tokens[(open + 1)..close];
        int width = Width(tokens[open..(close + 1)]);
        bool exceedsLine = (long)output.Column + width > style.LineLength;
        var head = Head(contents);
        bool subquery = head is Word.Select or Word.With || style.Dialect == SqlDialect.Standard && head is Word.Values or Word.Table;
        bool expanded, expandClauses = false;
        if (subquery)
        {
            layout = Layout.Statement;
            expandClauses = Width(contents) >= style.SubqueryLength || HasExpandedCase(tokens, open + 1, close);
            expanded = cteBody || width >= style.SubqueryLength || expandClauses || style.ScopedJoins && HasScopedJoin(tokens, open + 1, close);
        }
        else if (layout == Layout.Columns) expanded = expandedTable;
        else if (layout == Layout.Constraint) expanded = exceedsLine || TokenRanges.ContainsComma(contents);
        else if (insertList)
        {
            expanded = exceedsLine;
            if (expanded) layout = Layout.Constraint;
        }
        else
        {
            var prev = open > 0 ? tokens[open - 1] : default;
            bool call = open > 0 && (prev.Kind == Kind.Quoted || prev.Kind == Kind.Word && prev.Word is Word.Function or Word.DataType or Word.Left or Word.Right or Word.None);
            expanded = !call && prev.Word != Word.In && width >= style.ParenthesesLength;
        }
        if (cteBody) indent += style.IndentSize;
        output.Write("(");
        Region(tokens, open + 1, close, indent + style.IndentSize, depth + 1, layout,
            subquery ? expandClauses : expanded, expanded);
        if (expanded || !contents.IsEmpty && contents[^1].Kind is Kind.LineComment or Kind.Directive or Kind.Batch) output.Line(indent);
        output.Write(")");
    }

    private static bool IsColumn(Token t) => t.Kind == Kind.Quoted || t.Kind == Kind.Word && t.Word is Word.None or Word.DataType or Word.Function;

    private static bool HasScopedJoin(ReadOnlySpan<Token> tokens, int start, int end)
    {
        for (int i = start; i < end; i = SkipGroup(tokens, i, end) + 1)
            if (tokens[i].JoinDepth > 0) return true;
        return false;
    }

    private int TrailingCommentColumn(scoped ReadOnlySpan<Token> tokens, int start, int end, int continuation, int firstIndent, bool wrap)
    {
        int row = start, indent = firstIndent, column = 0, count = 0;
        for (int i = start; i < end; i = SkipGroup(tokens, i, end) + 1)
        {
            if (tokens[i].Kind is Kind.Quoted or Kind.Literal or Kind.BlockComment && Text(tokens[i]).IndexOfAny('\n', '\r') >= 0) return 0;
            if (wrap && i > start && tokens[i - 1].Kind == Kind.Comma && tokens[i].Kind != Kind.LineComment)
            { row = i; indent = continuation; }
            if (tokens[i].Kind != Kind.LineComment) continue;
            if (i > row && !tokens[i].LineBefore)
            {
                column = Math.Max(column, indent + Width(tokens[row..i]) + 1);
                count++;
            }
            row = i + 1;
            indent = continuation;
        }
        return count >= 2 ? column : 0;
    }

    private static bool IsTableBody(ReadOnlySpan<Token> tokens, int start, int open)
    {
        if (tokens[start].Word is not (Word.Create or Word.Declare)) return false;
        for (int i = open - 1; i >= start; i--)
        {
            if (tokens[i].Word == Word.Table) return true;
            if (tokens[i].Kind == Kind.Close) return false;
        }
        return false;
    }

    private static bool HasConstraint(ReadOnlySpan<Token> tokens, int start, int open)
    {
        for (int i = open - 1; i >= start && tokens[i].Kind != Kind.Comma; i--)
            if (tokens[i].Word is Word.Primary or Word.Foreign or Word.Unique) return true;
        return false;
    }

    private readonly ReadOnlySpan<char> Text(Token t) => sql.Slice(t.Start, t.Length);

    private bool IsTryCatch(Token t) => Text(t).Equals("try", StringComparison.OrdinalIgnoreCase) || Text(t).Equals("catch", StringComparison.OrdinalIgnoreCase);

    private void Emit(scoped ReadOnlySpan<Token> tokens, int i, bool typePosition = false)
    {
        var t = tokens[i];
        var text = Text(t);
        if (t.Kind == Kind.ReversedComparison)
        {
            output.Write(text switch { "<" => ">", ">" => "<", "<=" => ">=", ">=" => "<=", "!<" => "!>", "!>" => "!<", _ => text });
            return;
        }
        if (t.Kind == Kind.Batch)
        {
            output.Inline((style.BatchCase ?? style.Keywords) switch { LetterCase.Upper => "GO", LetterCase.Lower => "go", _ => text[..2] });
            output.Write(text[2..]);
            return;
        }
        if (t.Word == Word.None || i > 0 && (tokens[i - 1].Kind == Kind.Dot || t.Word is Word.Function or Word.DataType && tokens[i - 1].Word is Word.Table or Word.Into)
            || i + 1 < tokens.Length && tokens[i + 1].Kind == Kind.Dot)
        {
            output.CopyToken(text, t.Start, t.Kind is Kind.Literal or Kind.Quoted or Kind.BlockComment or Kind.Adjacent);
            return;
        }
        bool call = i + 1 < tokens.Length && tokens[i + 1].Kind == Kind.Open;
        var casing = t.Word switch
        {
            Word.Function => call ? style.Functions : LetterCase.Preserve,
            Word.Left or Word.Right when call => style.Functions,
            Word.DataType when typePosition => style.Types,
            Word.DataType when call && (text.Equals("char", StringComparison.OrdinalIgnoreCase) || text.Equals("nchar", StringComparison.OrdinalIgnoreCase)) => style.Functions,
            Word.DataType => LetterCase.Preserve,
            _ => style.Keywords
        };
        if (casing == LetterCase.Preserve) output.CopyToken(text, t.Start);
        else output.Inline(vocabulary.Cased(t.Spelling, casing));
    }

    private bool IsTypePosition(scoped ReadOnlySpan<Token> tokens, int start, int i, Layout layout)
    {
        if (style.Dialect == SqlDialect.Standard && i + 1 < tokens.Length && tokens[i + 1].Kind is Kind.Literal or Kind.OpenBracket) return true;
        if (i == 0) return false;
        var prev = tokens[i - 1];
        if (tokens[start].Word is Word.Declare or Word.Create or Word.Alter && prev.Kind == Kind.Word
            && (Text(prev)[0] == '@' || Text(prev).Equals("returns", StringComparison.OrdinalIgnoreCase))) return true;
        if (layout == Layout.Columns && (i == start + 1 || i >= start + 2 && tokens[i - 2].Kind == Kind.Comma)) return true;
        if (start < 2 || tokens[start - 1].Kind != Kind.Open || tokens[start - 2].Word != Word.Function) return false;
        var name = Text(tokens[start - 2]);
        if (prev.Word == Word.As) return name.Equals("cast", StringComparison.OrdinalIgnoreCase) || name.Equals("try_cast", StringComparison.OrdinalIgnoreCase);
        return i == start && (name.Equals("convert", StringComparison.OrdinalIgnoreCase) || name.Equals("try_convert", StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose() => output.Dispose();
}

internal static class TokenRanges
{
    public static bool ContainsComma(this ReadOnlySpan<Token> range)
    {
        foreach (var token in range) if (token.Kind == Kind.Comma) return true;
        return false;
    }
}
