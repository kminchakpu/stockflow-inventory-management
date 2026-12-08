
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
    private sealed record SaleFixture(int SaleId, int ProductId);

    private static ClaimsPrincipal CreateSaleTestActor(
        string userId,
        string email,
        string role)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Name, email),
            new Claim(ClaimTypes.Role, role)
        ], "TestAuthentication");

        return new ClaimsPrincipal(identity);
    }

    private async Task<SaleFixture> CreateSaleFixtureAsync(
        ApplicationDbContext db)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N")[..12];

        var category = new Category
        {
            Name = $"Sale Voiding Test Category {uniqueSuffix}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = new Product
        {
            SKU = $"VOID-{uniqueSuffix}",
            Name = $"Sale Voiding Test Product {uniqueSuffix}",
            CostPrice = 10m,
            SellingPrice = 20m,
            CategoryId = category.Id,
            QuantityInStock = 7,
            MinimumStockLevel = 2,
            IsActive = true
        };

        db.Products.Add(product);
        await db.SaveChangesAsync();

        var sale = new Sale
        {
            SaleNumber = $"SF-VOID-{uniqueSuffix}",
            ProcessedByUserId = _admin.Id,
            ProcessedByName = "Test Administrator",
            Subtotal = 60m,
            DiscountAmount = 0m,
            TotalAmount = 60m,
            Status = SaleStatus.Completed,
            PaymentStatus = PaymentStatus.PartiallyPaid,
            CreatedAt = DateTime.UtcNow,
            Items =
            [
                new SaleItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    SKU = product.SKU,
                    UnitPrice = 20m,
                    UnitCostPrice = 10m,
                    Quantity = 1,
                    LineTotal = 20m
                },
                new SaleItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    SKU = product.SKU,
                    UnitPrice = 20m,
                    UnitCostPrice = 10m,
                    Quantity = 2,
                    LineTotal = 40m
                }
            ],
            Payments =
            [
                new SalePayment
                {
                    Amount = 20m,
                    Method = PaymentMethod.Cash,
                    Reference = $"VOID-TEST-PAYMENT-{uniqueSuffix}",
                    ReceivedAt = DateTime.UtcNow,
                    ReceivedByUserId = _admin.Id,
                    ReceivedByName = "Test Administrator"
                }
            ]
        };

        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        // Preserve a record of the original stock issued during the sale.
        db.InventoryTransactions.Add(new InventoryTransaction
        {
            ProductId = product.Id,
            SaleId = sale.Id,
            TransactionType = InventoryTransactionType.StockIssued,
            Quantity = 3,
            PreviousQuantity = 10,
            NewQuantity = 7,
            Notes = "Original sale stock issue",
            CreatedAt = sale.CreatedAt,
            CreatedByUserId = _admin.Id
        });

        await db.SaveChangesAsync();

        return new SaleFixture(sale.Id, product.Id);
    }

    [TestMethod]
    public async Task AdminCanVoidSaleAndRestoreInventoryWithAuditRecord()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSaleFixtureAsync(db);

        var actor = CreateSaleTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var result = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            "  Customer requested cancellation.  ");

        Assert.IsTrue(
            result.Succeeded,
            $"Sale voiding failed: {result.Code} - {result.Detail}");

        Assert.AreEqual(SalesService.Voided, result.Code);

        db.ChangeTracker.Clear();

        var sale = await db.Sales
            .Include(item => item.Items)
            .Include(item => item.Payments)
            .SingleAsync(item => item.Id == fixture.SaleId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(SaleStatus.Voided, sale.Status);
        Assert.AreEqual(PaymentStatus.PartiallyPaid, sale.PaymentStatus);

        Assert.AreEqual(_admin.Id, sale.VoidedByUserId);
        Assert.AreEqual("Test Administrator", sale.VoidedByName);
        Assert.AreEqual(
            "Customer requested cancellation.",
            sale.VoidReason);

        Assert.IsNotNull(sale.VoidedAt);

        // The original sale items must remain unchanged.
        Assert.AreEqual(2, sale.Items.Count);
        Assert.AreEqual(1, sale.Items.First(item => item.Quantity == 1).Quantity);
        Assert.AreEqual(2, sale.Items.First(item => item.Quantity == 2).Quantity);

        // The original payment must remain unchanged.
        Assert.AreEqual(1, sale.Payments.Count);
        Assert.AreEqual(20m, sale.Payments.Single().Amount);
        Assert.AreEqual(
            PaymentMethod.Cash,
            sale.Payments.Single().Method);

        // Three units are returned to the inventory.
        Assert.AreEqual(10, product.QuantityInStock);

        var originalTransactions = await db.InventoryTransactions
            .Where(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockIssued)
            .ToListAsync();

        Assert.AreEqual(1, originalTransactions.Count);
        Assert.AreEqual(3, originalTransactions.Single().Quantity);

        // Multiple sale lines for the same product produce one reversal.
        var returnTransactions = await db.InventoryTransactions
            .Where(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockReturned)
            .ToListAsync();

        Assert.AreEqual(1, returnTransactions.Count);

        var returnTransaction = returnTransactions.Single();

        Assert.AreEqual(fixture.ProductId, returnTransaction.ProductId);
        Assert.AreEqual(3, returnTransaction.Quantity);
        Assert.AreEqual(7, returnTransaction.PreviousQuantity);
        Assert.AreEqual(10, returnTransaction.NewQuantity);
        Assert.AreEqual(_admin.Id, returnTransaction.CreatedByUserId);
        StringAssert.Contains(
            returnTransaction.Notes!,
            "Customer requested cancellation.");
    }

    [TestMethod]
    public async Task EmployeeCannotVoidSaleOrRestoreInventory()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSaleFixtureAsync(db);

        var actor = CreateSaleTestActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var result = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            "Employee attempted to void this sale.");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SalesService.Forbidden, result.Code);

        db.ChangeTracker.Clear();

        var sale = await db.Sales
            .SingleAsync(item => item.Id == fixture.SaleId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(SaleStatus.Completed, sale.Status);
        Assert.AreEqual(7, product.QuantityInStock);

        Assert.AreEqual(
            0,
            await db.InventoryTransactions.CountAsync(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockReturned));
    }

    [TestMethod]
    public async Task SaleCannotBeVoidedWithoutAReason()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSaleFixtureAsync(db);

        var actor = CreateSaleTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var missingReasonResult = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            null);

        var blankReasonResult = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            "   ");

        Assert.IsFalse(missingReasonResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, missingReasonResult.Code);

        Assert.IsFalse(blankReasonResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, blankReasonResult.Code);

        db.ChangeTracker.Clear();

        var sale = await db.Sales
            .SingleAsync(item => item.Id == fixture.SaleId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(SaleStatus.Completed, sale.Status);
        Assert.AreEqual(7, product.QuantityInStock);
        Assert.IsNull(sale.VoidReason);

        Assert.AreEqual(
            0,
            await db.InventoryTransactions.CountAsync(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockReturned));
    }

    [TestMethod]
    public async Task SaleCannotBeVoidedMoreThanOnce()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSaleFixtureAsync(db);

        var actor = CreateSaleTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var firstResult = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            "First authorized void.");

        Assert.IsTrue(
            firstResult.Succeeded,
            $"First void failed: {firstResult.Code} - {firstResult.Detail}");

        var secondResult = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            "Second void attempt.");

        Assert.IsFalse(secondResult.Succeeded);
        Assert.AreEqual(SalesService.InvalidStatus, secondResult.Code);

        db.ChangeTracker.Clear();

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        var sale = await db.Sales
            .SingleAsync(item => item.Id == fixture.SaleId);

        Assert.AreEqual(10, product.QuantityInStock);
        Assert.AreEqual(SaleStatus.Voided, sale.Status);
        Assert.AreEqual("First authorized void.", sale.VoidReason);

        Assert.AreEqual(
            1,
            await db.InventoryTransactions.CountAsync(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockReturned));
    }

    [TestMethod]
    public async Task SaleVoidReasonCannotExceed500Characters()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSaleFixtureAsync(db);

        var actor = CreateSaleTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var result = await service.VoidSaleAsync(
            actor,
            fixture.SaleId,
            new string('A', 501));

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SalesService.Validation, result.Code);

        db.ChangeTracker.Clear();

        var sale = await db.Sales
            .SingleAsync(item => item.Id == fixture.SaleId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(SaleStatus.Completed, sale.Status);
        Assert.AreEqual(7, product.QuantityInStock);
        Assert.IsNull(sale.VoidReason);

        Assert.AreEqual(
            0,
            await db.InventoryTransactions.CountAsync(item =>
                item.SaleId == fixture.SaleId &&
                item.TransactionType == InventoryTransactionType.StockReturned));
    }
}
