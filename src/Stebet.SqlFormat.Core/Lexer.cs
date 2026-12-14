using System.Buffers;
using System.Runtime.CompilerServices;
#if !NETSTANDARD2_0
using System.Collections.Frozen;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using AsciiChar = System.Char;
#endif

namespace Stebet.SqlFormat;

internal enum Kind : byte
{
    Word, Literal, Quoted, Number, Operator, Unary, Adjacent, Open, Close, Comma, Dot, Semi,
    LineComment, BlockComment, Batch, Directive, Parameter, OpenBracket, CloseBracket, ReversedComparison
}

internal enum Word : byte
{
    None, Keyword, Function, DataType, Select, From, Where, Having, Group, Order, By, With,
    Union, All, Except, Intersect, Join, Left, Right, Inner, Outer, Full, Cross, Apply, On,
    Insert, Into, Update, Delete, Set, Values, Create, Alter, Drop, Table, As, And, Or,
    Between, In, Exists, Case, When, Then, Else, End, Begin, If, While, Declare, Return,
    Distinct, Top, Over, Partition, Constraint, Primary, Foreign, Unique, Check, Default,
    Merge, Using, Output, Offset, Fetch, Option, Exec, Execute, Print, Throw, Use, Null, Contextual,
    Recursive, Natural, Window
}

internal struct Token
{
    public int Start, Length, Pair, FlatEnd, JoinDepth;
    private ushort flags;
    private const ushort NewLine = 0x8000, LeadingSpace = 0x4000;
    public ushort Spelling { readonly get => (ushort)(flags & 0x3fff); init => flags = value; }
    public bool LineBefore { readonly get => (flags & NewLine) != 0; set => flags = value ? (ushort)(flags | NewLine) : (ushort)(flags & ~NewLine); }
    public bool SpaceBefore { readonly get => (flags & LeadingSpace) != 0; set => flags = value ? (ushort)(flags | LeadingSpace) : (ushort)(flags & ~LeadingSpace); }
    public Kind Kind;
    public Word Word;
    public readonly int End => Start + Length;
}

internal sealed class SqlException(string message, int offset) : FormatException(message)
{
    public int Offset { get; } = offset;
}

internal ref struct TokenBuffer(Span<Token> initial, int sourceLength)
{
    private Span<Token> storage = initial;
    private Token[]? rented;
    private int count;
    public readonly Span<Token> Items => storage[..count];
    public readonly int Count => count;
    public readonly ref Token this[int index] => ref storage[index];

    public ref Token Append(int start)
    {
        if (count == storage.Length) Grow(start);
        return ref storage[count++];
    }

    private void Grow(int consumed)
    {
        // Estimate density from real tokens. Cap speculation for scripts ending in a
        // large literal or comment; subsequent growth still doubles as needed.
        int estimate = (int)Math.Min(65_536, (long)count * sourceLength / consumed);
        var next = ArrayPool<Token>.Shared.Rent(Math.Max(checked(count * 2), estimate));
        storage.CopyTo(next);
        if (rented is not null) ArrayPool<Token>.Shared.Return(rented);
        storage = rented = next;
    }
    public void Dispose()
    {
        if (rented is not null) ArrayPool<Token>.Shared.Return(rented);
    }
}

internal static class Lexer
{
    internal readonly record struct Lexeme(Word Word, ushort Spelling);
    internal sealed class Lexicon
    {
#if NETSTANDARD2_0
        private readonly KeyValuePair<string, Lexeme>[] sortedWords;
        public bool TryGetValue(ReadOnlySpan<char> name, out Lexeme value)
        {
            int low = 0, high = sortedWords.Length - 1;
            while (low <= high)
            {
                int middle = low + ((high - low) >> 1);
                var entry = sortedWords[middle];
                int order = name.CompareTo(entry.Key.AsSpan(), StringComparison.OrdinalIgnoreCase);
                if (order == 0) { value = entry.Value; return true; }
                if (order < 0) high = middle - 1;
                else low = middle + 1;
            }
            value = default;
            return false;
        }
#else
        private readonly FrozenDictionary<string, Lexeme>.AlternateLookup<ReadOnlySpan<char>> wordsByName;
        public bool TryGetValue(ReadOnlySpan<char> name, out Lexeme value) => wordsByName.TryGetValue(name, out value);
#endif
        private readonly (string Upper, string Lower)[] spellings;

        public Lexicon(Dictionary<string, Word> words)
        {
            spellings = new (string, string)[words.Count];
            var entries = new Dictionary<string, Lexeme>(words.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in words)
            {
                string name = entry.Key;
                if (entries.Count >= 0x4000) throw new InvalidOperationException("Vocabulary exceeds token spelling capacity.");
                ushort id = (ushort)entries.Count;
                spellings[id] = (name.ToUpperInvariant(), name.ToLowerInvariant());
                entries.Add(name, new(entry.Value, id));
            }
#if NETSTANDARD2_0
            sortedWords = entries.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase).ToArray();
#else
            wordsByName = entries.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();
#endif
        }

        public string Cased(ushort id, LetterCase casing) => casing == LetterCase.Upper ? spellings[id].Upper : spellings[id].Lower;
    }

    private static class TSql
    {
        internal static readonly Lexicon Vocabulary = BuildTSql();
    }
    private static class Standard
    {
        internal static readonly Lexicon Vocabulary = BuildStandard();
    }

    public static Lexicon For(SqlDialect dialect) => dialect == SqlDialect.TSql ? TSql.Vocabulary : Standard.Vocabulary;

    private static Word[] AllWords() =>
#if NETSTANDARD2_0
        (Word[])Enum.GetValues(typeof(Word));
#else
        Enum.GetValues<Word>();
#endif

    private static Lexicon BuildStandard()
    {
        var words = new Dictionary<string, Word>(StringComparer.OrdinalIgnoreCase);
        void Add(string list, Word kind)
        {
            foreach (var name in list.Split(' ')) words[name] = kind;
        }
        Add("ADD ANY ASC AUTHORIZATION BEGIN BOTH CASCADE COLLATE COLUMN COMMIT CORRESPONDING CURRENT CURRENT_DATE CURRENT_TIME CURRENT_TIMESTAMP CURRENT_USER DAY DECLARE DESC DISTINCT DOUBLE ELSEIF ESCAPE EVERY FALSE FILTER FIRST FOLLOWING FOR GRANT HOUR IDENTITY IF INTERVAL IS KEY LAST LATERAL LEADING LIKE LOCALTIME LOCALTIMESTAMP MATCH MATCHED MINUTE MONTH NEXT NOT NULLS OF ONLY PARTIAL PRECEDING PRECISION RANGE READ REFERENCES RESTRICT RETURNING REVOKE ROLLBACK ROW ROWS SCHEMA SECOND SESSION_USER SIMILAR SOME START SYMMETRIC THEN TIES TO TRAILING TRANSACTION TRIGGER TRUE TRUNCATE UNBOUNDED UNKNOWN USER VARYING VIEW WHEN WHILE WITHIN WITHOUT YEAR ZONE", Word.Keyword);
        Add("ABS AVG CARDINALITY CAST CEIL CEILING CHAR_LENGTH CHARACTER_LENGTH COALESCE COUNT CUME_DIST DENSE_RANK EXP EXTRACT FIRST_VALUE FLOOR GROUPING LAG LAST_VALUE LEAD LOWER MAX MIN MOD NULLIF OCTET_LENGTH OVERLAY PERCENT_RANK POSITION POWER RANK ROW_NUMBER SQRT SUBSTRING SUM TRANSLATE TRIM UPPER", Word.Function);
        Add("ARRAY BIGINT BINARY BLOB BOOLEAN CHAR CHARACTER CLOB DATE DEC DECIMAL FLOAT INT INTEGER NCHAR NUMERIC REAL SMALLINT TIME TIMESTAMP VARBINARY VARCHAR", Word.DataType);
        foreach (Word word in AllWords())
        {
            if (word is Word.Select or Word.From or Word.Where or Word.Having or Word.Group or Word.Order or Word.By or Word.With
                or Word.Union or Word.All or Word.Except or Word.Intersect or Word.Join or Word.Left or Word.Right or Word.Inner
                or Word.Outer or Word.Full or Word.Cross or Word.On or Word.Insert or Word.Into or Word.Update or Word.Delete
                or Word.Set or Word.Values or Word.Create or Word.Alter or Word.Drop or Word.Table or Word.As or Word.And
                or Word.Or or Word.Between or Word.In or Word.Exists or Word.Case or Word.When or Word.Then or Word.Else
                or Word.End or Word.Return or Word.Distinct or Word.Over or Word.Partition or Word.Constraint or Word.Primary
                or Word.Foreign or Word.Unique or Word.Check or Word.Default or Word.Merge or Word.Using or Word.Offset
                or Word.Fetch or Word.Null or Word.Recursive or Word.Natural or Word.Window)
                words[word.ToString()] = word;
        }
        return new(words);
    }

    private static Lexicon BuildTSql()
    {
        var words = new Dictionary<string, Word>(StringComparer.OrdinalIgnoreCase);
        void Add(string list, Word kind)
        {
            foreach (string name in list.Split([' '], StringSplitOptions.RemoveEmptyEntries)) words[name] = kind;
        }
        Add("ADD ANY ASC AUTHORIZATION BACKUP BREAK BROWSE BULK CASCADE CHECKPOINT CLUSTERED CLOSE COLLATE COLUMN COMMIT COMPUTE CONTAINS CONTAINSTABLE CONTINUE CURRENT CURRENT_DATE CURRENT_TIME CURRENT_TIMESTAMP CURRENT_USER CURSOR DATABASE DBCC DEALLOCATE DENY DESC DISK DISTRIBUTED DOUBLE DUMP ERRLVL ESCAPE EXIT EXTERNAL FILE FILLFACTOR FOR FREETEXT FREETEXTTABLE FUNCTION GOTO GRANT HOLDLOCK IDENTITY IDENTITY_INSERT IDENTITYCOL INDEX IS KEY KILL LIKE LINENO LOAD NATIONAL NOCHECK NONCLUSTERED NOT OF OFF OFFSETS OPEN OPENDATASOURCE OPENQUERY OPENROWSET OPENXML PERCENT PIVOT PLAN PRECISION PROC PROCEDURE PUBLIC RAISERROR READ READTEXT RECONFIGURE REFERENCES REPLICATION RESTORE RESTRICT REVERT REVOKE ROLLBACK ROWCOUNT ROWGUIDCOL RULE SAVE SCHEMA SECURITYAUDIT SEMANTICKEYPHRASETABLE SEMANTICSIMILARITYDETAILSTABLE SEMANTICSIMILARITYTABLE SESSION_USER SETUSER SHUTDOWN SOME STATISTICS SYSTEM_USER TABLESAMPLE TEXTSIZE TO TRAN TRANSACTION TRIGGER TRUNCATE TSEQUAL UNPIVOT UPDATETEXT USER VARYING VIEW WAITFOR WRITETEXT", Word.Keyword);
        Add("TRY CATCH NOCOUNT XACT_ABORT WITHIN", Word.Contextual);
        Add("ABS ACOS APP_NAME ASCII ASIN ATAN ATN2 AVG CAST CEILING CHAR CHARINDEX CHOOSE COALESCE CONCAT CONCAT_WS COUNT COUNT_BIG CURRENT_DATE CURRENT_TIME CUME_DIST DATALENGTH DATEADD DATEDIFF DATEDIFF_BIG DATEFROMPARTS DATENAME DATEPART DATETRUNC DAY DENSE_RANK EOMONTH EXP FIRST_VALUE FLOOR FORMAT GETDATE GETUTCDATE GREATEST GROUPING HASHBYTES IIF ISDATE ISJSON ISNULL ISNUMERIC JSON_QUERY JSON_VALUE LAG LAST_VALUE LEAD LEAST LEN LOG LOWER LTRIM MAX MIN MONTH NEWID NEWSEQUENTIALID NTILE NULLIF OBJECT_ID PATINDEX POWER QUOTENAME RANK REPLACE REPLICATE REVERSE ROUND ROW_NUMBER RTRIM SCOPE_IDENTITY SIGN SPACE SQRT STDEV STR STRING_AGG STRING_SPLIT STUFF SUBSTRING SUM SYSDATETIME SYSDATETIMEOFFSET SYSUTCDATETIME TRANSLATE TRIM TRY_CAST UPPER YEAR", Word.Function);
        Add("CONVERT TRY_CONVERT ASCII CHECKSUM BINARY_CHECKSUM COMPRESS DECOMPRESS DATABASEPROPERTYEX DB_ID DB_NAME ERROR_LINE ERROR_MESSAGE ERROR_NUMBER ERROR_PROCEDURE ERROR_SEVERITY ERROR_STATE FILEGROUP_NAME FLOOR HOST_NAME IDENT_CURRENT IDENT_INCR IDENT_SEED INDEXPROPERTY IS_MEMBER IS_ROLEMEMBER IS_SRVROLEMEMBER JSON_ARRAY JSON_MODIFY JSON_OBJECT JSON_QUERY JSON_VALUE LEFT LOG10 OBJECT_DEFINITION OBJECT_NAME OBJECT_SCHEMA_NAME OPENJSON PARSENAME PATINDEX PI RAND REVERSE RIGHT SERVERPROPERTY SESSION_CONTEXT SIGN SQL_VARIANT_PROPERTY STRING_ESCAPE SUSER_ID SUSER_NAME SUSER_SNAME SWITCHOFFSET TODATETIMEOFFSET UNICODE USER_ID USER_NAME", Word.Function);
        Add("BIGINT BINARY BIT CHAR DATE DATETIME DATETIME2 DATETIMEOFFSET DEC DECIMAL FLOAT GEOGRAPHY GEOMETRY HIERARCHYID IMAGE INT INTEGER MONEY NCHAR NTEXT NUMERIC NVARCHAR REAL SMALLDATETIME SMALLINT SMALLMONEY SQL_VARIANT SYSNAME TEXT TIME TIMESTAMP TINYINT UNIQUEIDENTIFIER VARBINARY VARCHAR XML ROWVERSION", Word.DataType);
        foreach (Word word in AllWords())
            if (word >= Word.Select && word < Word.Contextual) words[word.ToString()] = word;
        return new(words);
    }

    public static (bool PrepareLayout, bool HasLineComments) Scan(ReadOnlySpan<char> sql, SqlDialect dialect, ref TokenBuffer tokens)
    {
        bool tsql = dialect == SqlDialect.TSql;
        var vocabulary = For(dialect);
        int pos = 0, open = -1, flat = 0, parentheses = 0;
        bool prepareLayout = false, hasLineComments = false;
        while (pos < sql.Length)
        {
            bool lineBefore = false;
            while (pos < sql.Length && char.IsWhiteSpace(sql[pos]))
                lineBefore |= sql[pos++] is '\r' or '\n';
            if (pos == sql.Length) break;
            int start = pos;
            char c = sql[pos++];
            char next = pos < sql.Length ? sql[pos] : '\0';
            Lexeme lexeme = default;
            Kind kind;
            bool startOfLine = lineBefore || tokens.Count == 0;
            if (tsql && startOfLine && (c == ':' || c == '!' && next == '!'))
            {
                kind = Kind.Directive;
                pos = EndOfLine(sql, pos);
            }
            else if (c == '-' && next == '-')
            {
                kind = Kind.LineComment;
                hasLineComments = true;
                pos = EndOfLine(sql, pos);
            }
            else if (c == '/' && next == '*')
            {
                kind = Kind.BlockComment;
                int depth = 1;
                pos++;
                while (depth > 0 && pos < sql.Length)
                {
                    int marker = sql[pos..].IndexOfAny('/', '*');
                    if (marker < 0) break;
                    pos += marker;
                    if (sql[pos..].StartsWith("/*")) { depth++; pos += 2; }
                    else if (sql[pos..].StartsWith("*/")) { depth--; pos += 2; }
                    else pos++;
                }
                if (depth != 0) throw new SqlException("Unterminated block comment.", start);
            }
            else if (c is '\'' or '"' || tsql && c == '[' || c is 'N' or 'n' && next == '\''
                || !tsql && c is 'B' or 'b' or 'X' or 'x' && next == '\''
                || !tsql && c is 'U' or 'u' && next == '&' && pos + 1 < sql.Length && sql[pos + 1] is '\'' or '"')
            {
                if (c is 'U' or 'u') { pos++; c = sql[pos++]; }
                else if (AsciiChar.IsAsciiLetter(c)) c = sql[pos++];
                kind = c == '\'' ? Kind.Literal : Kind.Quoted;
                char close = c == '[' ? ']' : c;
                while (true)
                {
                    int offset = sql[pos..].IndexOf(close);
                    if (offset < 0) throw new SqlException("Unterminated literal or quoted identifier.", start);
                    pos += offset + 1;
                    if (pos == sql.Length || sql[pos] != close) break;
                    pos++;
                }
            }
            else if (AsciiChar.IsAsciiDigit(c) || c == '.' && AsciiChar.IsAsciiDigit(next))
            {
                kind = Kind.Number;
                if (tsql && c == '0' && next is 'x' or 'X')
                {
                    pos = EndOfHexDigits(sql, pos + 1);
                }
                else
                {
                    if (AsciiChar.IsAsciiDigit(next)) pos = EndOfDigits(sql, pos + 1);
                    if (c != '.' && pos < sql.Length && sql[pos] == '.') pos = EndOfDigits(sql, pos + 1);
                    if (pos < sql.Length && sql[pos] is 'e' or 'E')
                    {
                        int exponent = pos + 1;
                        if (exponent < sql.Length && sql[exponent] is '+' or '-') exponent++;
                        if (exponent < sql.Length && AsciiChar.IsAsciiDigit(sql[exponent]))
                            pos = EndOfDigits(sql, exponent + 1);
                    }
                }
            }
            else if (tsql && c == '$' && next == '(' && sql[(pos + 1)..].IndexOf(')') is var end && end >= 0)
            {
                kind = Kind.Adjacent;
                pos += end + 2;
            }
            else if (!tsql && (c == '?' || c == ':' && (char.IsLetter(next) || next == '_')))
            {
                kind = Kind.Parameter;
                if (c == ':') pos = EndOfIdentifier(sql, pos, false);
            }
            else if (char.IsLetter(c) || c == '_' || tsql && c is '@' or '#')
            {
                kind = Kind.Word;
                pos = EndOfIdentifier(sql, pos, tsql);
                var name = sql[start..pos];
                if (tsql && startOfLine && name.Equals("GO", StringComparison.OrdinalIgnoreCase) && IsBatchTail(sql[pos..EndOfLine(sql, pos)]))
                {
                    kind = Kind.Batch;
                    pos = EndOfLine(sql, pos);
                }
                else if (AsciiChar.IsAsciiLetter(c) && vocabulary.TryGetValue(name, out lexeme))
                    prepareLayout |= lexeme.Word is Word.Join or Word.Case or Word.Begin or Word.Contextual or Word.Apply
                        or Word.Partition or Word.Using or Word.Output or Word.Offset or Word.Throw;
            }
            else
            {
                kind = c switch
                {
                    '(' => Kind.Open, ')' => Kind.Close, ',' => Kind.Comma, '.' => Kind.Dot,
                    '[' when !tsql => Kind.OpenBracket, ']' when !tsql => Kind.CloseBracket,
                    ';' => Kind.Semi, '=' or '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^' or '<' or '>' or '!' or '~' => Kind.Operator,
                    _ => Kind.Adjacent
                };
                if (kind == Kind.Operator)
                {
                    if (c == '|' && next == '|') pos += pos + 1 < sql.Length && sql[pos + 1] == '=' ? 2 : 1;
                    else if (next == '=' && c is not ('=' or '~') || c == '!' && next is '<' or '>'
                        || c == '<' && next is '<' or '>' || c == '>' && next == '>') pos++;
                    else if (c is '+' or '-' or '~' && (tokens.Count == 0 || ExpectsOperand(tokens[tokens.Count - 1])))
                        kind = Kind.Unary;
                }
                else if (c == ':' && next == ':') pos++;
            }
            int index = tokens.Count;
            ref var token = ref tokens.Append(start);
            token = new Token { Start = start, Length = pos - start, Kind = kind, Word = lexeme.Word, Spelling = lexeme.Spelling, LineBefore = lineBefore, Pair = -1 };
            token.SpaceBefore = index > 0 && Space(in tokens[index - 1], in token);
            flat = checked(flat + token.Length + (token.SpaceBefore ? 1 : 0));
            token.FlatEnd = flat;
            if (kind == Kind.Open) { token.Pair = open; open = index; prepareLayout |= ++parentheses > 192; }
            if (kind == Kind.Close)
            {
                if (open < 0) throw new SqlException("Unmatched closing parenthesis.", start);
                token.Pair = open;
                open = tokens[open].Pair;
                tokens[token.Pair].Pair = index;
                parentheses--;
            }
        }
        if (open >= 0) throw new SqlException("Unclosed parenthesis.", tokens[open].Start);
        return (prepareLayout, hasLineComments);
    }

#if !NETSTANDARD2_0
    private enum AsciiRun { Decimal, Hex, Identifier }

    // Unsigned subtraction puts values below 'first' above the range as well.
    private static Vector128<ushort> InRange(Vector128<ushort> chars, char first, char last) =>
        Vector128.LessThanOrEqual(chars - Vector128.Create((ushort)first), Vector128.Create((ushort)(last - first)));

    // Inlining lets the JIT specialize the loop for each character class.
    // Return true at the first nonmatching lane, false when out of full vectors.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ScanAscii(ReadOnlySpan<char> sql, ref int pos, AsciiRun run)
    {
        if (!Vector128.IsHardwareAccelerated) return false;
        ref ushort start = ref MemoryMarshal.GetReference(MemoryMarshal.Cast<char, ushort>(sql));
        // Only load complete vectors. The caller handles up to seven remaining characters.
        while (pos <= sql.Length - Vector128<ushort>.Count)
        {
            var chars = Vector128.LoadUnsafe(ref start, (nuint)pos);
            var valid = InRange(chars, '0', '9');
            if (run != AsciiRun.Decimal)
            {
                // Fold ASCII letters to lowercase without discarding non-ASCII bits.
                var lower = chars | Vector128.Create((ushort)0x20);
                valid |= InRange(lower, 'a', run == AsciiRun.Hex ? 'f' : 'z');
                if (run == AsciiRun.Identifier) valid |= Vector128.Equals(chars, Vector128.Create((ushort)'_'));
            }
            uint stops = (~valid).ExtractMostSignificantBits();
            if (stops != 0)
            {
                pos += BitOperations.TrailingZeroCount(stops);
                return true;
            }
            pos += Vector128<ushort>.Count;
        }
        return false;
    }
#endif

    private static int EndOfDigits(ReadOnlySpan<char> sql, int pos)
    {
#if !NETSTANDARD2_0
        if (ScanAscii(sql, ref pos, AsciiRun.Decimal)) return pos;
#endif
        while (pos < sql.Length && AsciiChar.IsAsciiDigit(sql[pos])) pos++;
        return pos;
    }

    private static int EndOfHexDigits(ReadOnlySpan<char> sql, int pos)
    {
#if !NETSTANDARD2_0
        if (ScanAscii(sql, ref pos, AsciiRun.Hex)) return pos;
#endif
        while (pos < sql.Length && AsciiChar.IsAsciiHexDigit(sql[pos])) pos++;
        return pos;
    }

    private static int EndOfIdentifier(ReadOnlySpan<char> sql, int pos, bool tsql)
    {
#if !NETSTANDARD2_0
        // Leave Unicode and T-SQL extensions (including SQLCMD substitutions) to the scalar path.
        if (ScanAscii(sql, ref pos, AsciiRun.Identifier) && AsciiChar.IsAscii(sql[pos]) && !IsTSqlIdentifierExtension(sql[pos], tsql))
            return pos;
#endif
        while (pos < sql.Length && IdentifierPart(sql[pos], tsql))
        {
            if (sql[pos] == '$' && pos + 1 < sql.Length && sql[pos + 1] == '(') break;
            pos++;
        }
        return pos;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTSqlIdentifierExtension(char c, bool tsql) => tsql && c is '@' or '#' or '$';

    private static bool IdentifierPart(char c, bool tsql) => AsciiChar.IsAscii(c)
        ? AsciiChar.IsAsciiLetterOrDigit(c) || c == '_' || IsTSqlIdentifierExtension(c, tsql)
        : char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    private static bool ExpectsOperand(Token t) => t.Kind is Kind.Open or Kind.Comma or Kind.Operator or Kind.Unary
        || t.Word is Word.Select or Word.When or Word.Then or Word.Else or Word.Return or Word.Between or Word.And or Word.Or or Word.By or Word.Distinct or Word.Top;

    private static int EndOfLine(ReadOnlySpan<char> sql, int pos) =>
        sql[pos..].IndexOfAny('\r', '\n') is var offset && offset >= 0 ? pos + offset : sql.Length;

    private static bool IsBatchTail(ReadOnlySpan<char> tail)
    {
        tail = tail.TrimStart();
        int i = EndOfDigits(tail, 0);
        tail = tail[i..].TrimStart();
        while (tail.StartsWith("/*"))
        {
            int close = tail[2..].IndexOf("*/");
            if (close < 0) return false;
            tail = tail[(close + 4)..].TrimStart();
        }
        return tail.IsEmpty || tail.StartsWith("--");
    }

    public static bool Space(in Token prev, in Token next)
    {
        if (next.Kind is Kind.OpenBracket or Kind.CloseBracket || prev.Kind == Kind.OpenBracket) return false;
        if (prev.Kind == Kind.Adjacent || next.Kind == Kind.Adjacent) return prev.End != next.Start;
        if (prev.Kind == Kind.Unary) return next.Kind is Kind.Unary or Kind.LineComment or Kind.BlockComment;
        if (next.Kind is Kind.Close or Kind.Comma or Kind.Semi or Kind.Dot || prev.Kind is Kind.Open or Kind.Dot) return false;
        if (next.Kind == Kind.Open && prev.Kind is Kind.Word or Kind.Quoted)
            return prev.Word is not (Word.None or Word.Function or Word.DataType or Word.Left or Word.Right)
                || prev.Word == Word.None && prev.End != next.Start;
        return true;
    }
}
