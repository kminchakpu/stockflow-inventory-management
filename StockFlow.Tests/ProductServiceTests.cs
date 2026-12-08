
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
    private static ClaimsPrincipal CreateProductTestActor(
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

    private static Product CreateProductTestProduct(
        Category category,
        string sku,
        string name,
        bool isActive)
    {
        return new Product
        {
            SKU = sku,
            Name = name,
            CostPrice = 10m,
            SellingPrice = 15m,
            Category = category,
            QuantityInStock = 50,
            MinimumStockLevel = 5,
            IsActive = isActive,
            CreatedAt = DateTime.UtcNow
        };
    }

    [TestMethod]
    public async Task AdminCreatingProductWithOpeningStockRecordsStockReceivedTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var category = new Category
        {
            Name = $"Opening Stock Test Category {Guid.NewGuid():N}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var actor = CreateProductTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var sku = $"OPEN-{Guid.NewGuid():N}";

        var result = await service.CreateAsync(
            actor,
            sku,
            "Opening Stock Product",
            null,
            10m,
            15m,
            category.Id,
            50,
            5);

        Assert.IsTrue(
            result.Succeeded,
            $"Product creation failed: {result.Code} - {result.Detail}");

        var productId = await db.Products
            .Where(p => p.SKU == sku)
            .Select(p => p.Id)
            .SingleAsync();

        await using var verificationDb =
            await scope.ServiceProvider
                .GetRequiredService<IDbContextFactory<ApplicationDbContext>>()
                .CreateDbContextAsync();

        var product = await verificationDb.Products
            .SingleAsync(p => p.Id == productId);

        Assert.AreEqual(50, product.QuantityInStock);

        var transaction = await verificationDb.InventoryTransactions
            .SingleAsync(t => t.ProductId == productId);

        Assert.AreEqual(
            InventoryTransactionType.StockReceived,
            transaction.TransactionType);

        Assert.AreEqual(50, transaction.Quantity);
        Assert.AreEqual(0, transaction.PreviousQuantity);
        Assert.AreEqual(50, transaction.NewQuantity);
        Assert.AreEqual("Opening stock at product creation", transaction.Notes);
        Assert.AreEqual(_admin.Id, transaction.CreatedByUserId);
        Assert.AreEqual(product.CreatedAt, transaction.CreatedAt);
    }

    [TestMethod]
    public async Task AdminCreatingProductWithZeroOpeningStockDoesNotCreateStockTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var category = new Category
        {
            Name = $"Zero Stock Test Category {Guid.NewGuid():N}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var actor = CreateProductTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var sku = $"ZERO-{Guid.NewGuid():N}";

        var result = await service.CreateAsync(
            actor,
            sku,
            "Zero Stock Product",
            null,
            10m,
            15m,
            category.Id,
            0,
            5);

        Assert.IsTrue(
            result.Succeeded,
            $"Product creation failed: {result.Code} - {result.Detail}");

        var productId = await db.Products
            .Where(p => p.SKU == sku)
            .Select(p => p.Id)
            .SingleAsync();

        await using var verificationDb =
            await scope.ServiceProvider
                .GetRequiredService<IDbContextFactory<ApplicationDbContext>>()
                .CreateDbContextAsync();

        var product = await verificationDb.Products
            .SingleAsync(p => p.Id == productId);

        Assert.AreEqual(0, product.QuantityInStock);

        Assert.AreEqual(
            0,
            await verificationDb.InventoryTransactions.CountAsync(t =>
                t.ProductId == productId));
    }

    [TestMethod]
    public async Task EmployeeCannotCreateProductOrOpeningStockTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var actor = CreateProductTestActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var sku = $"EMP-{Guid.NewGuid():N}";

        var transactionCountBefore =
            await db.InventoryTransactions.CountAsync();

        var result = await service.CreateAsync(
            actor,
            sku,
            "Employee Restricted Product",
            null,
            10m,
            15m,
            0,
            25,
            5);

        Assert.IsFalse(
            result.Succeeded,
            "An Employee must not be allowed to create products.");

        Assert.IsFalse(
            await db.Products.AnyAsync(p => p.SKU == sku));

        Assert.AreEqual(
            transactionCountBefore,
            await db.InventoryTransactions.CountAsync());
    }

    [TestMethod]
    public async Task EmployeeProductListReturnsOnlyActiveProducts()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var category = new Category
        {
            Name = $"Employee Product Category {Guid.NewGuid():N}",
            IsActive = true
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var activeProduct = CreateProductTestProduct(
            category,
            $"EMP-ACTIVE-{Guid.NewGuid():N}",
            "Active Employee Product",
            true);

        var inactiveProduct = CreateProductTestProduct(
            category,
            $"EMP-INACTIVE-{Guid.NewGuid():N}",
            "Inactive Employee Product",
            false);

        db.Products.AddRange(activeProduct, inactiveProduct);
        await db.SaveChangesAsync();

        var actor = CreateProductTestActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var results = await service.ListForEmployeeAsync(actor);

        var listedActiveProduct = results.SingleOrDefault(
            product => product.Id == activeProduct.Id);

        Assert.IsNotNull(listedActiveProduct);
        Assert.AreEqual(activeProduct.Name, listedActiveProduct.Name);

        Assert.IsFalse(
            results.Any(product => product.Id == inactiveProduct.Id));
    }

    [TestMethod]
    public void EmployeeProductListDoesNotExposeCostPrice()
    {
        var costPriceProperty = typeof(EmployeeProductListItem)
            .GetProperty(nameof(ProductListItem.CostPrice));

        Assert.IsNull(
            costPriceProperty,
            "The employee product DTO must not expose the product cost price.");
    }

    [TestMethod]
    public async Task EmployeeCannotUseAdminProductList()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();

        var actor = CreateProductTestActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var results = await service.ListAsync(
            actor,
            includeInactive: true);

        Assert.AreEqual(0, results.Count);
    }

    [TestMethod]
    public async Task AdminProductListReturnsFullDetailsAndCanIncludeInactiveProducts()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var category = new Category
        {
            Name = $"Admin Product Category {Guid.NewGuid():N}",
            IsActive = true
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var activeProduct = CreateProductTestProduct(
            category,
            $"ADMIN-ACTIVE-{Guid.NewGuid():N}",
            "Active Admin Product",
            true);

        var inactiveProduct = CreateProductTestProduct(
            category,
            $"ADMIN-INACTIVE-{Guid.NewGuid():N}",
            "Inactive Admin Product",
            false);

        db.Products.AddRange(activeProduct, inactiveProduct);
        await db.SaveChangesAsync();

        var actor = CreateProductTestActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var activeResults = await service.ListAsync(actor);
        var allResults = await service.ListAsync(
            actor,
            includeInactive: true);

        Assert.IsTrue(
            activeResults.Any(product => product.Id == activeProduct.Id));

        Assert.IsFalse(
            activeResults.Any(product => product.Id == inactiveProduct.Id));

        Assert.IsTrue(
            allResults.Any(product => product.Id == activeProduct.Id));

        Assert.IsTrue(
            allResults.Any(product => product.Id == inactiveProduct.Id));

        var listedProduct = allResults.Single(
            product => product.Id == activeProduct.Id);

        Assert.AreEqual(activeProduct.CostPrice, listedProduct.CostPrice);
        Assert.AreEqual(activeProduct.SellingPrice, listedProduct.SellingPrice);
    }

    [TestMethod]
    public async Task UnauthorizedUserCannotRetrieveEmployeeProductList()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ProductService>();
        var actor = new ClaimsPrincipal(new ClaimsIdentity());

        var results = await service.ListForEmployeeAsync(actor);

        Assert.AreEqual(0, results.Count);
    }
}
