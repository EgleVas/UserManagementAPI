using System.Text.Json;

namespace UserManagementAPI;

public class AuthenticationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuthenticationMiddleware> _logger;
    private readonly string _apiKey;

    // Paths that don't require authentication
    private static readonly string[] OpenPaths = ["/openapi"];

    public AuthenticationMiddleware(RequestDelegate next, ILogger<AuthenticationMiddleware> logger, IConfiguration configuration)
    {
        _next = next;
        _logger = logger;
        _apiKey = configuration["Authentication:ApiKey"]
            ?? throw new InvalidOperationException("Authentication:ApiKey is not configured in appsettings.");
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";

        // Skip authentication for open paths
        if (OpenPaths.Any(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
        {
            await _next(context);
            return;
        }

        // Check for Authorization header
        if (!context.Request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            _logger.LogWarning("Missing Authorization header: {Method} {Path}", context.Request.Method, path);
            await WriteUnauthorizedResponse(context, "Authorization header is required.");
            return;
        }

        var headerValue = authHeader.ToString();

        // Validate Bearer token format
        if (!headerValue.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Invalid token format: {Method} {Path}", context.Request.Method, path);
            await WriteUnauthorizedResponse(context, "Invalid token format. Use 'Bearer <token>'.");
            return;
        }

        var token = headerValue["Bearer ".Length..].Trim();

        // Validate token against configured API key
        if (!string.Equals(token, _apiKey, StringComparison.Ordinal))
        {
            _logger.LogWarning("Invalid token provided: {Method} {Path}", context.Request.Method, path);
            await WriteUnauthorizedResponse(context, "Invalid or expired token.");
            return;
        }

        await _next(context);
    }

    private static async Task WriteUnauthorizedResponse(HttpContext context, string error)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";

        var response = JsonSerializer.Serialize(new { error });
        await context.Response.WriteAsync(response);
    }
}
