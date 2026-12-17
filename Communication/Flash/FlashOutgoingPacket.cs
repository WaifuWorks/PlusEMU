using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Microsoft.IO;
using Plus.HabboHotel.GameClients;

namespace Plus.Communication.Flash;

public class FlashOutgoingPacket : IOutgoingPacket
{
    private const int StackStringBytes = 512;

    private readonly RecyclableMemoryStream _stream;
    public int MessageId { get; set; }

    public FlashOutgoingPacket(RecyclableMemoryStream stream)
    {
        _stream = stream;
        _stream.Advance(6);
    }

    public ReadOnlyMemory<byte> Buffer => _stream.GetMemory();
    public void WriteByte(byte value) => _stream.WriteByte(value);

    public void WriteShort(short value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(short)];
        BinaryPrimitives.WriteInt16BigEndian(bytes, value);
        _stream.Write(bytes);
    }

    public void WriteInt(int value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        _stream.Write(bytes);
    }

    public void WriteUInt(uint value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        _stream.Write(bytes);
    }

    public void WriteInteger(int value) => WriteInt(value);
    public void WriteUInteger(uint value) => WriteUInt(value);

    public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);
    public void WriteBoolean(bool value) => WriteBool(value);

    public void WriteString(string value)
    {
        if (string.IsNullOrEmpty(value)) {
            WriteShort(0);

            return;
        }

        // A string over 65535 UTF-8 bytes does not fit its length prefix and is left out. Every UTF-16 unit encodes to at least one byte.
        if (value.Length > ushort.MaxValue) {
            return;
        }

        var maxBytes = Encoding.UTF8.GetMaxByteCount(value.Length);
        byte[]? rented = null;
        var buffer = maxBytes <= StackStringBytes ? stackalloc byte[StackStringBytes] : rented = ArrayPool<byte>.Shared.Rent(maxBytes);

        try {
            var length = Encoding.UTF8.GetBytes(value, buffer);

            if (length <= ushort.MaxValue) {
                WriteShort((short)length);
                _stream.Write(buffer[..length]);
            }
        }
        finally {
            if (rented != null) {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    public void WriteBytes(ReadOnlySpan<byte> value) => _stream.Write(value);

    public void WriteDouble(double value)
    {
        Span<byte> bytes = stackalloc byte[sizeof(double)];
        BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
        _stream.Write(bytes);
    }
}
