using Wanetra.Domain;

namespace Wanetra.Api.Tests.Domain;

public class OutageTests
{
    private static readonly DateTime StartedAt = new(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc);

    private static Outage Open() => new()
    {
        StartedAt = StartedAt,
        Status = OutageStatus.Active,
        Scope = OutageScope.Wan,
        Reason = "no internet",
        LastObservedAt = StartedAt,
    };

    [Fact]
    public void Closing_marks_the_outage_recovered_with_its_end_and_reason()
    {
        var outage = Open();
        var endedAt = StartedAt.AddMinutes(5);

        outage.Close(endedAt, OutageClosureReasons.MonitoringDisabled);

        Assert.Equal(OutageStatus.Recovered, outage.Status);
        Assert.Equal(endedAt, outage.EndedAt);
        Assert.Equal(OutageClosureReasons.MonitoringDisabled, outage.ClosureReason);
        Assert.True(outage.IsRecovered);
    }

    [Fact]
    public void Closing_before_the_outage_started_ends_it_at_the_start()
    {
        var outage = Open();

        outage.Close(StartedAt.AddMinutes(-10), closureReason: null);

        Assert.Equal(StartedAt, outage.EndedAt);
        Assert.Equal(OutageStatus.Recovered, outage.Status);
        Assert.Null(outage.ClosureReason);
    }
}
