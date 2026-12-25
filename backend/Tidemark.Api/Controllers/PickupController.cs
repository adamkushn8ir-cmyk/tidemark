using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tidemark.Api.Data;
using Tidemark.Api.Services;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/pickup")]
public sealed class PickupController(TidemarkDbContext db, TimeProvider time) : ControllerBase
{
    /// <summary>The projects still under way: those with a next step first, the one left longest at the top.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        Ok(Pickup.Order(await db.Projects.AsNoTracking().ToListAsync(cancellationToken), time.GetUtcNow()));
}
