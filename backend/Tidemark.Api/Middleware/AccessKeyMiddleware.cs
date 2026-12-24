using System.Security.Cryptography;
using System.Text;

namespace Tidemark.Api.Middleware;

public sealed class AccessKeyMiddleware(RequestDelegate next, IConfiguration configuration)
{
    private const string HeaderName = "X-Tidemark-Key";

    public async Task InvokeAsync(HttpContext context)
    {
        var configuredKey = configuration["Tidemark:AccessKey"]!;
        if (context.Request.Path.StartsWithSegments("/api/health") ||
            context.Request.Path.StartsWithSegments("/swagger"))
        {
            await next(context);
            return;
        }

        var suppliedKey = context.Request.Headers[HeaderName].FirstOrDefault();

        if (!KeysMatch(configuredKey, suppliedKey))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "That access key was not accepted." });
            return;
        }

        await next(context);
    }

    private static bool KeysMatch(string expected, string? supplied)
    {
        if (string.IsNullOrEmpty(supplied)) return false;
        var left = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var right = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        return CryptographicOperations.FixedTimeEquals(left, right);
    }
}
