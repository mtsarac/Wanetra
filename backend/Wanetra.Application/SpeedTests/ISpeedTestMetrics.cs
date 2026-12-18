using Wanetra.Domain;

namespace Wanetra.Application.SpeedTests;

public interface ISpeedTestMetrics
{
    void Initialize(SpeedTestResult? latestResult, SpeedTestResult? latestSuccessfulResult, bool connectionDegraded);
    void RecordSpeedTest(SpeedTestResult result);
    void SetConnectionDegraded(bool degraded);
}
