using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Stebet.SqlFormat;

// LSP frames use ASCII headers and a byte count for the UTF-8 JSON body.
// Keep stdout exclusively for the protocol, including when the CLI is published with Native AOT.
internal sealed class LspConnection(Stream input, Stream output)
{
    private readonly BufferedStream reader = new(input);

    public JsonObject? Read()
    {
        Span<byte> header = stackalloc byte[8192];
        int length = -1, start = 0;
        for (int i = 0; ; i++)
        {
            int next = reader.ReadByte();
            if (next < 0 && i == 0) return null;
            if (next < 0 || i == header.Length) throw new InvalidDataException("Invalid LSP header.");
            header[i] = (byte)next;
            if (next != '\n') continue;
            var line = Encoding.ASCII.GetString(header[start..i]).TrimEnd('\r');
            if (line.Length == 0) break;
            start = i + 1;
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                && !int.TryParse(line.AsSpan("Content-Length:".Length), out length))
                throw new InvalidDataException("Invalid LSP content length.");
        }
        if (length is < 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Missing or excessive LSP content length.");
        var body = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            reader.ReadExactly(body, 0, length);
            return JsonNode.Parse(body.AsSpan(0, length)) as JsonObject ?? throw new JsonException();
        }
        finally { ArrayPool<byte>.Shared.Return(body); }
    }

    public void Send(JsonObject message)
    {
        message["jsonrpc"] = "2.0";
        var body = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(body)) message.WriteTo(writer);
        output.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.WrittenCount}\r\n\r\n"));
        output.Write(body.WrittenSpan);
        output.Flush();
    }

    public void Error(JsonNode? id, int code, string message) => Send(new()
    {
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message }
    });
}
