
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;
using StockFlow.Models;

namespace StockFlow.Tests;

public partial class AuthenticationAuthorizationTests
{
    [TestMethod]
    public async Task ActiveEmployeeWithValidSecurityStampRemainsAuthenticated()
    {
        await EnsureEmployeeIsActiveAsync();

        var isValid = await ValidateEmployeeSessionAsync(
            (_, _) => Task.CompletedTask);

        Assert.IsTrue(isValid);
    }

    [TestMethod]
    public async Task DeactivatedEmployeeSessionIsRejected()
    {
        // Ensure a consistent starting state, even when the database
        // retains changes from previous test executions.
        await EnsureEmployeeIsActiveAsync();

        var isValid = await ValidateEmployeeSessionAsync(
            async (_, employee) =>
            {
                string originalSecurityStamp = employee.SecurityStamp!;

                await using (var serviceScope = _factory.Services.CreateAsyncScope())
                {
                    var service = serviceScope.ServiceProvider
                        .GetRequiredService<EmployeeAccountService>();

                    var result = await service.SetActiveAsync(
                        CreateAdminActor(),
                        employee.Id,
                        false);

                    Assert.IsTrue(
                        result.Succeeded,
                        $"Employee deactivation failed: {result.Code} - {result.Detail}");

                    Assert.AreEqual(
                        EmployeeAccountService.Disabled,
                        result.Code);
                }

                // Verify the persisted employee using a fresh scope.
                await using var verificationScope =
                    _factory.Services.CreateAsyncScope();

                var verificationUsers = verificationScope.ServiceProvider
                    .GetRequiredService<UserManager<ApplicationUser>>();

                var updatedEmployee = await verificationUsers
                    .FindByIdAsync(employee.Id);

                Assert.IsNotNull(updatedEmployee);

                Assert.IsFalse(
                    updatedEmployee!.IsActive,
                    "The employee should be inactive in the database.");

                Assert.AreNotEqual(
                    originalSecurityStamp,
                    updatedEmployee.SecurityStamp,
                    "Deactivation should change the employee's security stamp.");
            });

        Assert.IsFalse(
            isValid,
            "A deactivated employee's existing authentication session should be rejected.");
    }

    [TestMethod]
    public async Task DeletedEmployeeSessionIsRejected()
    {
        var isValid = await ValidateEmployeeSessionAsync(
            async (users, employee) =>
            {
                var delete = await users.DeleteAsync(employee);

                Assert.IsTrue(
                    delete.Succeeded,
                    $"Employee deletion failed: {string.Join("; ", delete.Errors.Select(error => error.Description))}");
            });

        Assert.IsFalse(
            isValid,
            "A deleted employee's existing authentication session should be rejected.");
    }

    [TestMethod]
    public async Task EmployeeSessionWithChangedSecurityStampIsRejected()
    {
        await EnsureEmployeeIsActiveAsync();

        var isValid = await ValidateEmployeeSessionAsync(
            async (users, employee) =>
            {
                var originalSecurityStamp = employee.SecurityStamp;

                var update = await users.UpdateSecurityStampAsync(employee);

                Assert.IsTrue(
                    update.Succeeded,
                    $"Security stamp update failed: {string.Join("; ", update.Errors.Select(error => error.Description))}");

                var updatedEmployee = await users.FindByIdAsync(employee.Id);

                Assert.IsNotNull(updatedEmployee);

                Assert.AreNotEqual(
                    originalSecurityStamp,
                    updatedEmployee!.SecurityStamp);
            });

        Assert.IsFalse(
            isValid,
            "An employee session with an outdated security stamp should be rejected.");
    }

    private async Task EnsureEmployeeIsActiveAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var result = await service.SetActiveAsync(
            CreateAdminActor(),
            _employee.Id,
            true);

        Assert.IsTrue(
            result.Succeeded,
            $"Could not ensure employee is active: {result.Code} - {result.Detail}");

        Assert.AreEqual(
            EmployeeAccountService.Enabled,
            result.Code);
    }

    private async Task<bool> ValidateEmployeeSessionAsync(
        Func<UserManager<ApplicationUser>, ApplicationUser, Task> updateUser)
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var services = scope.ServiceProvider;

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();

        var signInManager = services.GetRequiredService<SignInManager<ApplicationUser>>();

        var employee = await users.FindByIdAsync(_employee.Id);

        Assert.IsNotNull(employee);

        var principal = await signInManager.CreateUserPrincipalAsync(employee!);

        await updateUser(users, employee!);

        var provider = new TestableAuthenticationStateProvider(
            services.GetRequiredService<ILoggerFactory>(),
            services.GetRequiredService<IServiceScopeFactory>(),
            services.GetRequiredService<IOptions<IdentityOptions>>());

        return await provider.ValidateAsync(principal);
    }

    private sealed class TestableAuthenticationStateProvider(
        ILoggerFactory loggerFactory,
        IServiceScopeFactory scopeFactory,
        IOptions<IdentityOptions> identityOptions)
        : StockFlowRevalidatingAuthenticationStateProvider(
            loggerFactory,
            scopeFactory,
            identityOptions)
    {
        public Task<bool> ValidateAsync(ClaimsPrincipal principal)
        {
            var authenticationState = new AuthenticationState(principal);

            return ValidateAuthenticationStateAsync(
                authenticationState,
                CancellationToken.None);
        }
    }
}
