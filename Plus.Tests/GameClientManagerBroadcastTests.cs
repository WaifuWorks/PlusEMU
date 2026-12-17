using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Permissions;
using Plus.HabboHotel.Users;
using Xunit;

namespace Plus.Tests;

public class GameClientManagerBroadcastTests
{
    private static readonly FlashPacketFactory Factory = new();
    private static readonly Revision SharedRevision = new() { InternalIdToOutgoingIdMapping = new Dictionary<uint, uint> { [10] = 20 } };

    [Fact]
    public void SendPacketReachesEveryLoggedInClientAndEncodesOnce()
    {
        var manager = new GameClientManager(null!, null!);
        var sent = new List<int>();
        Register(manager, sent, 1);
        Register(manager, sent, 2, PermissionKeys.StaffReceiveAlerts);
        RegisterWithoutHabbo(manager, sent, 3);
        var composer = new CountingComposer();

        manager.SendPacket(composer);

        Assert.Equal(1, composer.Count);
        Assert.Equal(new[] { 1, 2 }, sent.Order());
    }

    [Fact]
    public void SendPacketWithAPermissionReachesOnlyHoldersOfIt()
    {
        var manager = new GameClientManager(null!, null!);
        var sent = new List<int>();
        Register(manager, sent, 1);
        Register(manager, sent, 2, PermissionKeys.StaffReceiveAlerts);
        RegisterWithoutHabbo(manager, sent, 3);

        manager.SendPacket(new CountingComposer(), new PermissionDefinition(PermissionKeys.StaffReceiveAlerts, "staff", "alerts"));

        Assert.Equal(new[] { 2 }, sent);
    }

    [Fact]
    public void StaffAlertReachesStaffExceptTheExcludedUser()
    {
        var manager = new GameClientManager(null!, null!);
        var sent = new List<int>();
        Register(manager, sent, 1);
        Register(manager, sent, 2, PermissionKeys.StaffReceiveAlerts);
        Register(manager, sent, 4, PermissionKeys.StaffReceiveAlerts);
        RegisterWithoutHabbo(manager, sent, 3);
        var composer = new CountingComposer();

        manager.StaffAlert(composer, exclude: 4);

        Assert.Equal(new[] { 2 }, sent);
        Assert.Equal(1, composer.Count);

        sent.Clear();
        manager.StaffAlert(new CountingComposer());

        Assert.Equal(new[] { 2, 4 }, sent.Order());
    }

    private static void Register(GameClientManager manager, List<int> sent, int userId, params string[] permissions)
    {
        var client = Client(sent, userId);
        client.SetHabbo(new Habbo
        {
            Id = userId,
            Username = $"user{userId}",
            Access = UserAccess.Create([], permissions.Select(key => new UserPermissionOverride(key, false)))
        });
        manager.RegisterClient(client, userId, $"user{userId}");
    }

    private static void RegisterWithoutHabbo(GameClientManager manager, List<int> sent, int userId) =>
        manager.RegisterClient(Client(sent, userId), userId, $"user{userId}");

    private static FlashGameClient Client(List<int> sent, int userId) =>
        new(TestGameServer.Instance, Factory, TestLogging.GameClient)
        {
            Id = Guid.NewGuid(),
            Revision = SharedRevision,
            DisconnectRequested = () => { },
            SendCallback = _ => { sent.Add(userId); return false; }
        };

    private sealed class CountingComposer : IServerPacket
    {
        public uint MessageId => 10;
        public int Count { get; private set; }

        public void Compose(IOutgoingPacket packet)
        {
            Count++;
            packet.WriteByte(5);
        }
    }
}
