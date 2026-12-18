using Ephemeris.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Ephemeris.Controllers;

[ApiController]
[Authorize(Policy = "PrivilegedOnly")]
[Route("api/dashboard")]
public sealed class DashboardController(ProjectQueryService queries) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(await queries.DashboardAsync(cancellationToken));
}
