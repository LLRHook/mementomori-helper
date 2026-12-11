using MementoMori.Api.Handlers;
using MementoMori.Ortega.Share;

namespace MementoMori.Api.Tests;

/// <summary>A handler that loses the session partway is run once more after logging back in, but never on another device's login.</summary>
public class SessionRetryTests
{
    [Fact]
    public void NoSessionDuringHandler_Retries()
    {
        // 2026-12-10 22:10: the Legend League job hit CommonNoSession on its first request and did nothing that day.
        Assert.True(ActionExecutor.RetryAfterSessionLoss(relogged: false, isLoggedIn: false, ErrorCode.CommonNoSession));
    }

    [Fact]
    public void StillLoggedIn_DoesNotRetry() =>
        Assert.False(ActionExecutor.RetryAfterSessionLoss(relogged: false, isLoggedIn: true, ErrorCode.CommonNoSession));

    [Fact]
    public void PlayerOnAnotherDevice_DoesNotRetry() =>
        Assert.False(ActionExecutor.RetryAfterSessionLoss(relogged: false, isLoggedIn: false, ErrorCode.CommonLoggedInAnotherDevice));

    [Fact]
    public void AlreadyReloggedThisRun_DoesNotRetry() =>
        Assert.False(ActionExecutor.RetryAfterSessionLoss(relogged: true, isLoggedIn: false, ErrorCode.CommonNoSession));
}
