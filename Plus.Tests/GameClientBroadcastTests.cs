using System.Runtime.InteropServices;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public class GameClientBroadcastTests
{
    [Fact]
    public void SingleBroadcastEncodesOncePerSharedEncoding()
    {
        var server = new FakeServer();
        var first = Revision(10, 20);
        var second = Revision(10, 21);
        var clients = new[] { Client(server, first), Client(server, second), Client(server, first), Client(server, second) };
        var sent = Capture(clients);
        var composer = new ByteComposer(10, 5);

        GameClient.SendBroadcast(composer, clients);

        Assert.Equal(2, composer.Count);
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 20, 5 }, sent[0].ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 21, 5 }, sent[1].ToArray());
        AssertSameArray(sent[0], sent[2]);
        AssertSameArray(sent[1], sent[3]);
    }

    [Fact]
    public void SingleBroadcastEncodesForEachClientWhenInjectorsApply()
    {
        var server = new FakeServer { Modify = packet => packet.WriteByte(7) };
        var revision = Revision(10, 20);
        var clients = new[] { Client(server, revision), Client(server, revision), Client(server, revision) };
        var sent = Capture(clients);
        var composer = new ByteComposer(10, 5);

        GameClient.SendBroadcast(composer, clients);

        Assert.Equal(3, composer.Count);
        Assert.Equal(3, sent.Count);
        Assert.All(sent.Values, bytes => Assert.Equal(new byte[] { 0, 0, 0, 4, 0, 20, 5, 7 }, bytes.ToArray()));
    }

    [Fact]
    public void SingleBroadcastEncodesAgainAfterARejectedEncoding()
    {
        var rejecting = new FakeServer { RejectModification = true };
        var accepting = new FakeServer();
        var revision = Revision(10, 20);
        var clients = new[] { Client(rejecting, revision), Client(accepting, revision) };
        var sent = Capture(clients);
        var composer = new ByteComposer(10, 5);

        GameClient.SendBroadcast(composer, clients);

        Assert.Equal(2, composer.Count);
        Assert.False(sent.ContainsKey(0));
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 20, 5 }, sent[1].ToArray());
    }

    [Fact]
    public void BatchBroadcastSendsEachClientTheLegacyConcatenation()
    {
        var server = new FakeServer();
        var first = Revision((10, 20), (11, 30));
        var second = Revision((10, 40), (11, 50));
        var clients = new[] { Client(server, first), Client(server, second), Client(server, first) };
        var sent = Capture(clients);
        var composers = new[] { new ByteComposer(10, 5), new ByteComposer(10, 6), new ByteComposer(11, 7) };

        GameClient.SendBroadcast(composers, clients);

        Assert.All(composers, composer => Assert.Equal(2, composer.Count));
        Assert.Equal(Legacy(clients[0], composers), sent[0].ToArray());
        Assert.Equal(Legacy(clients[1], composers), sent[1].ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 20, 5, 0, 0, 0, 3, 0, 20, 6, 0, 0, 0, 3, 0, 30, 7 }, sent[0].ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 40, 5, 0, 0, 0, 3, 0, 40, 6, 0, 0, 0, 3, 0, 50, 7 }, sent[1].ToArray());
        Assert.Equal(sent[0].ToArray(), sent[2].ToArray());
    }

    [Fact]
    public void BatchBroadcastEncodesForEachClientWhenInjectorsApply()
    {
        var firstServer = new FakeServer { Modify = packet => packet.WriteByte(7) };
        var secondServer = new FakeServer { Modify = packet => packet.WriteByte(8) };
        var revision = Revision((10, 20), (11, 30));
        var clients = new[] { Client(firstServer, revision), Client(secondServer, revision) };
        var sent = Capture(clients);
        var composers = new[] { new ByteComposer(10, 5), new ByteComposer(11, 6) };

        GameClient.SendBroadcast(composers, clients);

        Assert.All(composers, composer => Assert.Equal(2, composer.Count));
        Assert.Equal(new byte[] { 0, 0, 0, 4, 0, 20, 5, 7, 0, 0, 0, 4, 0, 30, 6, 7 }, sent[0].ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 4, 0, 20, 5, 8, 0, 0, 0, 4, 0, 30, 6, 8 }, sent[1].ToArray());
    }

    [Fact]
    public void BatchBroadcastWithOnePacketSendsTheSharedEncoding()
    {
        var server = new FakeServer();
        var revision = Revision(10, 20);
        var clients = new[] { Client(server, revision), Client(server, revision) };
        var sent = Capture(clients);
        var composer = new ByteComposer(10, 5);

        GameClient.SendBroadcast(new[] { composer }, clients);

        Assert.Equal(1, composer.Count);
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 20, 5 }, sent[0].ToArray());
        AssertSameArray(sent[0], sent[1]);
    }

    [Fact]
    public void BatchBroadcastSkipsAClientWithoutARevision()
    {
        var server = new FakeServer();
        var unready = Client(server, Revision(10, 20));
        unready.Revision = null;
        var ready = Client(server, Revision(10, 20));
        var clients = new[] { unready, ready };
        var sent = Capture(clients);

        GameClient.SendBroadcast(new[] { new ByteComposer(10, 5), new ByteComposer(10, 6) }, clients);

        Assert.False(sent.ContainsKey(0));
        Assert.Equal(new byte[] { 0, 0, 0, 3, 0, 20, 5, 0, 0, 0, 3, 0, 20, 6 }, sent[1].ToArray());
    }

    private static byte[] Legacy(GameClient client, IEnumerable<IServerPacket> composers)
    {
        var bytes = new List<byte>();
        var send = client.SendCallback;
        client.SendCallback = args => { bytes.AddRange(args.MemoryBuffer.ToArray()); return false; };

        foreach (var composer in composers) {
            client.Send(composer);
        }

        client.SendCallback = send;

        return bytes.ToArray();
    }

    private static void AssertSameArray(ReadOnlyMemory<byte> first, ReadOnlyMemory<byte> second)
    {
        Assert.True(MemoryMarshal.TryGetArray(first, out var firstArray));
        Assert.True(MemoryMarshal.TryGetArray(second, out var secondArray));
        Assert.Same(firstArray.Array, secondArray.Array);
    }

    private static Dictionary<int, ReadOnlyMemory<byte>> Capture(IReadOnlyList<GameClient> clients)
    {
        var sent = new Dictionary<int, ReadOnlyMemory<byte>>();

        for (var i = 0; i < clients.Count; i++) {
            var index = i;
            clients[i].SendCallback = args => { sent.Add(index, args.MemoryBuffer); return false; };
        }

        return sent;
    }

    private static Revision Revision(uint internalId, uint outgoingId) => Revision((internalId, outgoingId));

    private static Revision Revision(params (uint InternalId, uint OutgoingId)[] mapping) => new()
    {
        InternalIdToOutgoingIdMapping = mapping.ToDictionary(entry => entry.InternalId, entry => entry.OutgoingId)
    };

    private static readonly FlashPacketFactory Factory = new();

    private static FlashGameClient Client(FakeServer server, Revision revision) =>
        new(server, Factory, TestLogging.GameClient) { Revision = revision, DisconnectRequested = () => { } };

    private sealed class FakeServer : IGameServer
    {
        public Action<IOutgoingPacket>? Modify { get; init; }
        public bool RejectModification { get; init; }

        public bool Start() => true;
        public bool Stop() => true;
        public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet) => Task.CompletedTask;

        public bool ModifyOutgoingPacket(GameClient client, IOutgoingPacket packet)
        {
            Modify?.Invoke(packet);

            return !RejectModification;
        }

        public bool HasOutgoingPacketInjectors(uint messageId) => Modify != null;
    }

    private sealed class ByteComposer(uint messageId, byte value) : IServerPacket
    {
        public uint MessageId => messageId;
        public int Count { get; private set; }

        public void Compose(IOutgoingPacket packet)
        {
            Count++;
            packet.WriteByte(value);
        }
    }
}
