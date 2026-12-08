
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;
using StockFlow.Constants;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Tests;

public partial class AuthenticationAuthorizationTests
{
    private static async Task<Product> CreateInventoryTestProductAsync(
        ApplicationDbContext db,
        int quantity = 50,
        bool isActive = true)
    {
        var category = new Category
        {
            Name = $"Inventory Test Category {Guid.NewGuid()}",
            IsActive = true
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = CreateProductTestProduct(
            category,
            $"INV-{Guid.NewGuid():N}",
            $"Inventory Test Product {Guid.NewGuid():N}",
            isActive);
        product.QuantityInStock = quantity;

        db.Products.Add(product);
        await db.SaveChangesAsync();

        return product;
    }

    private async Task<int> GetInventoryQuantityAsync(int productId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        return await db.Products
            .AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => p.QuantityInStock)
            .SingleAsync();
    }

    [TestMethod]
    public async Task EmployeeCanReceiveStockAndRecordsTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.ReceiveStockAsync(actor, product.Id, 20, "  New delivery  ");

        Assert.IsTrue(result.Succeeded, $"{result.Code}: {result.Detail}");
        Assert.AreEqual("received", result.Code);
        Assert.AreEqual(70, await GetInventoryQuantityAsync(product.Id));

        var transaction = await db.InventoryTransactions.SingleAsync(t => t.ProductId == product.Id);
        Assert.AreEqual(InventoryTransactionType.StockReceived, transaction.TransactionType);
        Assert.AreEqual(20, transaction.Quantity);
        Assert.AreEqual(50, transaction.PreviousQuantity);
        Assert.AreEqual(70, transaction.NewQuantity);
        Assert.AreEqual("New delivery", transaction.Notes);
        Assert.AreEqual(_employee.Id, transaction.CreatedByUserId);
    }

    [TestMethod]
    public async Task EmployeeCanIssueStockAndRecordsTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.IssueStockAsync(actor, product.Id, 15, "Customer order");

        Assert.IsTrue(result.Succeeded, $"{result.Code}: {result.Detail}");
        Assert.AreEqual("issued", result.Code);
        Assert.AreEqual(35, await GetInventoryQuantityAsync(product.Id));

        var transaction = await db.InventoryTransactions.SingleAsync(t => t.ProductId == product.Id);
        Assert.AreEqual(InventoryTransactionType.StockIssued, transaction.TransactionType);
        Assert.AreEqual(15, transaction.Quantity);
        Assert.AreEqual(50, transaction.PreviousQuantity);
        Assert.AreEqual(35, transaction.NewQuantity);
        Assert.AreEqual("Customer order", transaction.Notes);
        Assert.AreEqual(_employee.Id, transaction.CreatedByUserId);
    }

    [TestMethod]
    public async Task EmployeeCannotIssueMoreStockThanAvailable()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db, quantity: 5);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.IssueStockAsync(actor, product.Id, 6, "Excess issue");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual("insufficientstock", result.Code);
        Assert.AreEqual(5, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task InventoryOperationsRejectInvalidQuantities()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var receiveZero = await service.ReceiveStockAsync(actor, product.Id, 0, null);
        var receiveNegative = await service.ReceiveStockAsync(actor, product.Id, -1, null);
        var issueZero = await service.IssueStockAsync(actor, product.Id, 0, null);
        var issueNegative = await service.IssueStockAsync(actor, product.Id, -1, null);
        var adjustNegative = await service.AdjustStockAsync(actor, product.Id, -1, null);

        Assert.IsFalse(receiveZero.Succeeded);
        Assert.IsFalse(receiveNegative.Succeeded);
        Assert.IsFalse(issueZero.Succeeded);
        Assert.IsFalse(issueNegative.Succeeded);
        Assert.IsFalse(adjustNegative.Succeeded);

        Assert.AreEqual("validation", receiveZero.Code);
        Assert.AreEqual("validation", receiveNegative.Code);
        Assert.AreEqual("validation", issueZero.Code);
        Assert.AreEqual("validation", issueNegative.Code);
        Assert.AreEqual("validation", adjustNegative.Code);

        Assert.AreEqual(50, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task EmployeeCanAdjustStockAndRecordsSignedQuantityDifference()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db, quantity: 50);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.AdjustStockAsync(actor, product.Id, 30, "Physical stock count");

        Assert.IsTrue(result.Succeeded, $"{result.Code}: {result.Detail}");
        Assert.AreEqual("adjusted", result.Code);
        Assert.AreEqual(30, await GetInventoryQuantityAsync(product.Id));

        var transaction = await db.InventoryTransactions.SingleAsync(t => t.ProductId == product.Id);
        Assert.AreEqual(InventoryTransactionType.Adjustment, transaction.TransactionType);
        Assert.AreEqual(-20, transaction.Quantity);
        Assert.AreEqual(50, transaction.PreviousQuantity);
        Assert.AreEqual(30, transaction.NewQuantity);
        Assert.AreEqual("Physical stock count", transaction.Notes);
        Assert.AreEqual(_employee.Id, transaction.CreatedByUserId);
    }

    [TestMethod]
    public async Task AdjustmentToSameQuantityIsRejectedWithoutRecordingTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db, quantity: 50);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.AdjustStockAsync(actor, product.Id, 50, null);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual("validation", result.Code);
        Assert.AreEqual(50, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task InactiveProductCannotReceiveIssueOrAdjustStock()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db, quantity: 50, isActive: false);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var receive = await service.ReceiveStockAsync(actor, product.Id, 10, null);
        var issue = await service.IssueStockAsync(actor, product.Id, 10, null);
        var adjust = await service.AdjustStockAsync(actor, product.Id, 60, null);

        Assert.IsFalse(receive.Succeeded);
        Assert.IsFalse(issue.Succeeded);
        Assert.IsFalse(adjust.Succeeded);

        Assert.AreEqual("inactiveproduct", receive.Code);
        Assert.AreEqual("inactiveproduct", issue.Code);
        Assert.AreEqual("inactiveproduct", adjust.Code);

        Assert.AreEqual(50, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task InventoryOperationsRejectNonexistentProduct()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var receive = await service.ReceiveStockAsync(actor, int.MaxValue, 10, null);
        var issue = await service.IssueStockAsync(actor, int.MaxValue, 10, null);
        var adjust = await service.AdjustStockAsync(actor, int.MaxValue, 10, null);

        Assert.IsFalse(receive.Succeeded);
        Assert.IsFalse(issue.Succeeded);
        Assert.IsFalse(adjust.Succeeded);

        Assert.AreEqual("notfound", receive.Code);
        Assert.AreEqual("notfound", issue.Code);
        Assert.AreEqual("notfound", adjust.Code);
    }

    [TestMethod]
    public async Task ReceivingStockCannotOverflowIntegerQuantity()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db, quantity: int.MaxValue);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var result = await service.ReceiveStockAsync(actor, product.Id, 1, null);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual("validation", result.Code);
        Assert.AreEqual(int.MaxValue, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task InventoryOperationsRejectNotesLongerThan500Characters()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);
        var notes = new string('N', 501);

        var receive = await service.ReceiveStockAsync(actor, product.Id, 1, notes);
        var issue = await service.IssueStockAsync(actor, product.Id, 1, notes);
        var adjust = await service.AdjustStockAsync(actor, product.Id, 49, notes);

        Assert.IsFalse(receive.Succeeded);
        Assert.IsFalse(issue.Succeeded);
        Assert.IsFalse(adjust.Succeeded);

        Assert.AreEqual("validation", receive.Code);
        Assert.AreEqual("validation", issue.Code);
        Assert.AreEqual("validation", adjust.Code);

        Assert.AreEqual(50, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task UnauthorizedUserCannotManageInventory()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = new ClaimsPrincipal(new ClaimsIdentity());

        var receive = await service.ReceiveStockAsync(actor, product.Id, 10, null);
        var issue = await service.IssueStockAsync(actor, product.Id, 10, null);
        var adjust = await service.AdjustStockAsync(actor, product.Id, 60, null);
        var transactions = await service.ListAsync(actor);

        Assert.IsFalse(receive.Succeeded);
        Assert.IsFalse(issue.Succeeded);
        Assert.IsFalse(adjust.Succeeded);

        Assert.AreEqual("forbidden", receive.Code);
        Assert.AreEqual("forbidden", issue.Code);
        Assert.AreEqual("forbidden", adjust.Code);
        Assert.AreEqual(0, transactions.Count);

        Assert.AreEqual(50, await GetInventoryQuantityAsync(product.Id));
        Assert.AreEqual(0, await db.InventoryTransactions.CountAsync(t => t.ProductId == product.Id));
    }

    [TestMethod]
    public async Task AdminCanManageInventory()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_admin.Id, _admin.Email!, Roles.Admin);

        var result = await service.ReceiveStockAsync(actor, product.Id, 5, "Admin receipt");

        Assert.IsTrue(result.Succeeded, $"{result.Code}: {result.Detail}");
        Assert.AreEqual(55, await GetInventoryQuantityAsync(product.Id));
    }

    [TestMethod]
    public async Task EmployeeCanListAndFilterInventoryTransactions()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var product = await CreateInventoryTestProductAsync(db);
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        var receive = await service.ReceiveStockAsync(actor, product.Id, 10, "Supplier delivery");
        var issue = await service.IssueStockAsync(actor, product.Id, 5, "Customer order");

        Assert.IsTrue(receive.Succeeded);
        Assert.IsTrue(issue.Succeeded);

        var allTransactions = await service.ListAsync(actor);
        var receivedTransactions = await service.ListAsync(
            actor,
            transactionType: InventoryTransactionType.StockReceived);
        var searchedTransactions = await service.ListAsync(actor, search: "Supplier delivery");

        Assert.AreEqual(2, allTransactions.Count(t => t.ProductId == product.Id));
        Assert.AreEqual(1, receivedTransactions.Count(t => t.ProductId == product.Id));
        Assert.AreEqual(InventoryTransactionType.StockReceived,
            receivedTransactions.Single(t => t.ProductId == product.Id).TransactionType);
        Assert.AreEqual(1, searchedTransactions.Count(t => t.ProductId == product.Id));
        Assert.AreEqual("Supplier delivery",
            searchedTransactions.Single(t => t.ProductId == product.Id).Notes);
    }
}
