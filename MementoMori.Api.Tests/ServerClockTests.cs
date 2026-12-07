using MementoMori.Api.Autopilot;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Share.Data.DtoInfo;

namespace MementoMori.Api.Tests;

/// <summary>Server stamps are the server's wall clock (UTC-7 on America) written as epoch ms.</summary>
public class ServerClockTests
{
    private static readonly TimeSpan America = TimeSpan.FromHours(-7);

    private static long Utc(int day, int hour, int minute = 0) =>
        new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void CaveTermEnd_IsServerWallClock()
    {
        // Term 37: 1796616000000 reads as 2026-12-07 04:00 UTC; the server kept it open until 11:00 UTC.
        Assert.Equal(Utc(7, 11), TimeManager.ServerStampToUtcMs(1796616000000, America));
    }

    [Theory]
    [InlineData(8, 14, 0, false)] // 09:00 EST: the raw stamp has passed, but the slot is still cooling down
    [InlineData(8, 20, 50, false)]
    [InlineData(8, 20, 54, true)] // 24 h after Soteira left
    public void LevelLinkCooldown_IsServerWallClock(int day, int hour, int minute, bool free)
    {
        // Soteira left slot 4 on 2026-12-07 at 20:53 UTC; the server wrote 13:53 "UTC" on the 8th.
        var members = new List<UserLevelLinkMemberDtoInfo>
        {
            new() {CellNo = 0, UserCharacterGuid = "cordie"},
            new() {CellNo = 1, UnavailableTime = Utc(8, 13, 53)},
        };
        var cells = AutoFillLevelLinkHandler.FreeCells(3, members, Utc(day, hour, minute), America);
        Assert.Equal(free ? new[] {1, 2} : new[] {2}, cells);
    }
}
