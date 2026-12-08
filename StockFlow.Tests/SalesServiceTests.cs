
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
    private sealed record SalesOrderFixture(int OrderId, int ProductId);

    private static ClaimsPrincipal CreateSalesServiceActor(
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

    private async Task<int> CreateSalesPaymentFixtureAsync(
        ApplicationDbContext db,
        decimal totalAmount = 100m,
        SaleStatus status = SaleStatus.Completed)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N");
        var isVoided = status == SaleStatus.Voided;

        var sale = new Sale
        {
            SaleNumber = $"SF-PAYMENT-{uniqueSuffix[..12]}",
            ProcessedByUserId = _admin.Id,
            ProcessedByName = "Test Administrator",
            Subtotal = totalAmount,
            DiscountAmount = 0m,
            TotalAmount = totalAmount,
            Status = status,
            PaymentStatus = PaymentStatus.Unpaid,
            CreatedAt = DateTime.UtcNow,
            VoidReason = isVoided ? "Test void reason" : null,
            VoidedAt = isVoided ? DateTime.UtcNow : null
        };

        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        return sale.Id;
    }

    private async Task<SalesOrderFixture> CreateSalesOrderFixtureAsync(
        ApplicationDbContext db,
        OrderStatus status,
        int stock,
        params (int Quantity, decimal UnitPrice)[] lines)
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N");

        var category = new Category
        {
            Name = $"Sales Test Category {uniqueSuffix}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = new Product
        {
            SKU = $"SALES-{uniqueSuffix[..12]}",
            Name = $"Sales Service Test Product {uniqueSuffix[..8]}",
            CostPrice = 10m,
            SellingPrice = 20m,
            CategoryId = category.Id,
            QuantityInStock = stock,
            MinimumStockLevel = 2,
            IsActive = true
        };

        db.Products.Add(product);
        await db.SaveChangesAsync();

        var subtotal = lines.Sum(line => line.Quantity * line.UnitPrice);

        var order = new Order
        {
            OrderNumber = $"SF-ORDER-{uniqueSuffix[..12]}",
            CreatedByUserId = _admin.Id,
            CreatedByName = "Test Administrator",
            CustomerName = "Test Customer",
            CustomerPhone = "+2348012345678",
            Subtotal = subtotal,
            DiscountAmount = 0m,
            TotalAmount = subtotal,
            Status = status,
            CreatedAt = DateTime.UtcNow
        };

        foreach (var line in lines)
        {
            order.Items.Add(new OrderItem
            {
                Order = order,
                ProductId = product.Id,
                ProductName = product.Name,
                SKU = product.SKU,
                UnitPrice = line.UnitPrice,
                UnitCostPrice = product.CostPrice,
                Quantity = line.Quantity,
                LineTotal = line.Quantity * line.UnitPrice
            });
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync();

        return new SalesOrderFixture(order.Id, product.Id);
    }

    [TestMethod]
    public async Task EmployeeCanRecordPartialAndFinalPayments()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var saleId = await CreateSalesPaymentFixtureAsync(db);

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var partialResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            40m,
            PaymentMethod.Cash,
            "PARTIAL-PAYMENT");

        Assert.IsTrue(
            partialResult.Succeeded,
            $"Partial payment failed: {partialResult.Code} - {partialResult.Detail}");

        Assert.AreEqual(SalesService.PaymentRecorded, partialResult.Code);

        var finalResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            60m,
            PaymentMethod.BankTransfer,
            "FINAL-PAYMENT");

        Assert.IsTrue(
            finalResult.Succeeded,
            $"Final payment failed: {finalResult.Code} - {finalResult.Detail}");

        db.ChangeTracker.Clear();

        var sale = await db.Sales
            .Include(item => item.Payments)
            .SingleAsync(item => item.Id == saleId);

        Assert.AreEqual(PaymentStatus.Paid, sale.PaymentStatus);
        Assert.AreEqual(2, sale.Payments.Count);
        Assert.AreEqual(100m, sale.Payments.Sum(payment => payment.Amount));

        var partialPayment = sale.Payments.Single(
            payment => payment.Reference == "PARTIAL-PAYMENT");

        Assert.AreEqual(40m, partialPayment.Amount);
        Assert.AreEqual(PaymentMethod.Cash, partialPayment.Method);
        Assert.AreEqual(_employee.Id, partialPayment.ReceivedByUserId);
        Assert.AreEqual("Test Employee", partialPayment.ReceivedByName);

        var finalPayment = sale.Payments.Single(
            payment => payment.Reference == "FINAL-PAYMENT");

        Assert.AreEqual(60m, finalPayment.Amount);
        Assert.AreEqual(PaymentMethod.BankTransfer, finalPayment.Method);
        Assert.AreEqual(_employee.Id, finalPayment.ReceivedByUserId);
    }

    [TestMethod]
    public async Task PaymentCannotBeZeroOrNegative()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var saleId = await CreateSalesPaymentFixtureAsync(db);

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var zeroResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            0m,
            PaymentMethod.Cash,
            null);

        var negativeResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            -10m,
            PaymentMethod.Cash,
            null);

        Assert.IsFalse(zeroResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, zeroResult.Code);

        Assert.IsFalse(negativeResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, negativeResult.Code);

        Assert.AreEqual(
            0,
            await db.SalePayments.CountAsync(payment => payment.SaleId == saleId));
    }

    [TestMethod]
    public async Task PaymentRejectsInvalidMethodAndExcessiveReference()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var saleId = await CreateSalesPaymentFixtureAsync(db);

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var invalidMethodResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            20m,
            (PaymentMethod)999,
            "INVALID-METHOD");

        var excessiveReferenceResult = await service.RecordPaymentAsync(
            actor,
            saleId,
            20m,
            PaymentMethod.Cash,
            new string('R', 151));

        Assert.IsFalse(invalidMethodResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, invalidMethodResult.Code);

        Assert.IsFalse(excessiveReferenceResult.Succeeded);
        Assert.AreEqual(SalesService.Validation, excessiveReferenceResult.Code);

        Assert.AreEqual(
            0,
            await db.SalePayments.CountAsync(payment => payment.SaleId == saleId));
    }

    [TestMethod]
    public async Task PaymentCannotExceedOutstandingBalance()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var saleId = await CreateSalesPaymentFixtureAsync(db);

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var result = await service.RecordPaymentAsync(
            actor,
            saleId,
            100.01m,
            PaymentMethod.Cash,
            "OVERPAYMENT-TEST");

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SalesService.Overpayment, result.Code);

        Assert.AreEqual(
            0,
            await db.SalePayments.CountAsync(payment => payment.SaleId == saleId));

        var sale = await db.Sales.SingleAsync(item => item.Id == saleId);
        Assert.AreEqual(PaymentStatus.Unpaid, sale.PaymentStatus);
    }

    [TestMethod]
    public async Task PaymentCannotBeRecordedAgainstVoidedSale()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var saleId = await CreateSalesPaymentFixtureAsync(
            db,
            status: SaleStatus.Voided);

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var result = await service.RecordPaymentAsync(
            actor,
            saleId,
            20m,
            PaymentMethod.Cash,
            null);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SalesService.InvalidStatus, result.Code);

        Assert.AreEqual(
            0,
            await db.SalePayments.CountAsync(payment => payment.SaleId == saleId));
    }

    [TestMethod]
    public async Task OnlyConfirmedOrdersCanBeConverted()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var pendingFixture = await CreateSalesOrderFixtureAsync(
            db,
            OrderStatus.Pending,
            10,
            (2, 20m));

        var cancelledFixture = await CreateSalesOrderFixtureAsync(
            db,
            OrderStatus.Cancelled,
            10,
            (2, 20m));

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var pendingResult = await service.ConvertOrderAsync(
            actor,
            pendingFixture.OrderId);

        var cancelledResult = await service.ConvertOrderAsync(
            actor,
            cancelledFixture.OrderId);

        Assert.IsFalse(pendingResult.Succeeded);
        Assert.AreEqual(SalesService.InvalidStatus, pendingResult.Code);

        Assert.IsFalse(cancelledResult.Succeeded);
        Assert.AreEqual(SalesService.InvalidStatus, cancelledResult.Code);

        Assert.IsFalse(
            await db.Sales.AnyAsync(item =>
                item.OrderId == pendingFixture.OrderId));

        Assert.IsFalse(
            await db.Sales.AnyAsync(item =>
                item.OrderId == cancelledFixture.OrderId));
    }

    [TestMethod]
    public async Task EmployeeCanConvertConfirmedOrderAndInventoryIsDeducted()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSalesOrderFixtureAsync(
            db,
            OrderStatus.Confirmed,
            10,
            (2, 20m),
            (3, 20m));

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var result = await service.ConvertOrderAsync(
            actor,
            fixture.OrderId);

        Assert.IsTrue(
            result.Succeeded,
            $"Order conversion failed: {result.Code} - {result.Detail}");

        Assert.AreEqual(SalesService.Converted, result.Code);

        db.ChangeTracker.Clear();

        var order = await db.Orders
            .SingleAsync(item => item.Id == fixture.OrderId);

        var sale = await db.Sales
            .Include(item => item.Items)
            .SingleAsync(item => item.OrderId == fixture.OrderId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(OrderStatus.Converted, order.Status);
        Assert.IsNotNull(order.ConvertedAt);

        Assert.AreEqual(SaleStatus.Completed, sale.Status);
        Assert.AreEqual(PaymentStatus.Unpaid, sale.PaymentStatus);
        Assert.AreEqual(_employee.Id, sale.ProcessedByUserId);
        Assert.AreEqual(100m, sale.Subtotal);
        Assert.AreEqual(100m, sale.TotalAmount);

        Assert.AreEqual(2, sale.Items.Count);
        Assert.AreEqual(20m, sale.Items.First().UnitPrice);
        Assert.AreEqual(10m, sale.Items.First().UnitCostPrice);

        Assert.AreEqual(5, product.QuantityInStock);

        var stockTransactions = await db.InventoryTransactions
            .Where(item =>
                item.SaleId == sale.Id &&
                item.TransactionType == InventoryTransactionType.StockIssued)
            .ToListAsync();

        Assert.AreEqual(1, stockTransactions.Count);
        Assert.AreEqual(5, stockTransactions.Single().Quantity);
        Assert.AreEqual(10, stockTransactions.Single().PreviousQuantity);
        Assert.AreEqual(5, stockTransactions.Single().NewQuantity);
        Assert.AreEqual(_employee.Id, stockTransactions.Single().CreatedByUserId);
    }

    [TestMethod]
    public async Task ConversionRechecksStockAndRejectsInsufficientInventory()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSalesOrderFixtureAsync(
            db,
            OrderStatus.Confirmed,
            2,
            (3, 20m));

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var result = await service.ConvertOrderAsync(
            actor,
            fixture.OrderId);

        Assert.IsFalse(result.Succeeded);
        Assert.AreEqual(SalesService.InsufficientStock, result.Code);

        db.ChangeTracker.Clear();

        var order = await db.Orders
            .SingleAsync(item => item.Id == fixture.OrderId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(OrderStatus.Confirmed, order.Status);
        Assert.IsNull(order.ConvertedAt);
        Assert.AreEqual(2, product.QuantityInStock);

        Assert.IsFalse(
            await db.Sales.AnyAsync(item =>
                item.OrderId == fixture.OrderId));

        Assert.AreEqual(
            0,
            await db.InventoryTransactions.CountAsync(item =>
                item.ProductId == fixture.ProductId));
    }

    [TestMethod]
    public async Task OrderCannotBeConvertedMoreThanOnce()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<SalesService>();

        var fixture = await CreateSalesOrderFixtureAsync(
            db,
            OrderStatus.Confirmed,
            10,
            (3, 20m));

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var firstResult = await service.ConvertOrderAsync(
            actor,
            fixture.OrderId);

        Assert.IsTrue(
            firstResult.Succeeded,
            $"First conversion failed: {firstResult.Code} - {firstResult.Detail}");

        var secondResult = await service.ConvertOrderAsync(
            actor,
            fixture.OrderId);

        Assert.IsFalse(secondResult.Succeeded);
        Assert.AreEqual(SalesService.Duplicate, secondResult.Code);

        db.ChangeTracker.Clear();

        var order = await db.Orders
            .SingleAsync(item => item.Id == fixture.OrderId);

        var product = await db.Products
            .SingleAsync(item => item.Id == fixture.ProductId);

        Assert.AreEqual(OrderStatus.Converted, order.Status);
        Assert.AreEqual(7, product.QuantityInStock);
        Assert.AreEqual(
            1,
            await db.Sales.CountAsync(item => item.OrderId == fixture.OrderId));

        Assert.AreEqual(
            1,
            await db.InventoryTransactions.CountAsync(item =>
                item.ProductId == fixture.ProductId &&
                item.TransactionType == InventoryTransactionType.StockIssued));
    }
}
