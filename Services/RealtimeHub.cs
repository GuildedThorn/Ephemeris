using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Ephemeris.Services;

// Ephemeris is server-authoritative. Clients receive bounded invalidation and
// job-state messages here, then refetch the relevant API projection.
[AllowAnonymous]
public class RealtimeHub : Hub {
    public Task Ping() => Clients.Caller.SendAsync("Pong", DateTime.UtcNow);
}
