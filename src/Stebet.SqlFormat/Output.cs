using System.Buffers;

namespace Stebet.SqlFormat;

// Share the comparison path between lint and format. Materialize output only after the
// first changed character, and only when the caller needs the new text.
internal ref struct Output(string original, bool materialize, Style style)
{
    private char[]? buffer;
    private int length;
    public int Difference { get; private set; } = -1;
    public int Column { get; private set; }
    public readonly bool HasText => length != 0;
    private readonly string newline = style.Newline ?? DetectNewline(original);

    private static string DetectNewline(string text)
    {
        int i = text.AsSpan().IndexOfAny('\r', '\n');
        return i < 0 || text[i] == '\n' ? "\n" : i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\r";
    }

    public void Write(scoped ReadOnlySpan<char> value)
    {
        if (value.IsEmpty) return;
        if (Difference < 0)
        {
            int match = original.AsSpan(length).CommonPrefixLength(value);
            if (match < value.Length) Difference = length + match;
        }
        if (materialize && Difference >= 0)
        {
            if (buffer is null || length + value.Length > buffer.Length)
            {
                var next = ArrayPool<char>.Shared.Rent(Math.Max(checked(length + value.Length), buffer is null ? Math.Max(original.Length, 64) : checked(buffer.Length * 2)));
                if (buffer is null) original.AsSpan(0, length).CopyTo(next);
                else { buffer.AsSpan(0, length).CopyTo(next); ArrayPool<char>.Shared.Return(buffer); }
                buffer = next;
            }
            value.CopyTo(buffer.AsSpan(length));
        }
        length += value.Length;
        int lastBreak = value.LastIndexOfAny('\r', '\n');
        Column = lastBreak < 0 ? Column + value.Length : value.Length - lastBreak - 1;
    }

    public void Cased(ReadOnlySpan<char> value, LetterCase casing)
    {
        if (casing == LetterCase.Preserve || (casing == LetterCase.Upper
            ? !value.ContainsAnyInRange('a', 'z') : !value.ContainsAnyInRange('A', 'Z')))
        { Write(value); return; }
        // Only vocabulary entries reach here. Preserve arbitrary-length identifiers verbatim.
        Span<char> scratch = stackalloc char[64];
        if (value.Length > scratch.Length) { Write(value); return; }
        var target = scratch[..value.Length];
        if (casing == LetterCase.Upper) value.ToUpperInvariant(target);
        else value.ToLowerInvariant(target);
        Write(target);
    }

    public void Line(int columns)
    {
        if (HasText) Write(newline);
        if (style.UseTabs)
        {
            for (int i = columns / style.TabWidth; i > 0; i--) Write("\t");
            Pad(columns % style.TabWidth);
            Column = columns;
        }
        else Pad(columns);
    }

    public void Pad(int count)
    {
        const string spaces = "                                                                ";
        while (count > 0)
        {
            int chunk = Math.Min(count, spaces.Length);
            Write(spaces.AsSpan(0, chunk));
            count -= chunk;
        }
    }

    public string Finish()
    {
        if (HasText && style.FinalNewline) Write(newline);
        if (Difference < 0 && length != original.Length) Difference = length;
        if (!materialize || Difference < 0) return original;
        return buffer is null ? original[..length] : new string(buffer, 0, length);
    }

    public void Dispose()
    {
        if (buffer is not null) ArrayPool<char>.Shared.Return(buffer);
    }
}
