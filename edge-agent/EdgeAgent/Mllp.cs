using System.Globalization;
using System.Text;

namespace EdgeAgent;

/// <summary>
/// Minimal HL7 MLLP framing. An instrument sends a framed message; the agent
/// spools it and answers with an ACK. That ACK means the message is stored on
/// the agent's disk, not that the gateway has it.
/// </summary>
public static class Mllp
{
    public const byte StartByte = 0x0B;
    public const byte EndByte = 0x1C;
    public const byte CR = 0x0D;

    /// <summary>The largest accepted payload.</summary>
    public const int MaxFrame = 1 << 20;

    /// <summary>
    /// Reads one frame: 0x0B, the payload, 0x1C 0x0D. A clean end of input before
    /// a frame starts returns null. A missing start byte, a bad terminator or a
    /// payload over <paramref name="max"/> throw <see cref="FormatException"/>; an
    /// end of input inside a frame throws <see cref="EndOfStreamException"/>. The
    /// stream is read one byte at a time and never past the frame, so wrap a
    /// network stream in a <see cref="BufferedStream"/>.
    /// </summary>
    public static byte[]? ReadFrame(Stream r, int max)
    {
        int b = r.ReadByte();
        if (b < 0) return null;
        if (b != StartByte) throw new FormatException($"mllp: expected start byte 0x0B, got 0x{b:X2}");
        var payload = new MemoryStream();
        while (true)
        {
            b = r.ReadByte();
            if (b < 0) throw new EndOfStreamException("mllp: unexpected end of input inside a frame");
            if (b == EndByte)
            {
                int next = r.ReadByte();
                if (next < 0) throw new EndOfStreamException("mllp: unexpected end of input inside a frame");
                if (next != CR) throw new FormatException("mllp: end byte 0x1C not followed by 0x0D");
                return payload.ToArray();
            }
            if (payload.Length >= max) throw new FormatException($"mllp: frame larger than {max} bytes");
            payload.WriteByte((byte)b);
        }
    }

    private static string Field(string[] parts, int n) => n - 1 < parts.Length ? parts[n - 1] : "";

    private static string Component(string s, int n)
    {
        var c = s.Split('^');
        return n - 1 < c.Length ? c[n - 1] : "";
    }

    /// <summary>
    /// Builds a framed HL7 ACK for msg, shaped like the gateway's: sending and
    /// receiving application/facility swapped, MSH-9 ACK^&lt;event&gt;^ACK, then MSA.
    /// </summary>
    public static byte[] Ack(byte[] msg, string code, Func<DateTimeOffset>? clock = null)
    {
        var ts = (clock is null ? DateTimeOffset.UtcNow : clock()).UtcDateTime
            .ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var parts = Array.Empty<string>();
        // Latin-1 maps every byte to one char, so the fields come back byte for byte.
        var text = Encoding.Latin1.GetString(msg);
        if (text.StartsWith("MSH|", StringComparison.Ordinal))
        {
            var first = text;
            int i = first.IndexOfAny(new[] { '\r', '\n' });
            if (i >= 0) first = first[..i];
            parts = first.Split('|');
        }
        // parts[0] is "MSH", so MSH-n is parts[n-1].
        var evt = Component(Field(parts, 9), 2);
        if (evt.Length == 0) evt = "R01";
        var version = Component(Field(parts, 12), 1);
        if (version.Length == 0) version = "2.5.1";
        var control = Component(Field(parts, 10), 1);
        var body = string.Join("|", "MSH", "^~\\&", Field(parts, 5), Field(parts, 6), Field(parts, 3), Field(parts, 4),
                       ts, "", "ACK^" + evt + "^ACK", "ACK" + ts, "P", version) + "\r"
                   + string.Join("|", "MSA", code, control) + "\r";
        var bytes = Encoding.Latin1.GetBytes(body);
        var output = new byte[bytes.Length + 3];
        output[0] = StartByte;
        bytes.CopyTo(output, 1);
        output[^2] = EndByte;
        output[^1] = CR;
        return output;
    }
}
