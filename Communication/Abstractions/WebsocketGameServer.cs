using Microsoft.Extensions.Options;
using NetCoreServer;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.HabboHotel.GameClients;
using Microsoft.Extensions.Logging;

namespace Plus.Communication.Abstractions;

public abstract class WebsocketGameServer<TGameServerOptions> : WsServer, IGameServer
    where TGameServerOptions : class, IGameServerOptions
{
    private readonly IGameClientFactory<WsSessionProxy, WsServer> _clientFactory;
    private readonly IPacketManager _packetManager;
    private readonly Dictionary<uint, IIncomingPacketInjector[]> _incomingInjectors;
    private readonly Dictionary<uint, IOutgoingPacketInjector[]> _outgoingInjectors;
    private readonly ILogger _logger;

    protected WebsocketGameServer(IOptions<TGameServerOptions> options,
        IGameClientFactory<WsSessionProxy, WsServer> clientFactory,
        IPacketManager packetManager,
        IEnumerable<IIncomingPacketInjector> incomingInjectors,
        IEnumerable<IOutgoingPacketInjector> outgoingInjectors, ILogger logger) : base(options.Value.Hostname,
        options.Value.Port)
    {
        _clientFactory = clientFactory;
        _packetManager = packetManager;
        _logger = logger;
        _incomingInjectors = incomingInjectors.GroupBy(x => x.MessageId).ToDictionary(x => x.Key, x => x.ToArray());
        _outgoingInjectors = outgoingInjectors.GroupBy(x => x.MessageId).ToDictionary(x => x.Key, x => x.ToArray());
        Admission = new(options.Value, TimeProvider.System, logger);
        // Packets sent in the same tick (a rider's and its horse's roller slides) must not wait for an ACK.
        OptionNoDelay = true;
    }

    internal ConnectionAdmission Admission { get; }

    protected override WsSession CreateSession() => _clientFactory.Create(this);

    public Task PacketReceived(GameClient client, uint messageId, IIncomingPacket packet)
    {
        packet.MessageId = messageId;

        if (_incomingInjectors.TryGetValue(messageId, out var injectors) && !ModifyIncomingPacket(injectors, client, packet)) {
            return Task.CompletedTask;
        }

        packet.Stream.Position = 0;

        return _packetManager.TryExecutePacket(client, messageId, packet);
    }

    public bool ModifyOutgoingPacket(GameClient client, IOutgoingPacket packet) =>
        !_outgoingInjectors.TryGetValue((uint)packet.MessageId, out var injectors) || ModifyOutgoingPacket(injectors, client, packet);

    public bool HasOutgoingPacketInjectors(uint messageId) => _outgoingInjectors.ContainsKey(messageId);

    // Kept apart from the public methods so a packet without injectors allocates no closure.
    private bool ModifyIncomingPacket(IIncomingPacketInjector[] injectors, GameClient client, IIncomingPacket packet) =>
        InvokeInjectors(injectors, packet.MessageId, injector => injector.ModifyIncomingPacket(this, client, packet));

    private bool ModifyOutgoingPacket(IOutgoingPacketInjector[] injectors, GameClient client, IOutgoingPacket packet) =>
        InvokeInjectors(injectors, (uint)packet.MessageId, injector => injector.ModifyOutgoingPacket(this, client, packet));

    private bool InvokeInjectors<T>(T[] matches, uint messageId, Action<T> invoke)
    {
        foreach (var injector in matches) {
            try {
                invoke(injector);
            }
            catch (Exception exception) {
                _logger.LogError(exception, "Packet injector {InjectorType} failed for message {MessageId}; packet aborted", injector!.GetType().Name, messageId);

                return false;
            }
        }

        return true;
    }
}
