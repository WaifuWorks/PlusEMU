using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plus.Communication.Flash;
using Plus.Communication.Nitro;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Xunit;

namespace Plus.Tests;

public sealed class GameServerInjectorTests
{
    public static TheoryData<string> Servers() => new() { "flash", "nitro" };

    [Theory]
    [MemberData(nameof(Servers))]
    public void OutgoingInjectorsRunOnlyForTheirMessage(string kind)
    {
        var injector = new OutgoingInjector(222);
        var (server, _) = NewServer(kind, [], [injector]);
        var client = NewClient();

        Assert.True(server.ModifyOutgoingPacket(client, Outgoing(333)));
        Assert.Empty(injector.Calls);

        var packet = Outgoing(222);
        Assert.True(server.ModifyOutgoingPacket(client, packet));
        var call = Assert.Single(injector.Calls);
        Assert.Same(server, call.Server);
        Assert.Same(client, call.Client);
        Assert.Same(packet, call.Packet);
        Assert.True(server.HasOutgoingPacketInjectors(222));
        Assert.False(server.HasOutgoingPacketInjectors(333));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public void AFailingOutgoingInjectorAbortsThePacket(string kind)
    {
        var (server, _) = NewServer(kind, [], [new OutgoingInjector(222) { Fails = true }]);

        Assert.False(server.ModifyOutgoingPacket(NewClient(), Outgoing(222)));
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task IncomingInjectorsRunOnlyForTheirMessageBeforeTheHandler(string kind)
    {
        var injector = new IncomingInjector(1000);
        var (server, manager) = NewServer(kind, [injector], []);
        var client = NewClient();

        var other = Incoming();
        await server.PacketReceived(client, 2000, other);
        Assert.Empty(injector.Calls);
        Assert.Equal(2000u, other.MessageId);

        var packet = Incoming();
        await server.PacketReceived(client, 1000, packet);
        var call = Assert.Single(injector.Calls);
        Assert.Same(server, call.Server);
        Assert.Same(client, call.Client);
        Assert.Same(packet, call.Packet);
        Assert.Equal(1000u, packet.MessageId);
        Assert.Equal(0, packet.Stream.Position);
        Assert.Equal(new (uint, IIncomingPacket)[] { (2000u, other), (1000u, packet) }, manager.Executed);
    }

    [Theory]
    [MemberData(nameof(Servers))]
    public async Task AFailingIncomingInjectorSkipsTheHandler(string kind)
    {
        var (server, manager) = NewServer(kind, [new IncomingInjector(1000) { Fails = true }], []);

        await server.PacketReceived(NewClient(), 1000, Incoming());

        Assert.Empty(manager.Executed);
    }

    private static (IGameServer Server, RecordingPacketManager Manager) NewServer(string kind, IIncomingPacketInjector[] incoming, IOutgoingPacketInjector[] outgoing)
    {
        var manager = new RecordingPacketManager();
        var revisions = CatalogSnapshotTestSupport.Proxy<IRevisionsCache>((_, _) => null);
        IGameServer server = kind == "flash"
            ? new FlashServer(Options.Create(new FlashServerConfiguration { Hostname = "127.0.0.1", Port = 0 }),
                new FlashClientFactory(new FlashPacketFactory(), revisions, TestLogging.GameClient, TimeProvider.System), manager, incoming, outgoing,
                NullLogger<FlashServer>.Instance)
            : new NitroServer(Options.Create(new NitroServerConfiguration { Hostname = "127.0.0.1", Port = 0 }),
                new NitroClientFactory(new FlashPacketFactory(), revisions, TestLogging.GameClient, TimeProvider.System), manager, incoming, outgoing,
                NullLogger<NitroServer>.Instance);

        return (server, manager);
    }

    private static FlashGameClient NewClient() => new(TestGameServer.Instance, new FlashPacketFactory(), TestLogging.GameClient) { Revision = new Revision() };

    private static FlashOutgoingPacket Outgoing(int messageId) => new(PlusMemoryStream.GetStream()) { MessageId = messageId };

    private static FlashIncomingPacket Incoming()
    {
        var packet = new FlashIncomingPacket { Buffer = new byte[] { 0, 0, 0, 1 } };
        packet.ReadInt();

        return packet;
    }

    private sealed class OutgoingInjector(uint messageId) : IOutgoingPacketInjector
    {
        public uint MessageId => messageId;
        public bool Fails { get; init; }
        public List<(IGameServer Server, GameClient Client, IOutgoingPacket Packet)> Calls { get; } = [];

        public void ModifyOutgoingPacket(IGameServer server, GameClient session, IOutgoingPacket packet)
        {
            Calls.Add((server, session, packet));

            if (Fails) {
                throw new InvalidOperationException("Injector failed.");
            }
        }
    }

    private sealed class IncomingInjector(uint messageId) : IIncomingPacketInjector
    {
        public uint MessageId => messageId;
        public bool Fails { get; init; }
        public List<(IGameServer Server, GameClient Client, IIncomingPacket Packet)> Calls { get; } = [];

        public void ModifyIncomingPacket(IGameServer server, GameClient session, IIncomingPacket packet)
        {
            Calls.Add((server, session, packet));

            if (Fails) {
                throw new InvalidOperationException("Injector failed.");
            }
        }
    }

    private sealed class RecordingPacketManager : IPacketManager
    {
        public List<(uint MessageId, IIncomingPacket Packet)> Executed { get; } = [];

        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet)
        {
            Executed.Add((messageId, packet));

            return Task.CompletedTask;
        }
    }
}
