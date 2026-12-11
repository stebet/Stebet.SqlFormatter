using System.Buffers;

namespace Stebet.SqlFormat;

// Share the comparison path between lint and format. Materialize output only after the
// first changed character, and only when the caller needs the new text.
internal ref struct Output(ReadOnlySpan<char> source, bool materialize, Style style)
{
    private readonly ReadOnlySpan<char> original = source;
    private char[]? buffer;
    private int length;
    public int Difference { get; private set; } = -1;
    public int Column { get; private set; }
    public readonly bool HasText => length != 0;
    private readonly string newline = style.Newline ?? DetectNewline(source);
    public readonly ReadOnlySpan<char> Text => buffer is null ? original[..length] : buffer.AsSpan(0, length);

    private static string DetectNewline(ReadOnlySpan<char> text)
    {
        int i = text.IndexOfAny('\r', '\n');
        return i < 0 || text[i] == '\n' ? "\n" : i + 1 < text.Length && text[i + 1] == '\n' ? "\r\n" : "\r";
    }

    public void Write(scoped ReadOnlySpan<char> value)
    {
        Append(value);
        int lastBreak = value.LastIndexOfAny('\r', '\n');
        Column = lastBreak < 0 ? Column + value.Length : value.Length - lastBreak - 1;
    }

    public void Inline(scoped ReadOnlySpan<char> value)
    {
        Append(value);
        Column += value.Length;
    }

    public void CopyToken(ReadOnlySpan<char> value, int sourceOffset, bool multiline = false)
    {
        // The lexer already identified this exact slice of the original input.
        if (Difference < 0 && length == sourceOffset) length += value.Length;
        else Append(value);
        int lastBreak = multiline ? value.LastIndexOfAny('\r', '\n') : -1;
        Column = lastBreak < 0 ? Column + value.Length : value.Length - lastBreak - 1;
    }

    private void Append(scoped ReadOnlySpan<char> value)
    {
        if (Difference < 0)
        {
            int match = original[length..].CommonPrefixLength(value);
            if (match < value.Length) Difference = length + match;
        }
        if (materialize && Difference >= 0)
        {
            if (buffer is null || length + value.Length > buffer.Length)
                Grow(checked(length + value.Length));
            value.CopyTo(buffer.AsSpan(length));
        }
        length += value.Length;
    }

    private void Grow(int required)
    {
        var next = ArrayPool<char>.Shared.Rent(Math.Max(required, buffer is null ? Math.Max(original.Length, 64) : checked(buffer.Length * 2)));
        Text.CopyTo(next);
        if (buffer is not null) ArrayPool<char>.Shared.Return(buffer);
        buffer = next;
    }

    public void Line(int columns)
    {
        if (HasText) Append(newline);
        Column = 0;
        if (style.UseTabs)
        {
            for (int i = columns / style.TabWidth; i > 0; i--) Append("\t");
            Pad(columns % style.TabWidth);
            Column = columns;
        }
        else Pad(columns);
    }

    public void Pad(int count)
    {
        if (count == 1) { Inline(" "); return; }
        const string spaces = "                                                                ";
        while (count > 0)
        {
            int chunk = Math.Min(count, spaces.Length);
            Inline(spaces.AsSpan(0, chunk));
            count -= chunk;
        }
    }

    public void Finish()
    {
        if (HasText && style.FinalNewline) Append(newline);
        if (Difference < 0 && length != original.Length) Difference = length;
    }

    public void Dispose()
    {
        if (buffer is not null) ArrayPool<char>.Shared.Return(buffer);
    }
}
