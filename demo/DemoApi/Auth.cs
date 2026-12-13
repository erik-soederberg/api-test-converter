using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace DemoApi;

/// <summary>Demo credentials from configuration. Not real secrets.</summary>
public class DemoCredentials
{
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string ApiKey { get; set; } = "";

    public bool IsValidBasicHeader(string header)
    {
        const string prefix = "Basic ";
        if (!header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[prefix.Length..]));
            return decoded == $"{Username}:{Password}";
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

/// <summary>Issues and checks bearer tokens in memory.</summary>
public class TokenStore
{
    public const int LifetimeSeconds = 3600;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new();

    public string Issue()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _tokens[token] = DateTimeOffset.UtcNow.AddSeconds(LifetimeSeconds);
        return token;
    }

    public bool IsValid(string token) =>
        _tokens.TryGetValue(token, out var expires) && expires > DateTimeOffset.UtcNow;
}

/// <summary>Requires "Authorization: Bearer {token}" with a token from /api/auth/token.</summary>
public sealed class BearerTokenFilter(TokenStore tokens) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        const string prefix = "Bearer ";
        var header = context.HttpContext.Request.Headers.Authorization.ToString();

        if (!header.StartsWith(prefix, StringComparison.Ordinal) || !tokens.IsValid(header[prefix.Length..]))
        {
            return Results.Unauthorized();
        }

        return await next(context);
    }
}

/// <summary>Requires the header "X-Api-Key".</summary>
public sealed class ApiKeyFilter(IOptions<DemoCredentials> credentials) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var key = context.HttpContext.Request.Headers["X-Api-Key"].ToString();

        if (key.Length == 0 || key != credentials.Value.ApiKey)
        {
            return Results.Unauthorized();
        }

        return await next(context);
    }
}
