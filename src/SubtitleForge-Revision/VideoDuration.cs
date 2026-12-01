using System.Buffers.Binary;
using System.IO;

namespace SubtitleForge;

internal static class VideoDuration
{
    public static long? ReadMp4Milliseconds(string path)
    {
        if (!Path.GetExtension(path).Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(path).Equals(".mov", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(path).Equals(".m4v", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            using var input = File.OpenRead(path);
            if (FindAtom(input, input.Length, "moov"u8) is not { } movie ||
                FindAtom(input, movie.End, "mvhd"u8) is not { } header)
                return null;

            Span<byte> data = stackalloc byte[32];
            if (header.End - input.Position < 20)
                return null;
            input.ReadExactly(data[..20]);
            uint scale;
            ulong duration;
            if (data[0] == 0)
            {
                scale = BinaryPrimitives.ReadUInt32BigEndian(data[12..]);
                duration = BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
                if (duration == uint.MaxValue)
                    return null;
            }
            else if (data[0] == 1 && header.End - input.Position >= 12)
            {
                input.ReadExactly(data[20..]);
                scale = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
                duration = BinaryPrimitives.ReadUInt64BigEndian(data[24..]);
            }
            else
                return null;
            double milliseconds = scale == 0 ? 0 : duration * 1000.0 / scale;
            return milliseconds is >= 1 and <= 3600000000000 ? (long)Math.Round(milliseconds) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (long End, long DataStart)? FindAtom(Stream input, long limit, ReadOnlySpan<byte> type)
    {
        Span<byte> header = stackalloc byte[8];
        Span<byte> extended = stackalloc byte[8];
        while (limit - input.Position >= 8)
        {
            long start = input.Position;
            input.ReadExactly(header);
            ulong size = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (size == 1)
            {
                if (limit - input.Position < 8)
                    return null;
                input.ReadExactly(extended);
                size = BinaryPrimitives.ReadUInt64BigEndian(extended);
            }
            else if (size == 0)
                size = (ulong)(limit - start);
            if (size < (ulong)(input.Position - start) || size > (ulong)(limit - start))
                return null;
            var end = start + (long)size;
            if (header[4..].SequenceEqual(type))
                return (end, input.Position);
            input.Position = end;
        }
        return null;
    }
}
