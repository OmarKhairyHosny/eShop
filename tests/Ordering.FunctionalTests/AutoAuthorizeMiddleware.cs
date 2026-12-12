namespace eShop.Ordering.FunctionalTests;

/// <summary>
/// Signs every functional-test request in as a Caller. With nothing specified the
/// Caller is <see cref="IDENTITY_ID"/> with no role; a request can choose another
/// Caller and roles through the <see cref="TestCaller"/> headers.
/// </summary>
class AutoAuthorizeMiddleware
{
    public const string IDENTITY_ID = "9e3163b9-1ae6-4652-9dc6-7898ab7b7a00";

    private readonly RequestDelegate _next;

    public AutoAuthorizeMiddleware(RequestDelegate rd)
    {
        _next = rd;
    }

    public async Task Invoke(HttpContext httpContext)
    {
        if (httpContext.Request.Headers.ContainsKey(TestCaller.UnauthenticatedHeader))
        {
            // No identity at all, as for a request that carries no token.
            await _next.Invoke(httpContext);
            return;
        }

        var sub = httpContext.Request.Headers[TestCaller.SubHeader].FirstOrDefault() ?? IDENTITY_ID;
        var roles = httpContext.Request.Headers[TestCaller.RolesHeader]
            .SelectMany(value => (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        var identity = new ClaimsIdentity("cookies");

        identity.AddClaim(new Claim("sub", sub));
        identity.AddClaim(new Claim("unique_name", sub));
        identity.AddClaim(new Claim(ClaimTypes.Name, sub));

        // A real token's `role` claim arrives under the long role claim type, because
        // only `sub` is removed from the inbound claim map.
        identity.AddClaims(roles.Select(role => new Claim(ClaimTypes.Role, role)));

        // Replace the principal rather than adding a second identity: the primary identity
        // must be the authenticated one, or a failed policy is answered with 401 instead of 403.
        httpContext.User = new ClaimsPrincipal(identity);

        await _next.Invoke(httpContext);
    }
}
