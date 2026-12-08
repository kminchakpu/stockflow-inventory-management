
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public class StockFlowRevalidatingAuthenticationStateProvider(
    ILoggerFactory loggerFactory,
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityOptions> identityOptions)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    protected override TimeSpan RevalidationInterval =>
        TimeSpan.FromMinutes(5);

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var scope = scopeFactory.CreateAsyncScope();

        var userManager = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var principal = authenticationState.User;
        var user = await userManager.GetUserAsync(principal);

        if (user is null || !user.IsActive)
        {
            return false;
        }

        if (!userManager.SupportsUserSecurityStamp)
        {
            return true;
        }

        var securityStampClaimType =
            identityOptions.Value.ClaimsIdentity.SecurityStampClaimType;

        var principalStamp = principal.FindFirst(securityStampClaimType)?.Value;

        if (string.IsNullOrWhiteSpace(principalStamp))
        {
            return false;
        }

        var userStamp = await userManager.GetSecurityStampAsync(user);

        return string.Equals(
            principalStamp,
            userStamp,
            StringComparison.Ordinal);
    }
}
