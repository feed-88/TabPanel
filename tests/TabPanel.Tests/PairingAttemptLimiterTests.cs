using TabPanel;
using Xunit;

namespace TabPanel.Tests;

public class PairingAttemptLimiterTests
{
    [Fact]
    public void FailedAttemptsAreIsolatedPerDevice()
    {
        var limiter = new PairingAttemptLimiter();
        var now = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 5; i++) limiter.RegisterFailure("tablet-a", now);

        Assert.True(limiter.IsLocked("tablet-a", now));
        Assert.False(limiter.IsLocked("tablet-b", now));
    }

    [Fact]
    public void LockExpiresAfterOneMinute()
    {
        var limiter = new PairingAttemptLimiter();
        var now = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        for (int i = 0; i < 5; i++) limiter.RegisterFailure("tablet-a", now);

        Assert.True(limiter.IsLocked("tablet-a", now.AddSeconds(59)));
        Assert.False(limiter.IsLocked("tablet-a", now.AddSeconds(60)));
    }

    [Fact]
    public void SuccessfulPairingCanClearOnlyThatDevicesFailures()
    {
        var limiter = new PairingAttemptLimiter();
        var now = DateTime.UtcNow;

        for (int i = 0; i < 5; i++) limiter.RegisterFailure("tablet-a", now);
        for (int i = 0; i < 3; i++) limiter.RegisterFailure("tablet-b", now);
        limiter.Clear("tablet-a");

        Assert.False(limiter.IsLocked("tablet-a", now));
        Assert.False(limiter.IsLocked("tablet-b", now));
        limiter.RegisterFailure("tablet-b", now);
        limiter.RegisterFailure("tablet-b", now);
        Assert.True(limiter.IsLocked("tablet-b", now));
    }
}
