using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.IO;
using Plus.Communication.Flash;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class FlashOutgoingPacketParityTests
{
    public static TheoryData<string?> Strings()
    {
        var data = new TheoryData<string?>
        {
            null,
            "",
            "a",
            "Hello there, this is a normal chat line.",
            "\u00e9\u00e8\u00ea \u4e2d\u6587 \u0410\u0411",
            "\ud83d\ude00 smile \ud83d\udc4d",
            "lone \ud800 high and \udc00 low",
            "trailing \ud83d",
            "nul\0inside",
            new string('x', 511),
            new string('x', 512),
            new string('x', 513),
            new string('\u00e9', 170),
            new string('\u00e9', 171),
            new string('\u4e2d', 2000),
            new string('a', ushort.MaxValue),
            new string('a', ushort.MaxValue + 1),
            new string('\u00e9', 32767),
            new string('\u00e9', 32768),
            new string('\u4e2d', 21845),
            new string('\u4e2d', 21846),
            new string('a', 200_000)
        };

        return data;
    }

    [Theory]
    [MemberData(nameof(Strings))]
    public void StringsAreWrittenByteForByteAsBefore(string? value)
    {
        Assert.Equal(Legacy(packet => packet.WriteString(value!)), Current(packet => packet.WriteString(value!)));
    }

    [Fact]
    public void NumbersAreWrittenByteForByteAsBefore()
    {
        short[] shorts = [0, 1, -1, 255, 256, short.MinValue, short.MaxValue, 0x1234];
        int[] ints = [0, 1, -1, 255, 256, 65535, 65536, int.MinValue, int.MaxValue, 0x12345678];
        uint[] uints = [0, 1, 255, uint.MaxValue, 0x80000000, 0x12345678];
        double[] doubles = [0, -0.0, 1, -1, 0.5, 1.73125, double.Epsilon, double.MaxValue, double.MinValue, double.NaN, double.PositiveInfinity,
            double.NegativeInfinity, BitConverter.Int64BitsToDouble(0x7FF4000000000001), Math.PI];

        void Write(IOutgoingPacket packet)
        {
            foreach (var value in shorts) {
                packet.WriteShort(value);
            }

            foreach (var value in ints) {
                packet.WriteInt(value);
                packet.WriteInteger(value);
            }

            foreach (var value in uints) {
                packet.WriteUInt(value);
                packet.WriteUInteger(value);
            }

            foreach (var value in doubles) {
                packet.WriteDouble(value);
            }

            packet.WriteBool(true);
            packet.WriteBoolean(false);
            packet.WriteByte((byte)0xAB);
        }

        Assert.Equal(Legacy(packet => Write(packet)), Current(packet => Write(packet)));
    }

    [Fact]
    public void MixedPacketMatchesTheOldEncoderAcrossBlockBoundaries()
    {
        var random = new Random(1234);
        var steps = new List<Action<IOutgoingPacket>>();

        for (var i = 0; i < 20_000; i++) {
            switch (random.Next(5)) {
                case 0: {
                        var value = random.Next(int.MinValue, int.MaxValue);
                        steps.Add(packet => packet.WriteInteger(value));
                        break;
                    }
                case 1: {
                        var value = (short)random.Next(short.MinValue, short.MaxValue);
                        steps.Add(packet => packet.WriteShort(value));
                        break;
                    }
                case 2: {
                        var value = random.NextDouble() * 100;
                        steps.Add(packet => packet.WriteDouble(value));
                        break;
                    }
                case 3: {
                        var value = new string((char)random.Next(32, 0x3000), random.Next(0, 80));
                        steps.Add(packet => packet.WriteString(value));
                        break;
                    }
                default: {
                        var value = random.Next(2) == 1;
                        steps.Add(packet => packet.WriteBoolean(value));
                        break;
                    }
            }
        }

        Assert.Equal(Legacy(packet => steps.ForEach(step => step(packet))), Current(packet => steps.ForEach(step => step(packet))));
    }

    private static byte[] Current(Action<IOutgoingPacket> write)
    {
        using var stream = PlusMemoryStream.GetStream();
        write(new FlashOutgoingPacket(stream));

        return Body(stream);
    }

    private static byte[] Legacy(Action<IOutgoingPacket> write)
    {
        using var stream = PlusMemoryStream.GetStream();
        write(new LegacyFlashOutgoingPacket(stream));

        return Body(stream);
    }

    // The first six bytes are reserved for the header, which the client writes over them after composing.
    private static byte[] Body(RecyclableMemoryStream stream) => stream.ToArray()[6..];

    // A plain reference encoder; FlashOutgoingPacket must write the same bytes.
    private sealed class LegacyFlashOutgoingPacket : IOutgoingPacket
    {
        private readonly RecyclableMemoryStream _stream;
        public int MessageId { get; set; }
        public ReadOnlyMemory<byte> Buffer => _stream.GetMemory();

        public LegacyFlashOutgoingPacket(RecyclableMemoryStream stream)
        {
            _stream = stream;
            _stream.Advance(6);
        }

        public void WriteByte(byte value) => _stream.WriteByte(value);

        public void WriteShort(short value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(sizeof(short));
            var span = buffer.AsSpan();

            if (BitConverter.IsLittleEndian) {
                value = BinaryPrimitives.ReverseEndianness(value);
            }

            MemoryMarshal.Write(span, in value);
            _stream.Write(span.Slice(0, sizeof(short)));
            ArrayPool<byte>.Shared.Return(buffer);
        }

        public void WriteInt(int value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(sizeof(int));
            var span = buffer.AsSpan();

            if (BitConverter.IsLittleEndian) {
                value = BinaryPrimitives.ReverseEndianness(value);
            }

            MemoryMarshal.Write(span, in value);
            _stream.Write(span.Slice(0, sizeof(int)));
            ArrayPool<byte>.Shared.Return(buffer);
        }

        public void WriteUInt(uint value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(sizeof(uint));
            var span = buffer.AsSpan();

            if (BitConverter.IsLittleEndian) {
                value = BinaryPrimitives.ReverseEndianness(value);
            }

            MemoryMarshal.Write(span, in value);
            _stream.Write(span.Slice(0, sizeof(uint)));
            ArrayPool<byte>.Shared.Return(buffer);
        }

        public void WriteInteger(int value) => WriteInt(value);
        public void WriteUInteger(uint value) => WriteUInt(value);
        public void WriteBool(bool value) => WriteByte(value ? (byte)1 : (byte)0);
        public void WriteBoolean(bool value) => WriteBool(value);

        public void WriteString(string value)
        {
            var buffer = !string.IsNullOrEmpty(value) ? Encoding.UTF8.GetBytes(value) : Array.Empty<byte>();

            if (buffer.Length <= ushort.MaxValue) {
                WriteShort((short)buffer.Length);

                if (buffer.Length > 0) {
                    _stream.Write(buffer, 0, buffer.Length);
                }
            }
        }

        public void WriteDouble(double value)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(sizeof(double));
            var span = buffer.AsSpan();

            if (BitConverter.IsLittleEndian) {
                var dSpan = new Span<byte>(BitConverter.GetBytes(value));
                dSpan.Reverse();
                value = BitConverter.ToDouble(dSpan);
            }

            MemoryMarshal.Write(span, in value);
            _stream.Write(span.Slice(0, sizeof(double)));
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
