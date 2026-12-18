using System.Runtime.CompilerServices;
using System.Text;
using Plus.HabboHotel.Groups;
using Plus.HabboHotel.Rooms;
using Plus.Utilities;
using Xunit;

namespace Plus.Tests;

public class RoomUserStatusSnapshotParityTests
{
    public static TheoryData<string[], string?, double> Cases => new()
    {
        { [], null, 0.0 },
        { [], null, -0.0 },
        { [], null, 1.73125 },
        { [], "sml", 0.0 },
        { [], "", 2.5 },
        { ["sit", "0.55 1"], null, 0.0 },
        { ["sit", ""], null, 1.0 },
        { ["mv", "3,4,1.0", "sign", "7"], null, 1.0 },
        { ["lay", "1.0 null"], "agr", 0.5 }
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void CaptureMatchesTheOldFormatting(string[] statuses, string? gesture, double z)
    {
        var user = new RoomUser(7, 42, 9, null!, null, TestChatEmotions.Unused, TestRewardProgress.Unused) { X = 3, Y = 4, Z = z, RotHead = 2, RotBody = 6 };

        for (var i = 0; i < statuses.Length; i += 2) {
            user.Statusses.Add(statuses[i], statuses[i + 1]);
        }

        Assert.Equal(Legacy(user, gesture), RoomUserStatusSnapshot.Capture(user, gesture));
    }

    [Fact]
    public void AnIdleUserGetsTwoSlashes()
    {
        var user = new RoomUser(7, 42, 9, null!, null, TestChatEmotions.Unused, TestRewardProgress.Unused);

        Assert.Equal("//", RoomUserStatusSnapshot.Capture(user).Status);
        Assert.Equal("/gst sml//", RoomUserStatusSnapshot.Capture(user, "sml").Status);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 0)]
    public void AUserCarriesItsRoomGroupRoleWithAndWithoutStatuses(int habboId, int role)
    {
        var room = (Room)RuntimeHelpers.GetUninitializedObject(typeof(Room));
        room.Group = new Group(9, "Crew", "", "b01014s02024", 42, 1, null, 0, 1, 1, 0, false, new([3], [1, 2], [4]));
        var user = new RoomUser(habboId, 42, 9, room, null, TestChatEmotions.Unused, TestRewardProgress.Unused);

        Assert.Equal(role, RoomUserStatusSnapshot.Capture(user).RoomGroupRole);

        user.Statusses.Add("sit", "0.5");

        Assert.Equal(role, RoomUserStatusSnapshot.Capture(user).RoomGroupRole);
    }

    // Builds the full status text for every user; Capture must give the same result.
    private static RoomUserStatusSnapshot Legacy(RoomUser user, string? gesture)
    {
        var statusText = new StringBuilder("/");

        foreach (var status in user.Statusses.ToList()) {
            statusText.Append(status.Key);

            if (!string.IsNullOrEmpty(status.Value)) {
                statusText.Append(' ').Append(status.Value);
            }

            statusText.Append('/');
        }

        if (gesture != null) {
            statusText.Append("gst ").Append(gesture).Append('/');
        }

        statusText.Append('/');

        return new(user.VirtualId, user.X, user.Y, TextHandling.GetString(user.Z), user.RotHead, user.RotBody, statusText.ToString(),
            user.IsBot ? 0 : user.AttachedRoom?.Group?.RoomRole(user.HabboId) ?? 0);
    }
}
