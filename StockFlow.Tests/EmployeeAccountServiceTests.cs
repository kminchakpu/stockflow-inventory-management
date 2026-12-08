
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;
using StockFlow.Constants;
using StockFlow.Models;

namespace StockFlow.Tests;

public partial class AuthenticationAuthorizationTests
{
    private static ClaimsPrincipal CreateAdminActor()
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "test-admin-actor"),
            new Claim(ClaimTypes.Name, "admin@stockflow.local"),
            new Claim(ClaimTypes.Role, Roles.Admin)
        ], "TestAuthentication");

        return new ClaimsPrincipal(identity);
    }

    private static ClaimsPrincipal CreateEmployeeActor()
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "test-employee-actor"),
            new Claim(ClaimTypes.Name, "employee@stockflow.local"),
            new Claim(ClaimTypes.Role, Roles.Employee)
        ], "TestAuthentication");

        return new ClaimsPrincipal(identity);
    }

    private static string CreateUniqueTestEmail(string prefix)
    {
        return $"{prefix}.{Guid.NewGuid():N}@stockflow.local";
    }

    private async Task<string> CreateEmployeeForServiceTestAsync(
        EmployeeAccountService service,
        string emailPrefix = "service.employee")
    {
        var email = CreateUniqueTestEmail(emailPrefix);

        var result = await service.CreateAsync(
            CreateAdminActor(),
            "Service",
            "Employee",
            email,
            "Employee@456789");

        Assert.IsTrue(
            result.Succeeded,
            $"Employee creation failed: {result.Code} - {result.Detail}");

        await using var scope = _factory.Services.CreateAsyncScope();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employee = await users.FindByEmailAsync(email);

        Assert.IsNotNull(employee);

        return employee!.Id;
    }

    private async Task<string> CreateAdminEmployeeForServiceTestAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = CreateUniqueTestEmail("admin.employee");

        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FirstName = "Protected",
            LastName = "Administrator",
            IsActive = true
        };

        var createResult = await users.CreateAsync(user, "Employee@456789");

        Assert.IsTrue(
            createResult.Succeeded,
            $"Admin employee creation failed: {string.Join("; ", createResult.Errors.Select(error => error.Description))}");

        var adminRoleResult = await users.AddToRoleAsync(user, Roles.Admin);

        Assert.IsTrue(
            adminRoleResult.Succeeded,
            $"Admin role assignment failed: {string.Join("; ", adminRoleResult.Errors.Select(error => error.Description))}");

        var employeeRoleResult = await users.AddToRoleAsync(user, Roles.Employee);

        Assert.IsTrue(
            employeeRoleResult.Succeeded,
            $"Employee role assignment failed: {string.Join("; ", employeeRoleResult.Errors.Select(error => error.Description))}");

        return user.Id;
    }

    [TestMethod]
    public async Task AdminCanCreateEmployeeAccountThroughService()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = CreateUniqueTestEmail("john.smith");

        var result = await service.CreateAsync(
            CreateAdminActor(),
            "  John ",
            "  Smith ",
            email,
            "Employee@456789");

        Assert.IsTrue(
            result.Succeeded,
            $"Employee creation failed: {result.Code} - {result.Detail}");

        Assert.AreEqual(EmployeeAccountService.Created, result.Code);

        var employee = await users.FindByEmailAsync(email);

        Assert.IsNotNull(employee);
        Assert.AreEqual("John", employee!.FirstName);
        Assert.AreEqual("Smith", employee.LastName);
        Assert.IsTrue(employee.IsActive);
        Assert.IsFalse(employee.EmailConfirmed);
        Assert.IsNotNull(employee.PasswordHash);
        Assert.IsFalse(employee.PasswordHash.Contains(
            "Employee@456789",
            StringComparison.Ordinal));

        Assert.IsTrue(
            await users.CheckPasswordAsync(employee, "Employee@456789"));

        Assert.IsTrue(await users.IsInRoleAsync(employee, Roles.Employee));
        Assert.IsFalse(await users.IsInRoleAsync(employee, Roles.Admin));
    }

    [TestMethod]
    public async Task EmployeeCannotCreateAnotherEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var email = CreateUniqueTestEmail("blocked.employee");

        var result = await service.CreateAsync(
            CreateEmployeeActor(),
            "Blocked",
            "Employee",
            email,
            "Employee@456789");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var employee = await users.FindByEmailAsync(email);

        Assert.IsNull(employee);
    }

    [TestMethod]
    public async Task AdminCanUpdateEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "update.employee");

        var updatedEmail = CreateUniqueTestEmail("updated.employee");

        var result = await service.UpdateAsync(
            CreateAdminActor(),
            employeeId,
            "Updated",
            "Employee",
            updatedEmail,
            "Updated@456789");

        Assert.IsTrue(
            result.Succeeded,
            $"Employee update failed: {result.Code} - {result.Detail}");

        Assert.AreEqual(EmployeeAccountService.Updated, result.Code);

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
        Assert.AreEqual("Updated", employee!.FirstName);
        Assert.AreEqual("Employee", employee.LastName);
        Assert.AreEqual(updatedEmail, employee.Email);
        Assert.AreEqual(updatedEmail, employee.UserName);
        Assert.IsFalse(employee.EmailConfirmed);

        Assert.IsTrue(
            await users.CheckPasswordAsync(employee, "Updated@456789"));

        Assert.IsTrue(await users.IsInRoleAsync(employee, Roles.Employee));
    }

    [TestMethod]
    public async Task ChangingEmployeeEmailUpdatesSecurityStamp()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "email.stamp.employee");

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);

        var originalSecurityStamp = employee!.SecurityStamp;
        var updatedEmail = CreateUniqueTestEmail("new.email.stamp.employee");

        var result = await service.UpdateAsync(
            CreateAdminActor(),
            employeeId,
            "Updated",
            "Employee",
            updatedEmail,
            null);

        Assert.IsTrue(
            result.Succeeded,
            $"Employee update failed: {result.Code} - {result.Detail}");

        var updatedEmployee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(updatedEmployee);
        Assert.AreEqual(updatedEmail, updatedEmployee!.Email);
        Assert.IsFalse(updatedEmployee.EmailConfirmed);

        Assert.AreNotEqual(
            originalSecurityStamp,
            updatedEmployee.SecurityStamp);
    }

    [TestMethod]
    public async Task EmployeeCannotUpdateAnotherEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "protected.employee");

        var result = await service.UpdateAsync(
            CreateEmployeeActor(),
            employeeId,
            "Changed",
            "Name",
            CreateUniqueTestEmail("changed.employee"),
            null);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
        Assert.AreEqual("Service", employee!.FirstName);
        Assert.AreEqual("Employee", employee.LastName);
    }

    [TestMethod]
    public async Task AdminCanDisableAndEnableEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "status.employee");

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);

        var originalSecurityStamp = employee!.SecurityStamp;

        var disableResult = await service.SetActiveAsync(
            CreateAdminActor(),
            employeeId,
            false);

        Assert.IsTrue(disableResult.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Disabled, disableResult.Code);

        employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
        Assert.IsFalse(employee!.IsActive);

        Assert.AreNotEqual(
            originalSecurityStamp,
            employee.SecurityStamp);

        var disabledSecurityStamp = employee.SecurityStamp;

        var enableResult = await service.SetActiveAsync(
            CreateAdminActor(),
            employeeId,
            true);

        Assert.IsTrue(enableResult.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Enabled, enableResult.Code);

        employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
        Assert.IsTrue(employee!.IsActive);

        Assert.AreNotEqual(
            disabledSecurityStamp,
            employee.SecurityStamp);
    }

    [TestMethod]
    public async Task AdminEmployeeAccountCannotBeDeactivatedThroughEmployeeManagement()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var adminEmployeeId =
            await CreateAdminEmployeeForServiceTestAsync();

        var result = await service.SetActiveAsync(
            CreateAdminActor(),
            adminEmployeeId,
            false);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var adminEmployee = await users.FindByIdAsync(adminEmployeeId);

        Assert.IsNotNull(adminEmployee);
        Assert.IsTrue(adminEmployee!.IsActive);
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee, Roles.Admin));
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee, Roles.Employee));
    }

    [TestMethod]
    public async Task EmployeeCannotDisableAnotherEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "active.employee");

        var result = await service.SetActiveAsync(
            CreateEmployeeActor(),
            employeeId,
            false);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
        Assert.IsTrue(employee!.IsActive);
    }

    [TestMethod]
    public async Task AdminCanDeleteEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "delete.employee");

        var result = await service.DeleteAsync(
            CreateAdminActor(),
            employeeId);

        Assert.IsTrue(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Deleted, result.Code);

        var deletedEmployee = await users.FindByIdAsync(employeeId);

        Assert.IsNull(deletedEmployee);
    }

    [TestMethod]
    public async Task AdminEmployeeAccountCannotBeDeletedThroughEmployeeManagement()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var adminEmployeeId =
            await CreateAdminEmployeeForServiceTestAsync();

        var result = await service.DeleteAsync(
            CreateAdminActor(),
            adminEmployeeId);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var adminEmployee = await users.FindByIdAsync(adminEmployeeId);

        Assert.IsNotNull(adminEmployee);
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee!, Roles.Admin));
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee!, Roles.Employee));
    }

    [TestMethod]
    public async Task EmployeeCannotDeleteAnotherEmployeeAccount()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "undeleted.employee");

        var result = await service.DeleteAsync(
            CreateEmployeeActor(),
            employeeId);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Forbidden, result.Code);

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);
    }

    [TestMethod]
    public async Task AdminCanListEmployeeAccounts()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var users = scope.ServiceProvider
            .GetRequiredService<UserManager<ApplicationUser>>();

        var employeeId = await CreateEmployeeForServiceTestAsync(
            service,
            "list.employee");

        var employee = await users.FindByIdAsync(employeeId);

        Assert.IsNotNull(employee);

        var adminEmployeeId =
            await CreateAdminEmployeeForServiceTestAsync();

        var employees = await service.ListAsync(CreateAdminActor());

        Assert.IsTrue(
            employees.Any(item => item.Email == employee!.Email),
            "The newly created employee should appear in the employee listing.");

        Assert.IsTrue(
            employees.Any(item => item.Email == "employee@stockflow.local"),
            "The seeded employee account should appear in the employee listing.");

        Assert.IsFalse(
            employees.Any(item => item.Id == adminEmployeeId),
            "An account assigned both Admin and Employee roles must not appear in the employee listing.");

        var adminEmployee = await users.FindByIdAsync(adminEmployeeId);

        Assert.IsNotNull(adminEmployee);
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee!, Roles.Admin));
        Assert.IsTrue(await users.IsInRoleAsync(adminEmployee!, Roles.Employee));
    }

    [TestMethod]
    public async Task EmployeeCannotListEmployeeAccounts()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var employees = await service.ListAsync(CreateEmployeeActor());

        Assert.AreEqual(0, employees.Count);
    }

    [TestMethod]
    public async Task CreateEmployeeRejectsInvalidEmail()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var result = await service.CreateAsync(
            CreateAdminActor(),
            "Invalid",
            "Email",
            "not-an-email",
            "Employee@456789");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Validation, result.Code);
    }

    [TestMethod]
    public async Task CreateEmployeeRejectsMissingRequiredFields()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var result = await service.CreateAsync(
            CreateAdminActor(),
            "",
            "Employee",
            CreateUniqueTestEmail("missing.name"),
            "Employee@456789");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.Validation, result.Code);
    }

    [TestMethod]
    public async Task UpdateEmployeeRejectsUnknownEmployee()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var result = await service.UpdateAsync(
            CreateAdminActor(),
            "unknown-employee-id",
            "Unknown",
            "Employee",
            CreateUniqueTestEmail("unknown"),
            null);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.NotFound, result.Code);
    }

    [TestMethod]
    public async Task DeleteEmployeeRejectsUnknownEmployee()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider
            .GetRequiredService<EmployeeAccountService>();

        var result = await service.DeleteAsync(
            CreateAdminActor(),
            "unknown-employee-id");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(EmployeeAccountService.NotFound, result.Code);
    }
}
