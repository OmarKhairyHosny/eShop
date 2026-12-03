namespace eShop.Ordering.FunctionalTests;

/// <summary>
/// Chooses the Caller a functional-test request runs as. A request that
/// specifies nothing runs as <see cref="AutoAuthorizeMiddleware.IDENTITY_ID"/> with no role.
/// </summary>
static class TestCaller
{
    public const string SubHeader = "X-Test-Caller-Sub";
    public const string RolesHeader = "X-Test-Caller-Roles";
    public const string UnauthenticatedHeader = "X-Test-Caller-Unauthenticated";

    public const string SecondCallerId = "5b1d7c2e-8f4a-4d39-a6c1-2e9f0b7d3c11";
    public const string AdministratorRole = "administrator";

    /// <summary>Runs the request as the given Caller instead of the default one.</summary>
    public static HttpRequestMessage AsCaller(this HttpRequestMessage request, string sub)
    {
        request.Headers.Remove(SubHeader);
        request.Headers.Add(SubHeader, sub);
        return request;
    }

    /// <summary>Runs the request as a Caller holding the given roles.</summary>
    public static HttpRequestMessage WithRoles(this HttpRequestMessage request, params string[] roles)
    {
        request.Headers.Remove(RolesHeader);
        request.Headers.Add(RolesHeader, string.Join(',', roles));
        return request;
    }

    /// <summary>Runs the request with no identity at all, as a request without a token would.</summary>
    public static HttpRequestMessage AsUnauthenticatedCaller(this HttpRequestMessage request)
    {
        request.Headers.Remove(UnauthenticatedHeader);
        request.Headers.Add(UnauthenticatedHeader, "true");
        return request;
    }

    public static HttpRequestMessage AsSecondCaller(this HttpRequestMessage request)
        => request.AsCaller(SecondCallerId);

    public static HttpRequestMessage AsAdministrator(this HttpRequestMessage request)
        => request.WithRoles(AdministratorRole);
}
