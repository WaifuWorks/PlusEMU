using Plus.Communication.Encryption.Crypto.Prng;
using Xunit;

namespace Plus.Tests;

public class Arc4ParityTests
{
    private static readonly byte[] Key = [0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x10, 0x32];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(64 * 1024)]
    public void TransformMatchesNextByteByByte(int length)
    {
        var payload = Payload(length, 1);
        var expected = payload.ToArray();
        var reference = new Arc4(Key);

        for (var k = 0; k < expected.Length; k++) {
            expected[k] ^= reference.Next();
        }

        new Arc4(Key).Transform(payload);

        Assert.Equal(expected, payload);
    }

    [Fact]
    public void StateCarriesAcrossTransformAndNextCalls()
    {
        var cipher = new Arc4(Key);
        var reference = new Arc4(Key);
        var random = new Random(7);

        for (var round = 0; round < 200; round++) {
            var chunk = Payload(random.Next(0, 600), round);
            var expected = chunk.ToArray();

            for (var k = 0; k < expected.Length; k++) {
                expected[k] ^= reference.Next();
            }

            cipher.Transform(chunk);
            Assert.Equal(expected, chunk);
            Assert.Equal(reference.Next(), cipher.Next());
        }
    }

    [Fact]
    public void KnownKeystreamIsUnchanged()
    {
        // RC4 with the key "Key" encrypts "Plaintext" to BBF316E8D940AF0AD3.
        var data = "Plaintext"u8.ToArray();

        new Arc4("Key"u8.ToArray()).Transform(data);

        Assert.Equal(Convert.FromHexString("BBF316E8D940AF0AD3"), data);
    }

    [Fact]
    public void EncryptThenDecryptRestoresThePayload()
    {
        var payload = Payload(1000, 3);
        var copy = payload.ToArray();

        new Arc4(Key).Encrypt(ref copy);
        Assert.NotEqual(payload, copy);
        new Arc4(Key).Decrypt(ref copy);

        Assert.Equal(payload, copy);
    }

    private static byte[] Payload(int length, int seed)
    {
        var payload = new byte[length];
        new Random(seed).NextBytes(payload);

        return payload;
    }
}
