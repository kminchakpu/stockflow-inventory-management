
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Tests;

public partial class AuthenticationAuthorizationTests
{
    [TestMethod]
    public async Task EmployeeCanCreatePendingOrderAndPriceSnapshotsArePreserved()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db, stock: 10, sellingPrice: 25m);
        var actor = CreatePrincipal(_employee, "Employee");

        var result = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 2)],
            5m,
            "Test order");

        Assert.IsTrue(result.Succeeded, result.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        await using var verificationDb =
            await CreateFreshOrdersDbContextAsync(scope.ServiceProvider);

        var order = await verificationDb.Orders
            .Include(o => o.Items)
            .SingleAsync(o => o.Id == orderId);

        Assert.AreEqual(OrderStatus.Pending, order.Status);
        Assert.AreEqual(50m, order.Subtotal);
        Assert.AreEqual(5m, order.DiscountAmount);
        Assert.AreEqual(45m, order.TotalAmount);
        Assert.AreEqual("Walk-in Customer", order.CustomerName);
        Assert.AreEqual(1, order.Items.Count);
        Assert.AreEqual(25m, order.Items.Single().UnitPrice);
        Assert.AreEqual(10m, order.Items.Single().UnitCostPrice);
        Assert.AreEqual(2, order.Items.Single().Quantity);

        var savedProduct = await verificationDb.Products
            .SingleAsync(p => p.Id == product.ProductId);

        Assert.AreEqual(10, savedProduct.QuantityInStock);
    }

    [TestMethod]
    public async Task AnonymousUserCannotCreateOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var result = await service.CreateAsync(
            anonymous,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(1, 1)],
            0m,
            null);

        Assert.IsFalse(result.Succeeded);
    }

    [TestMethod]
    public async Task EmployeeCanConfirmPendingOrderWithoutDeductingStock()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db, stock: 10);
        var actor = CreatePrincipal(_employee, "Employee");

        var createResult = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 3)],
            0m,
            null);

        Assert.IsTrue(createResult.Succeeded, createResult.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        var confirmResult = await service.ConfirmAsync(actor, orderId);

        Assert.IsTrue(confirmResult.Succeeded, confirmResult.Detail);

        await using var verificationDb =
            await CreateFreshOrdersDbContextAsync(scope.ServiceProvider);

        var order = await verificationDb.Orders.SingleAsync(o => o.Id == orderId);
        var savedProduct = await verificationDb.Products
            .SingleAsync(p => p.Id == product.ProductId);

        Assert.AreEqual(OrderStatus.Confirmed, order.Status);
        Assert.AreEqual(_employee.Id, order.ConfirmedByUserId);
        Assert.IsNotNull(order.ConfirmedAt);
        Assert.AreEqual(10, savedProduct.QuantityInStock);
    }

    [TestMethod]
    public async Task ConfirmRejectsOrderWhenStockIsInsufficient()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db, stock: 2);
        var actor = CreatePrincipal(_employee, "Employee");

        var createResult = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 3)],
            0m,
            null);

        Assert.IsTrue(createResult.Succeeded, createResult.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        var confirmResult = await service.ConfirmAsync(actor, orderId);

        Assert.IsFalse(confirmResult.Succeeded);

        await using var verificationDb =
            await CreateFreshOrdersDbContextAsync(scope.ServiceProvider);

        var order = await verificationDb.Orders.SingleAsync(o => o.Id == orderId);
        var savedProduct = await verificationDb.Products
            .SingleAsync(p => p.Id == product.ProductId);

        Assert.AreEqual(OrderStatus.Pending, order.Status);
        Assert.AreEqual(2, savedProduct.QuantityInStock);
    }

    [TestMethod]
    public async Task EmployeeCanCancelPendingOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db);
        var actor = CreatePrincipal(_employee, "Employee");

        var createResult = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 1)],
            0m,
            null);

        Assert.IsTrue(createResult.Succeeded, createResult.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        var cancelResult = await service.CancelAsync(actor, orderId);

        Assert.IsTrue(cancelResult.Succeeded, cancelResult.Detail);

        await using var verificationDb =
            await CreateFreshOrdersDbContextAsync(scope.ServiceProvider);

        var order = await verificationDb.Orders.SingleAsync(o => o.Id == orderId);

        Assert.AreEqual(OrderStatus.Cancelled, order.Status);
        Assert.IsNotNull(order.UpdatedAt);
    }

    [TestMethod]
    public async Task EmployeeCanCancelConfirmedOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db);
        var actor = CreatePrincipal(_employee, "Employee");

        var createResult = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 1)],
            0m,
            null);

        Assert.IsTrue(createResult.Succeeded, createResult.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        var confirmResult = await service.ConfirmAsync(actor, orderId);
        Assert.IsTrue(confirmResult.Succeeded, confirmResult.Detail);

        var cancelResult = await service.CancelAsync(actor, orderId);

        Assert.IsTrue(cancelResult.Succeeded, cancelResult.Detail);

        await using var verificationDb =
            await CreateFreshOrdersDbContextAsync(scope.ServiceProvider);

        var order = await verificationDb.Orders.SingleAsync(o => o.Id == orderId);

        Assert.AreEqual(OrderStatus.Cancelled, order.Status);
    }

    [TestMethod]
    public async Task CreateRejectsDuplicateProductLines()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db);
        var actor = CreatePrincipal(_employee, "Employee");

        var result = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [
                new OrderItemInput(product.ProductId, 1),
                new OrderItemInput(product.ProductId, 2)
            ],
            0m,
            null);

        Assert.IsFalse(result.Succeeded);

        Assert.IsFalse(await db.Orders.AnyAsync(order =>
            order.Items.Any(item => item.ProductId == product.ProductId)));
    }

    [TestMethod]
    public async Task CreateRejectsDiscountGreaterThanSubtotal()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db, sellingPrice: 20m);
        var actor = CreatePrincipal(_employee, "Employee");

        var result = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 1)],
            21m,
            null);

        Assert.IsFalse(result.Succeeded);

        Assert.IsFalse(await db.Orders.AnyAsync(order =>
            order.Items.Any(item => item.ProductId == product.ProductId)));
    }

    [TestMethod]
    public async Task CancelRejectsAlreadyCancelledOrder()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<OrdersService>();
        var product = await CreateOrdersTestProductAsync(db);
        var actor = CreatePrincipal(_employee, "Employee");

        var createResult = await service.CreateAsync(
            actor,
            null,
            "Walk-in Customer",
            null,
            [new OrderItemInput(product.ProductId, 1)],
            0m,
            null);

        Assert.IsTrue(createResult.Succeeded, createResult.Detail);

        var orderId = await GetOrderIdForProductAsync(db, product.ProductId);

        var firstCancelResult = await service.CancelAsync(actor, orderId);
        Assert.IsTrue(firstCancelResult.Succeeded, firstCancelResult.Detail);

        var secondCancelResult = await service.CancelAsync(actor, orderId);

        Assert.IsFalse(secondCancelResult.Succeeded);
    }

    private static async Task<int> GetOrderIdForProductAsync(
        ApplicationDbContext db,
        int productId)
    {
        return await db.Orders
            .Where(order => order.Items.Any(item =>
                item.ProductId == productId))
            .Select(order => order.Id)
            .SingleAsync();
    }

    private static async Task<ApplicationDbContext> CreateFreshOrdersDbContextAsync(
        IServiceProvider services)
    {
        var contextFactory =
            services.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();

        return await contextFactory.CreateDbContextAsync();
    }

    private static async Task<(int ProductId, decimal SellingPrice)> CreateOrdersTestProductAsync(
        ApplicationDbContext db,
        int stock = 10,
        decimal sellingPrice = 25m)
    {
        var suffix = Guid.NewGuid().ToString("N");

        var category = new Category
        {
            Name = $"Orders Test Category {suffix}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = new Product
        {
            SKU = $"ORD-{suffix[..12]}",
            Name = $"Orders Test Product {suffix[..8]}",
            CostPrice = 10m,
            SellingPrice = sellingPrice,
            CategoryId = category.Id,
            QuantityInStock = stock,
            MinimumStockLevel = 1,
            IsActive = true
        };

        db.Products.Add(product);
        await db.SaveChangesAsync();

        return (product.Id, product.SellingPrice);
    }
}
