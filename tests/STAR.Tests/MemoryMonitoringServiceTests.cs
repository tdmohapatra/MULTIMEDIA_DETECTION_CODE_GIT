using STAR_MUTIMEDIA.Services.Observability;
using Xunit;

namespace STAR.Tests;

public class MemoryMonitoringServiceTests
{
    [Fact]
    public void GetLatest_ReturnsMostRecentSnapshot_NotOldestFifoEntry()
    {
        var svc = new MemoryMonitoringService();
        svc.CaptureSnapshot("first");
        svc.CaptureSnapshot("second");
        var newest = svc.CaptureSnapshot("newest");

        var latest = svc.GetLatest();
        var recentFirst = svc.GetRecent(1)[0];

        Assert.Equal("newest", latest.Source);
        Assert.Equal(newest.TimestampUtc, latest.TimestampUtc);
        Assert.Equal(recentFirst.Source, latest.Source);
    }

    [Fact]
    public void CaptureSnapshot_RemainsBounded()
    {
        var svc = new MemoryMonitoringService();
        for (var i = 0; i < 2100; i++)
        {
            svc.CaptureSnapshot($"s{i}");
        }

        var recent = svc.GetRecent(5000);
        Assert.Equal(2048, recent.Count);
        Assert.Equal("s2099", svc.GetLatest().Source);
    }
}
