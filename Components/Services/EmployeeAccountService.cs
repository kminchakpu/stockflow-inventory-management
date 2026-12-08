
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using StockFlow.Constants;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record EmployeeListItem(
    string Id,
    string FirstName,
    string LastName,
    string Email,
    bool IsActive);

public sealed record EmployeeActionResult(bool Succeeded, string Code, string Detail)
{
    public static EmployeeActionResult Ok(string code) => new(true, code, string.Empty);
    public static EmployeeActionResult Fail(string code, string detail) => new(false, code, detail);
}

public sealed class EmployeeAccountService
{
    public const string Created = "created";
    public const string Updated = "updated";
    public const string Deleted = "deleted";
    public const string Disabled = "disabled";
    public const string Enabled = "enabled";
    public const string Validation = "validation";
    public const string NotFound = "notfound";
    public const string Forbidden = "forbidden";

    private readonly UserManager<ApplicationUser> _users;
    private readonly IAuthorizationService _authorization;

    public EmployeeAccountService(
        UserManager<ApplicationUser> users,
        IAuthorizationService authorization)
    {
        _users = users;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<EmployeeListItem>> ListAsync(ClaimsPrincipal actor)
    {
        if (!await IsAdminAsync(actor))
            return [];

        var employees = await _users.GetUsersInRoleAsync(Roles.Employee);
        var employeeList = new List<EmployeeListItem>();

        foreach (var user in employees)
        {
            if (user.Email is null)
                continue;

            if (await _users.IsInRoleAsync(user, Roles.Admin))
                continue;

            employeeList.Add(new EmployeeListItem(
                user.Id,
                user.FirstName,
                user.LastName,
                user.Email,
                user.IsActive));
        }

        return employeeList
            .OrderBy(user => user.LastName)
            .ThenBy(user => user.FirstName)
            .ToList();
    }

    public async Task<EmployeeActionResult> CreateAsync(
        ClaimsPrincipal actor,
        string? firstName,
        string? lastName,
        string? email,
        string? password)
    {
        if (!await IsAdminAsync(actor))
            return EmployeeActionResult.Fail(Forbidden, "Only an administrator can create employee accounts.");

        var first = firstName?.Trim() ?? string.Empty;
        var last = lastName?.Trim() ?? string.Empty;
        var normalizedEmail = email?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(first) ||
            string.IsNullOrWhiteSpace(last) ||
            string.IsNullOrWhiteSpace(normalizedEmail) ||
            string.IsNullOrWhiteSpace(password))
            return EmployeeActionResult.Fail(Validation, "First name, last name, email, and password are required.");

        if (!new EmailAddressAttribute().IsValid(normalizedEmail))
            return EmployeeActionResult.Fail(Validation, "Enter a valid email address.");

        var user = new ApplicationUser
        {
            FirstName = first,
            LastName = last,
            UserName = normalizedEmail,
            Email = normalizedEmail,
            EmailConfirmed = false,
            IsActive = true
        };

        var created = await _users.CreateAsync(user, password);

        if (!created.Succeeded)
            return EmployeeActionResult.Fail(Validation, Describe(created));

        var assigned = await _users.AddToRoleAsync(user, Roles.Employee);

        if (!assigned.Succeeded)
        {
            var cleanup = await _users.DeleteAsync(user);

            if (!cleanup.Succeeded)
            {
                return EmployeeActionResult.Fail(
                    Validation,
                    $"Employee role assignment failed: {Describe(assigned)} " +
                    $"The newly created account could not be removed automatically: {Describe(cleanup)}");
            }

            return EmployeeActionResult.Fail(Validation, Describe(assigned));
        }

        return EmployeeActionResult.Ok(Created);
    }

    public async Task<EmployeeActionResult> UpdateAsync(
        ClaimsPrincipal actor,
        string? userId,
        string? firstName,
        string? lastName,
        string? email,
        string? password)
    {
        if (!await IsAdminAsync(actor))
            return EmployeeActionResult.Fail(Forbidden, "Only an administrator can update employee accounts.");

        var user = await FindEmployeeAsync(userId);

        if (user is null)
            return EmployeeActionResult.Fail(NotFound, "Employee account was not found.");

        if (await _users.IsInRoleAsync(user, Roles.Admin))
            return EmployeeActionResult.Fail(Forbidden, "Administrator accounts cannot be changed here.");

        var first = firstName?.Trim() ?? string.Empty;
        var last = lastName?.Trim() ?? string.Empty;
        var normalizedEmail = email?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(first) ||
            string.IsNullOrWhiteSpace(last) ||
            string.IsNullOrWhiteSpace(normalizedEmail))
            return EmployeeActionResult.Fail(Validation, "First name, last name, and email are required.");

        if (!new EmailAddressAttribute().IsValid(normalizedEmail))
            return EmployeeActionResult.Fail(Validation, "Enter a valid email address.");

        var emailChanged = !string.Equals(
            user.Email,
            normalizedEmail,
            StringComparison.OrdinalIgnoreCase);

        user.FirstName = first;
        user.LastName = last;
        user.Email = normalizedEmail;
        user.UserName = normalizedEmail;

        if (emailChanged)
        {
            user.EmailConfirmed = false;
            user.SecurityStamp = Guid.NewGuid().ToString();
        }

        var updated = await _users.UpdateAsync(user);

        if (!updated.Succeeded)
            return EmployeeActionResult.Fail(Validation, Describe(updated));

        if (!string.IsNullOrWhiteSpace(password))
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var reset = await _users.ResetPasswordAsync(user, token, password);

            if (!reset.Succeeded)
                return EmployeeActionResult.Fail(Validation, Describe(reset));
        }

        return EmployeeActionResult.Ok(Updated);
    }

    public async Task<EmployeeActionResult> DeleteAsync(
        ClaimsPrincipal actor,
        string? userId)
    {
        if (!await IsAdminAsync(actor))
            return EmployeeActionResult.Fail(Forbidden, "Only an administrator can delete employee accounts.");

        var user = await FindEmployeeAsync(userId);

        if (user is null)
            return EmployeeActionResult.Fail(NotFound, "Employee account was not found.");

        if (await _users.IsInRoleAsync(user, Roles.Admin))
            return EmployeeActionResult.Fail(Forbidden, "Administrator accounts cannot be deleted here.");

        var actorId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!string.IsNullOrWhiteSpace(actorId) &&
            string.Equals(actorId, user.Id, StringComparison.Ordinal))
            return EmployeeActionResult.Fail(Forbidden, "You cannot delete your own account.");

        var deleted = await _users.DeleteAsync(user);

        if (!deleted.Succeeded)
            return EmployeeActionResult.Fail(Validation, Describe(deleted));

        return EmployeeActionResult.Ok(Deleted);
    }

    public async Task<EmployeeActionResult> SetActiveAsync(
        ClaimsPrincipal actor,
        string? userId,
        bool isActive)
    {
        if (!await IsAdminAsync(actor))
            return EmployeeActionResult.Fail(Forbidden, "Only an administrator can enable or disable employee accounts.");

        var user = await FindEmployeeAsync(userId);

        if (user is null)
            return EmployeeActionResult.Fail(NotFound, "Employee account was not found.");

        if (await _users.IsInRoleAsync(user, Roles.Admin))
            return EmployeeActionResult.Fail(Forbidden, "Administrator accounts cannot be changed here.");

        if (user.IsActive == isActive)
            return EmployeeActionResult.Ok(isActive ? Enabled : Disabled);

        user.IsActive = isActive;
        user.SecurityStamp = Guid.NewGuid().ToString();

        var updated = await _users.UpdateAsync(user);

        if (!updated.Succeeded)
            return EmployeeActionResult.Fail(Validation, Describe(updated));

        return EmployeeActionResult.Ok(isActive ? Enabled : Disabled);
    }

    private async Task<ApplicationUser?> FindEmployeeAsync(string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
            return null;

        var user = await _users.FindByIdAsync(userId);

        if (user is null || !await _users.IsInRoleAsync(user, Roles.Employee))
            return null;

        return user;
    }

    private async Task<bool> IsAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.AdminPolicy);

        return result.Succeeded;
    }

    private static string Describe(IdentityResult result)
    {
        return string.Join(" ", result.Errors.Select(error => error.Description));
    }
}
