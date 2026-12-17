using Plus.Tests.Performance;
using Xunit;

namespace Plus.Tests;

public sealed class RoomUserLookupTests
{
    [Fact]
    public void OnlyRealAvatarsKeepARoomInUse()
    {
        var botsOnly = RoomPerformanceFixture.Create(3, 0);
        var withAvatar = RoomPerformanceFixture.Create(3, 1);

        Assert.False(botsOnly.Manager.HasRoomUsers());
        Assert.Empty(botsOnly.Manager.GetRoomUsers());
        Assert.True(withAvatar.Manager.HasRoomUsers());
        Assert.Single(withAvatar.Manager.GetRoomUsers());
    }

    [Fact]
    public void LookupByHabboIdSkipsBotsWithTheSameId()
    {
        // The fixture numbers bots and avatars together: bots take ids 1 and 2, avatars 3 to 5.
        var fixture = RoomPerformanceFixture.Create(2, 3);

        Assert.Null(fixture.Manager.GetRoomUserByHabbo(1));
        Assert.Same(fixture.Users[0], fixture.Manager.GetRoomUserByHabbo(3));
        Assert.Same(fixture.Users[2], fixture.Manager.GetRoomUserByHabbo(5));
        Assert.Null(fixture.Manager.GetRoomUserByHabbo(99));
    }

    [Fact]
    public void SquareLookupsFindTheFirstUnitOnATile()
    {
        var fixture = RoomPerformanceFixture.Create(2, 0);
        var occupied = fixture.Map.GetRoomUsers(new(1, 1));

        Assert.Equal(2, occupied.Count);
        Assert.Same(occupied[0], fixture.Manager.GetUserForSquare(1, 1));
        Assert.True(fixture.Map.SquareHasUsers(1, 1));
        Assert.Null(fixture.Manager.GetUserForSquare(3, 3));
        Assert.False(fixture.Map.SquareHasUsers(3, 3));
        Assert.Empty(fixture.Map.GetRoomUsers(new(3, 3)));
    }

    [Fact]
    public void AStatusUpdateGoesOutOnlyWhenAUnitChanged()
    {
        var fixture = RoomPerformanceFixture.Create(0, 2);
        var sent = 0;

        foreach (var user in fixture.Users) {
            user.UpdateNeeded = false;
        }

        foreach (var client in fixture.Clients) {
            client.SendCallback = _ =>
            {
                sent++;

                return false;
            };
        }

        fixture.Manager.SerializeStatusUpdates();
        Assert.Equal(0, sent);

        fixture.Users[1].UpdateNeeded = true;
        fixture.Manager.SerializeStatusUpdates();

        Assert.Equal(2, sent);
        Assert.False(fixture.Users[1].UpdateNeeded);
    }
}
