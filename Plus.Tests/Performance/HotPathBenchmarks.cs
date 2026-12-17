using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Plus.Communication.Flash;
using Plus.Communication.Packets;
using Plus.Communication.Packets.Outgoing;
using Plus.Communication.Packets.Outgoing.Rooms.Chat;
using Plus.Communication.Packets.Outgoing.Rooms.Engine;
using Plus.Communication.Revisions;
using Plus.HabboHotel.GameClients;
using Plus.HabboHotel.Rooms;
using Plus.HabboHotel.Rooms.Chat.Filter;
using Plus.Utilities;
using Xunit;

namespace Plus.Tests.Performance;

public class HotPathBenchmarks
{
    [Fact]
    public void MeasureHotPaths()
    {
        var output = Environment.GetEnvironmentVariable("PLUSEMU_HOTPATH_BENCHMARK");

        if (string.IsNullOrEmpty(output)) {
            return;
        }

        var results = new List<string> { $"Runtime: {Environment.Version}; OS: {Environment.OSVersion}" };
        var chat = new ChatComposer(1, "Hello there, this is a normal chat line with some words.", 0, 0, 2);
        var fixture = RoomPerformanceFixture.Create(0, 50);
        var update = new UserUpdateComposer(RoomUserStatusSnapshot.Capture(fixture.Users));
        var server = new FlashServer(Options.Create(new FlashServerConfiguration { Hostname = "127.0.0.1", Port = 0 }),
            new FlashClientFactory(new FlashPacketFactory(), CatalogSnapshotTestSupport.Proxy<IRevisionsCache>((_, _) => null), TestLogging.GameClient, TimeProvider.System),
            new NoopPacketManager(), [], [], NullLogger<FlashServer>.Instance);
        var revision = new Revision
        {
            IncomingIdToInternalIdMapping = new Dictionary<uint, uint> { [1000] = 1 },
            InternalIdToOutgoingIdMapping = new Dictionary<uint, uint>
            {
                [ServerPacketHeader.UserUpdateComposer] = 111,
                [ServerPacketHeader.ChatComposer] = 222
            }
        };
        var sender = new FlashGameClient(server, new FlashPacketFactory(), TestLogging.GameClient) { Revision = revision, SendCallback = _ => false };
        var chunk = Frames(20);
        var receiver = new FlashGameClient(server, new FlashPacketFactory(), TestLogging.GameClient) { Revision = revision, SendCallback = _ => false };
        receiver.OnReceived(chunk, 0, chunk.Length);

        Measure("Compose ChatComposer", 200_000, () =>
        {
            using var stream = PlusMemoryStream.GetStream();
            chat.Compose(new FlashOutgoingPacket(stream));
        });
        Measure("Compose UserUpdate, 50 users", 20_000, () =>
        {
            using var stream = PlusMemoryStream.GetStream();
            update.Compose(new FlashOutgoingPacket(stream));
        });
        Measure("GameClient.Send ChatComposer, TCP client", 200_000, () => sender.Send(chat));
        Measure("Room.SendPacket ChatComposer, 50 TCP viewers", 20_000, () => fixture.Room.SendPacket(chat));
        Measure("Receive one chunk of 20 framed packets", 50_000, () => receiver.OnReceived(chunk, 0, chunk.Length));
        Measure("Room.SendPacket UserUpdate(50), 50 TCP viewers", 5_000, () => fixture.Room.SendPacket(update));

        var webSocket = RoomPerformanceFixture.Create(0, 50);

        foreach (var client in webSocket.Clients) {
            AttachWebSocketLikeTransport(client);
        }

        var webSocketSender = new FlashGameClient(server, new FlashPacketFactory(), TestLogging.GameClient) { Revision = revision };
        AttachWebSocketLikeTransport(webSocketSender);
        Measure("GameClient.Send ChatComposer, WebSocket client", 200_000, () => webSocketSender.Send(chat));
        Measure("Room.SendPacket ChatComposer, 50 WebSocket viewers", 20_000, () => webSocket.Room.SendPacket(chat));
        Measure("PlusMemoryStream get + dispose", 200_000, () => PlusMemoryStream.GetStream().Dispose());
        Measure("SocketAsyncEventArgs create + dispose, paid per TCP send", 200_000, () =>
        {
            var args = new SocketAsyncEventArgs();
            args.SetBuffer(chunk.AsMemory());
            args.Dispose();
        });

        var filter = Filter(200);
        Measure("WordFilter.CheckMessage, 200 filters, clean line", 50_000, () => GC.KeepAlive(filter.CheckMessage("hello there how are you doing today in this room")));
        Measure("WordFilter.CheckMessage, 200 filters, one hit", 50_000, () => GC.KeepAlive(filter.CheckMessage("hello there word7 how are you doing today")));
        Measure("WordFilter.CheckBannedWords, 200 filters", 50_000, () => GC.KeepAlive(filter.CheckBannedWords("hello there how are you doing today in this room")));
        Measure("WordFilter.IsFiltered, 200 filters", 50_000, () => GC.KeepAlive(filter.IsFiltered("hello there how are you doing today in this room")));

        Measure("GetRoomUserByHabbo(id), 50 users, miss", 200_000, () => GC.KeepAlive(fixture.Manager.GetRoomUserByHabbo(9999)));
        Measure("SerializeStatusUpdates, 50 idle users", 200_000, fixture.Manager.SerializeStatusUpdates);
        Measure("RoomUserManager.OnCycle, 50 idle users", 100_000, fixture.Manager.OnCycle);
        Measure("Gamemap.SquareHasUsers, empty tile", 1_000_000, () => GC.KeepAlive(fixture.Map.SquareHasUsers(3, 3)));
        Measure("Gamemap.SqAbsoluteHeight, bare tile", 1_000_000, () => GC.KeepAlive(fixture.Map.SqAbsoluteHeight(2, 2)));
        Measure("Gamemap.GetCoordinatedItems, bare tile", 1_000_000, () => GC.KeepAlive(fixture.Map.GetCoordinatedItems(new(2, 2))));
        Measure("TextHandling.GetString x5 (0, 1, 0.5, 12, 1.73125)", 200_000, () =>
        {
            GC.KeepAlive(TextHandling.GetString(0));
            GC.KeepAlive(TextHandling.GetString(1));
            GC.KeepAlive(TextHandling.GetString(0.5));
            GC.KeepAlive(TextHandling.GetString(12));
            GC.KeepAlive(TextHandling.GetString(1.73125));
        });
        Measure("RoomUserStatusSnapshot.Capture, 50 users", 20_000, () => GC.KeepAlive(RoomUserStatusSnapshot.Capture(fixture.Users)));

        File.WriteAllLines(output, results);

        void Measure(string name, int iterations, Action action)
        {
            for (var i = 0; i < Math.Max(100, iterations / 10); i++) {
                action();
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var stopwatch = Stopwatch.StartNew();

            for (var i = 0; i < iterations; i++) {
                action();
            }

            stopwatch.Stop();
            var bytes = (GC.GetAllocatedBytesForCurrentThread() - allocated) / (double)iterations;
            results.Add($"{name}\t{stopwatch.Elapsed.TotalMilliseconds * 1_000_000 / iterations:F1} ns/op\t{bytes:F0} B/op");
        }
    }

    // Stands in for the WebSocket transport, which copies each send into its own queue.
    private static void AttachWebSocketLikeTransport(GameClient client) => client.SendCopyCallback = buffer => GC.KeepAlive(buffer);

    private static byte[] Frames(int count)
    {
        var frames = new List<byte>();

        for (var i = 0; i < count; i++) {
            var payload = new List<byte>();
            payload.AddRange([0, 0, 0, (byte)i]);
            var text = System.Text.Encoding.UTF8.GetBytes("walk 3,4");
            payload.AddRange([0, (byte)text.Length]);
            payload.AddRange(text);
            var length = payload.Count + 2;
            frames.AddRange([(byte)(length >> 24), (byte)(length >> 16), (byte)(length >> 8), (byte)length, 0x03, 0xE8]);
            frames.AddRange(payload);
        }

        return frames.ToArray();
    }

    private static WordFilterManager Filter(int count)
    {
        var manager = new WordFilterManager(null!);
        manager.Apply(Enumerable.Range(0, count).Select(i => new WordFilter($"word{i}", "bobba", i % 3 == 0, i % 5 == 0)));

        return manager;
    }

    private sealed class NoopPacketManager : IPacketManager
    {
        public Task TryExecutePacket(GameClient session, uint messageId, IIncomingPacket packet) => Task.CompletedTask;
    }
}
