using System.Buffers;
using System.Numerics;

namespace Stebet.SqlFormat;

internal static class JoinLayout
{
    public static void Analyze(ReadOnlySpan<char> sql, Span<Token> tokens, int start, int limit, Style style)
    {
        // Each FROM starts its own alias scope. Skip nested queries here; the outer
        // loop visits their FROM independently, including inside a derived table.
        for (int from = start; from < limit; from++)
            if (tokens[from].Word == Word.From && !DistinctFrom(tokens, from))
                AnalyzeFrom(sql, tokens, from + 1, limit, style);
    }

    private static void AnalyzeFrom(ReadOnlySpan<char> sql, Span<Token> tokens, int start, int limit, Style style)
    {
        int end = start, joins = 0;
        for (; end < limit; end++)
        {
            var token = tokens[end];
            if (token.Kind is Kind.Semi or Kind.Close or Kind.Batch or Kind.Directive ||
                token.Word is Word.Select or Word.Where or Word.Group or Word.Order or Word.Having or Word.Union or Word.Except
                    or Word.Intersect or Word.Window or Word.Offset or Word.Fetch or Word.Set ||
                token.Word == Word.From && !DistinctFrom(tokens, end)) break;
            if (token.Kind == Kind.Open || token.Word == Word.Case && token.Pair > end) { end = token.Pair; continue; }
            if (token.Word is not (Word.Join or Word.Apply)) continue;
            int intro = end;
            for (int j = end - 1; j >= start; j--)
            {
                if (IsComment(tokens[j])) continue;
                if (tokens[j].Word is not (Word.Left or Word.Right or Word.Inner or Word.Full or Word.Outer or Word.Natural or Word.Cross)) break;
                intro = j;
            }
            tokens[intro].JoinDepth = -1;
            joins++;
        }
        if (joins == 0) return;

        int slotsNeeded = checked((joins + 1) * 2);
#if NETSTANDARD2_0
        int capacity = 1;
        while (capacity < slotsNeeded) capacity = checked(capacity * 2);
#else
        int capacity = (int)BitOperations.RoundUpToPowerOf2((uint)slotsNeeded);
#endif
        Relation[]? rented = null;
        Span<Relation> slots = capacity <= 32 ? stackalloc Relation[capacity]
            : (rented = ArrayPool<Relation>.Shared.Rent(capacity)).AsSpan(0, capacity);
        slots.Clear();
        var scope = new Relations(sql, tokens, slots, style.Dialect);
        try
        {
            int intro = NextJoin(tokens, start, end);
            int root = RelationName(tokens, start, intro);
            if (root >= 0) scope.Add(root, 0);
            while (intro < end)
            {
                int op = intro;
                while (tokens[op].Word is not (Word.Join or Word.Apply)) op++;
                int next = NextJoin(tokens, op + 1, end);
                int name = RelationName(tokens, op + 1, next);
                bool apply = tokens[op].Word == Word.Apply;
                int condition = op + 1, conditionEnd = next;
                if (apply)
                {
                    // A table-valued function depends on the aliases in its arguments.
                    // A derived query has its own scope and can reuse outer alias names.
                    while (condition < next && tokens[condition].Kind != Kind.Open) condition++;
                    if (condition < next)
                        conditionEnd = IsQuery(tokens, condition) ? condition : tokens[condition].Pair;
                }
                else
                {
                    while (condition < next && tokens[condition].Word != Word.On)
                        condition = tokens[condition].Kind == Kind.Open ? tokens[condition].Pair + 1 : condition + 1;
                }
                int depth = 1;
                for (int i = condition + 1; i < conditionEnd; i++)
                {
                    if (tokens[i].Kind == Kind.Open && IsQuery(tokens, i))
                    { i = tokens[i].Pair; continue; }
                    if (i + 2 < next && IsName(tokens[i]) && tokens[i + 1].Kind == Kind.Dot &&
                        (i + 3 >= next || tokens[i + 3].Kind != Kind.Dot))
                        depth = Math.Max(depth, scope.Depth(tokens[i]) + 1);
                    if (!apply && style.JoinedColumnFirst && name >= 0 && tokens[i].Kind == Kind.Operator)
                        OrientComparison(sql, tokens, condition, i, next, tokens[name], scope);
                }
                tokens[intro].JoinDepth = depth;
                if (name >= 0) scope.Add(name, depth);
                intro = next;
            }
        }
        finally { if (rented is not null) ArrayPool<Relation>.Shared.Return(rented); }
    }

    private static bool DistinctFrom(ReadOnlySpan<Token> tokens, int i) => i > 0 && tokens[i - 1].Word == Word.Distinct;
    private static bool IsName(Token t) => t.Kind is Kind.Word or Kind.Quoted;
    private static bool IsComment(Token t) => t.Kind is Kind.LineComment or Kind.BlockComment;
    private static int SkipComments(ReadOnlySpan<Token> tokens, int i, int end)
    {
        while (i < end && IsComment(tokens[i])) i++;
        return i;
    }
    private static bool IsQuery(ReadOnlySpan<Token> tokens, int open)
    {
        int first = SkipComments(tokens, open + 1, tokens[open].Pair);
        return tokens[first].Word is Word.Select or Word.With or Word.Values or Word.Table;
    }
    private static int NextJoin(ReadOnlySpan<Token> tokens, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (tokens[i].JoinDepth < 0) return i;
            if (tokens[i].Kind == Kind.Open) i = tokens[i].Pair;
        }
        return end;
    }

    private static int RelationName(ReadOnlySpan<Token> tokens, int start, int end)
    {
        int i = SkipComments(tokens, start, end), name = -1;
        if (i < end && IsName(tokens[i]))
        {
            name = i;
            i = SkipComments(tokens, i + 1, end);
            while (i < end && tokens[i].Kind == Kind.Dot)
            {
                i = SkipComments(tokens, i + 1, end);
                if (i >= end || !IsName(tokens[i])) break;
                name = i;
                i = SkipComments(tokens, i + 1, end);
            }
        }
        if (i < end && tokens[i].Kind == Kind.Open) i = SkipComments(tokens, tokens[i].Pair + 1, end);
        if (i < end && tokens[i].Word == Word.As) i = SkipComments(tokens, i + 1, end);
        if (i < end && (tokens[i].Kind == Kind.Quoted || tokens[i].Kind == Kind.Word &&
            tokens[i].Word is Word.None or Word.Function or Word.DataType)) return i;
        return name;
    }

    private static void OrientComparison(ReadOnlySpan<char> sql, Span<Token> tokens, int on, int op, int end, Token joined, Relations scope)
    {
        // Swap only complete, qualified column operands bounded by predicate syntax.
        // Never move comments, scalar expressions, or references from a nested SELECT.
        if (op - 3 <= on || op + 3 >= end || tokens[op - 2].Kind != Kind.Dot || tokens[op + 2].Kind != Kind.Dot
            || !IsName(tokens[op - 1]) || !IsName(tokens[op + 1])) return;
        int left = op - 3, right = op + 3;
        if (!IsName(tokens[left]) || !IsName(tokens[right])) return;
        while (left - 2 > on && tokens[left - 1].Kind == Kind.Dot && IsName(tokens[left - 2])) left -= 2;
        while (right + 2 < end && tokens[right + 1].Kind == Kind.Dot && IsName(tokens[right + 2])) right += 2;
        var before = tokens[left - 1];
        if (before.Word is not (Word.On or Word.And or Word.Or) && before.Kind != Kind.Open) return;
        if (right + 1 < end && tokens[right + 1].Word is not (Word.And or Word.Or) && tokens[right + 1].Kind != Kind.Close) return;
        if (scope.Depth(tokens[op - 3]) < 0 || !scope.SameName(tokens[right - 2], joined)) return;
        var comparison = sql.Slice(tokens[op].Start, tokens[op].Length);
        if (comparison is not ("=" or "<>" or "!=" or "<" or ">" or "<=" or ">=" or "!<" or "!>")) return;

        int width = tokens[left].FlatEnd - tokens[left].Length;
        bool lineBefore = tokens[left].LineBefore;
        tokens[op].Kind = Kind.ReversedComparison;
        tokens[left..op].Reverse();
        tokens[(op + 1)..(right + 1)].Reverse();
        tokens[left..(right + 1)].Reverse();
        for (int j = left; j <= right; j++)
        {
            tokens[j].LineBefore = j == left && lineBefore;
            tokens[j].SpaceBefore = Lexer.Space(tokens[j - 1], tokens[j]);
            if (j > left && tokens[j].SpaceBefore) width++;
            tokens[j].FlatEnd = width += tokens[j].Length;
        }
    }

    private readonly record struct Relation(int NameIndexPlusOne, int Depth);

    // A zero index denotes an empty slot. Names already live in the token buffer.
    private readonly ref struct Relations(ReadOnlySpan<char> source, ReadOnlySpan<Token> names, Span<Relation> storage, SqlDialect dialect)
    {
        private readonly Span<Relation> slots = storage;
        private readonly ReadOnlySpan<char> sql = source;
        private readonly ReadOnlySpan<Token> tokens = names;
        private ReadOnlySpan<char> Name(Token token, out char delimiter)
        {
            var name = sql.Slice(token.Start, token.Length);
            delimiter = token.Kind == Kind.Quoted ? name[^1] : '\0';
            return delimiter == '\0' ? name : name[(name[0] is 'U' or 'u' ? 3 : 1)..^1];
        }
        private char Next(ReadOnlySpan<char> name, ref int i, char delimiter)
        {
            char c = name[i++];
            if (c == delimiter && i < name.Length && name[i] == delimiter) i++;
            return dialect == SqlDialect.Standard && delimiter != '\0' ? c : char.ToUpperInvariant(c);
        }
        public bool SameName(Token a, Token b)
        {
            var x = Name(a, out char xd);
            var y = Name(b, out char yd);
            if (xd == yd)
                return x.Equals(y, dialect == SqlDialect.Standard && xd != '\0' ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
                if (Next(x, ref i, xd) != Next(y, ref j, yd)) return false;
            return i == x.Length && j == y.Length;
        }
        private int Slot(Token token)
        {
            var name = Name(token, out char delimiter);
            uint hash = 2166136261;
            for (int i = 0; i < name.Length;) hash = unchecked((hash ^ Next(name, ref i, delimiter)) * 16777619);
            int mask = slots.Length - 1, index = (int)hash & mask;
            while (slots[index].NameIndexPlusOne != 0 && !SameName(tokens[slots[index].NameIndexPlusOne - 1], token)) index = (index + 1) & mask;
            return index;
        }
        public void Add(int index, int depth) => slots[Slot(tokens[index])] = new(index + 1, depth);
        public int Depth(Token name)
        {
            var entry = slots[Slot(name)];
            return entry.NameIndexPlusOne == 0 ? -1 : entry.Depth;
        }
    }
}
