using Microsoft.AspNetCore.Mvc;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new
    {
        status = "online",
        service = "Tidemark.Api",
        utc = DateTimeOffset.UtcNow
    });
}
