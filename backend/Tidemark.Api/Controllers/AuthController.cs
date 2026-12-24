using Microsoft.AspNetCore.Mvc;

namespace Tidemark.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController : ControllerBase
{
    [HttpPost("verify")]
    public IActionResult Verify() => Ok(new { authenticated = true });
}
