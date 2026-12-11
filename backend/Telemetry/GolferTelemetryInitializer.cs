using backend.Sessions;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.Extensibility;

namespace backend.Telemetry;

/// <summary>
/// Knyter all telemetri från ett anrop (anrop, fel, beroenden) till spelaren och sessionen,
/// så att den hamnar i samma flöde som händelserna från UsageLog.
/// </summary>
public class GolferTelemetryInitializer(IHttpContextAccessor accessor) : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (accessor.HttpContext?.Items[typeof(Session)] is not Session s) return;
        telemetry.Context.User.Id = s.GolfId;
        telemetry.Context.User.AuthenticatedUserId = s.GolfId;
        telemetry.Context.Session.Id = s.Id;
    }
}
