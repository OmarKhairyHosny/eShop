namespace eShop.Ordering.API.Infrastructure;

/// <summary>
/// Named authorization policies of Ordering.API.
/// </summary>
public static class OrderingPolicies
{
    /// <summary>The Caller must be an Administrator. Being the Order owner is not enough.</summary>
    public const string Administrator = nameof(Administrator);

    /// <summary>The role an Administrator holds.</summary>
    public const string AdministratorRole = "administrator";

    public static IServiceCollection AddOrderingPolicies(this IServiceCollection services)
    {
        // RequireRole, not a raw "role" claim match: only `sub` is removed from the inbound claim map,
        // so a real token's `role` claim arrives under the long role claim type.
        services.AddAuthorizationBuilder()
            .AddPolicy(Administrator, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(AdministratorRole));

        return services;
    }
}
