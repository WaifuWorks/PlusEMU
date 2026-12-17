using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using NetCoreServer;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Xunit;
using TcpClient = System.Net.Sockets.TcpClient;

namespace Plus.Tests;

public sealed class GameClientSendPathTests
{
    private static readonly Revision Revision = new()
    {
        InternalIdToOutgoingIdMapping = new Dictionary<uint, uint>
        {
            [ServerPacketHeader.ChatComposer] = 222,
            [ServerPacketHeader.ShoutComposer] = 333,
            [ServerPacketHeader.WhisperComposer] = 444
        }
    };

    [Fact]
    public void ACopyingTransportGetsTheSameBytesWithoutEventArgs()
    {
        var chat = new ChatComposer(1, "Hello there é中", 0, 2, 3);
        var expected = Capture(NewClient(), client => client.Send(chat));
        var copying = NewClient();
        var copied = new List<byte[]>();
        copying.SendCallback = _ => throw new InvalidOperationException("A copying transport takes no event args");
        copying.SendCopyCallback = buffer => copied.Add(buffer.ToArray());

        copying.Send(chat);

        Assert.Equal(expected, Assert.Single(copied));
    }

    [Fact]
    public void ACopyingTransportGetsEncryptedBytesOnceLegacyCryptoIsOn()
    {
        var key = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        var chat = new ChatComposer(1, "secret", 0, 2, 3);
        var plain = Capture(NewClient(), client => client.Send(chat));
        var socket = NewClient();
        socket.ActivateLegacyCrypto(key);
        var expected = Capture(socket, client => { client.Send(chat); client.Send(chat); });
        var copying = NewClient();
        copying.ActivateLegacyCrypto(key);
        var copied = new List<byte>();
        copying.SendCopyCallback = buffer => copied.AddRange(buffer.ToArray());

        copying.Send(chat);
        copying.Send(chat);

        Assert.Equal(expected, copied.ToArray());
        Assert.NotEqual(plain, expected[..plain.Length]);
    }

    [Fact]
    public void PacketsSentTogetherGoOutInOneWriteInOrder()
    {
        IServerPacket[] packets = [new ChatComposer(1, "one", 0, 2, 3), new ShoutComposer(1, "two", 0, 2, 3), new WhisperComposer(1, "three", 0, 2, 3)];
        var expected = packets.SelectMany(packet => Capture(NewClient(), client => client.Send(packet))).ToArray();
        var writes = new List<byte[]>();
        var client = NewClient();
        client.SendCallback = args => { writes.Add(args.MemoryBuffer.ToArray()); return false; };

        GameClient.SendBroadcast(packets, [client]);

        Assert.Equal(expected, Assert.Single(writes));
    }

    [Fact]
    public void AnEncodeInsideAnotherEncodeKeepsBothPacketsWhole()
    {
        var inner = NewClient();
        var innerBytes = new List<byte[]>();
        inner.SendCallback = args => { innerBytes.Add(args.MemoryBuffer.ToArray()); return false; };
        var chat = new ChatComposer(5, "inner packet", 0, 2, 3);
        var nested = new NestedComposer(() => inner.Send(chat), "outer packet");
        var expectedOuter = Capture(NewClient(), client => client.Send(new NestedComposer(() => { }, "outer packet")));
        var expectedInner = Capture(NewClient(), client => client.Send(chat));

        var outer = Capture(NewClient(), client => client.Send(nested));

        Assert.Equal(expectedOuter, outer);
        Assert.Equal(expectedInner, Assert.Single(innerBytes));
    }

    [Fact]
    public void APacketLargerThanOnePoolBlockLeavesLaterPacketsIntact()
    {
        var large = new LargeComposer(40);
        var chat = new ChatComposer(1, "after the large packet", 0, 2, 3);
        var expected = Capture(NewClient(), client => client.Send(chat));
        var client = NewClient();
        var sent = new List<byte[]>();
        client.SendCallback = args => { sent.Add(args.MemoryBuffer.ToArray()); return false; };

        client.Send(chat);
        client.Send(large);
        client.Send(chat);

        Assert.Equal(3, sent.Count);
        Assert.Equal(expected, sent[0]);
        Assert.Equal(4 + 2 + 40 * (2 + 4096), sent[1].Length);
        Assert.Equal(expected, sent[2]);
    }

    [Fact]
    public async Task AWebSocketSessionSendsEachPacketAsOneBinaryFrame()
    {
        var client = NewClient();
        using var server = new ProxyServer(client);
        Assert.True(server.Start());
        using var tcp = await Connect(server);
        var stream = tcp.GetStream();
        var chat = new ChatComposer(1, "Hello over WebSocket", 0, 2, 3);
        var expected = Capture(NewClient(), other => other.Send(chat));

        Assert.NotNull(client.SendCopyCallback);
        client.Send(chat);

        Assert.Equal(new byte[] { 0x82, (byte)expected.Length }, await ReadExactly(stream, 2));
        Assert.Equal(expected, await ReadExactly(stream, expected.Length));

        server.Stop();
    }

    private static FlashGameClient NewClient() => new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient) { Revision = Revision };

    private static byte[] Capture(FlashGameClient client, Action<FlashGameClient> send)
    {
        var bytes = new List<byte>();
        client.SendCallback = args => { bytes.AddRange(args.MemoryBuffer.ToArray()); return false; };
        send(client);

        return bytes.ToArray();
    }

    private static async Task<TcpClient> Connect(WsServer server)
    {
        var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)server.Endpoint).Port);
        var stream = tcp.GetStream();
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        var request = "GET / HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                      $"Sec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        var response = new StringBuilder();
        var one = new byte[1];

        while (!response.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal)) {
            Assert.Equal(1, await stream.ReadAsync(one).AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            response.Append((char)one[0]);
        }

        Assert.StartsWith("HTTP/1.1 101", response.ToString());

        return tcp;
    }

    private static async Task<byte[]> ReadExactly(NetworkStream stream, int count)
    {
        var buffer = new byte[count];
        await stream.ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        return buffer;
    }

    private sealed class ProxyServer(FlashGameClient client) : WsServer(IPAddress.Loopback, 0)
    {
        protected override WsSession CreateSession() => new WsSessionProxy(this, client);
    }

    private sealed class NestedComposer(Action duringCompose, string text) : IServerPacket
    {
        public uint MessageId => ServerPacketHeader.ShoutComposer;

        public void Compose(IOutgoingPacket packet)
        {
            packet.WriteInteger(7);
            duringCompose();
            packet.WriteString(text);
        }
    }

    private sealed class LargeComposer(int strings) : IServerPacket
    {
        public uint MessageId => ServerPacketHeader.WhisperComposer;

        public void Compose(IOutgoingPacket packet)
        {
            for (var i = 0; i < strings; i++) {
                packet.WriteString(new string((char)('a' + i % 26), 4096));
            }
        }
    }
}
