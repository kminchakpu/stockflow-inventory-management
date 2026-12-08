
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
    private async Task<DateTime> FindUnusedReportsDateAsync(
        ApplicationDbContext db)
    {
        DateTime startDate;

        do
        {
            startDate = DateTime.UtcNow.Date
                .AddYears(10)
                .AddDays(Random.Shared.Next(1, 100_000));
        }
        while (
            await db.Sales.AnyAsync(sale =>
                sale.CreatedAt >= startDate &&
                sale.CreatedAt < startDate.AddDays(3))
            ||
            await db.InventoryTransactions.AnyAsync(transaction =>
                transaction.CreatedAt >= startDate &&
                transaction.CreatedAt < startDate.AddDays(3)));

        return startDate;
    }

    private async Task<Product> CreateReportsProductAsync(
        ApplicationDbContext db,
        string suffix,
        decimal costPrice,
        int quantityInStock,
        int minimumStockLevel,
        bool isActive = true)
    {
        var category = new Category
        {
            Name = $"Reports Category {suffix}"
        };

        db.Categories.Add(category);
        await db.SaveChangesAsync();

        var product = new Product
        {
            SKU = $"RPT-{suffix}",
            Name = $"Reports Product {suffix}",
            CostPrice = costPrice,
            SellingPrice = costPrice * 2m,
            CategoryId = category.Id,
            QuantityInStock = quantityInStock,
            MinimumStockLevel = minimumStockLevel,
            IsActive = isActive
        };

        db.Products.Add(product);
        await db.SaveChangesAsync();

        return product;
    }

    private async Task<Sale> CreateReportsSaleAsync(
        ApplicationDbContext db,
        string suffix,
        DateTime createdAt,
        decimal totalAmount,
        SaleStatus status,
        PaymentStatus paymentStatus,
        params (Product Product, int Quantity, decimal UnitPrice)[] items)
    {
        var isVoided = status == SaleStatus.Voided;

        var sale = new Sale
        {
            SaleNumber = $"RPT-SALE-{suffix}",
            ProcessedByUserId = _admin.Id,
            ProcessedByName = "Test Administrator",
            Subtotal = totalAmount,
            DiscountAmount = 0m,
            TotalAmount = totalAmount,
            Status = status,
            PaymentStatus = paymentStatus,
            CreatedAt = createdAt,
            VoidReason = isVoided ? "Test void reason" : null,
            VoidedAt = isVoided ? createdAt : null
        };

        foreach (var item in items)
        {
            sale.Items.Add(new SaleItem
            {
                ProductId = item.Product.Id,
                ProductName = item.Product.Name,
                SKU = item.Product.SKU,
                UnitPrice = item.UnitPrice,
                UnitCostPrice = item.Product.CostPrice,
                Quantity = item.Quantity,
                LineTotal = item.Quantity * item.UnitPrice
            });
        }

        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        return sale;
    }

    private async Task<Sale> CreateDiscountedReportsSaleAsync(
        ApplicationDbContext db,
        string suffix,
        DateTime createdAt,
        decimal subtotal,
        decimal discountAmount,
        PaymentStatus paymentStatus,
        params (Product Product, int Quantity, decimal UnitPrice)[] items)
    {
        var sale = new Sale
        {
            SaleNumber = $"RPT-DISCOUNT-{suffix}",
            ProcessedByUserId = _admin.Id,
            ProcessedByName = "Test Administrator",
            Subtotal = subtotal,
            DiscountAmount = discountAmount,
            TotalAmount = subtotal - discountAmount,
            Status = SaleStatus.Completed,
            PaymentStatus = paymentStatus,
            CreatedAt = createdAt
        };

        foreach (var item in items)
        {
            sale.Items.Add(new SaleItem
            {
                ProductId = item.Product.Id,
                ProductName = item.Product.Name,
                SKU = item.Product.SKU,
                UnitPrice = item.UnitPrice,
                UnitCostPrice = item.Product.CostPrice,
                Quantity = item.Quantity,
                LineTotal = item.Quantity * item.UnitPrice
            });
        }

        db.Sales.Add(sale);
        await db.SaveChangesAsync();

        return sale;
    }

    private async Task AddReportsPaymentAsync(
        ApplicationDbContext db,
        int saleId,
        decimal amount,
        DateTime receivedAt)
    {
        db.SalePayments.Add(new SalePayment
        {
            SaleId = saleId,
            Amount = amount,
            Method = PaymentMethod.Cash,
            ReceivedAt = receivedAt,
            ReceivedByUserId = _employee.Id,
            ReceivedByName = "Test Employee"
        });

        await db.SaveChangesAsync();
    }

    [TestMethod]
    public async Task AdminCanRetrieveReportsWithCorrectFinancialAndInventoryCalculations()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var existingActiveProducts = db.Products
            .AsNoTracking()
            .Where(product => product.IsActive);

        var existingTotalProducts =
            await existingActiveProducts.CountAsync();

        var existingLowStockProducts =
            await existingActiveProducts.CountAsync(product =>
                product.QuantityInStock <= product.MinimumStockLevel);

        var existingTotalUnitsInStock =
            await existingActiveProducts.SumAsync(product =>
                (long?)product.QuantityInStock) ?? 0L;

        var existingStockValuation =
            await existingActiveProducts.SumAsync(product =>
                (decimal?)(product.QuantityInStock * product.CostPrice)) ?? 0m;

        var startDate = await FindUnusedReportsDateAsync(db);
        var endDate = startDate.AddDays(1);

        var productA = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            10m,
            5,
            2);

        var productB = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            5m,
            0,
            1);

        await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            2m,
            100,
            5,
            false);

        var partialSale = await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(10),
            100m,
            SaleStatus.Completed,
            PaymentStatus.PartiallyPaid,
            (productA, 4, 20m),
            (productB, 2, 10m));

        var paidSale = await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            endDate.AddHours(12),
            50m,
            SaleStatus.Completed,
            PaymentStatus.Paid,
            (productA, 2, 25m));

        var unpaidSale = await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            endDate.AddHours(14),
            30m,
            SaleStatus.Completed,
            PaymentStatus.Unpaid,
            (productB, 1, 30m));

        var voidedSale = await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(11),
            300m,
            SaleStatus.Voided,
            PaymentStatus.Unpaid,
            (productA, 1, 300m));

        var outsideSale = await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            endDate.AddDays(1).AddHours(1),
            500m,
            SaleStatus.Completed,
            PaymentStatus.Unpaid,
            (productA, 1, 500m));

        await AddReportsPaymentAsync(
            db,
            partialSale.Id,
            40m,
            startDate.AddHours(11));

        await AddReportsPaymentAsync(
            db,
            paidSale.Id,
            50m,
            endDate.AddHours(13));

        await AddReportsPaymentAsync(
            db,
            voidedSale.Id,
            300m,
            startDate.AddHours(12));

        await AddReportsPaymentAsync(
            db,
            outsideSale.Id,
            500m,
            endDate.AddDays(1).AddHours(2));

        db.InventoryTransactions.AddRange(
            new InventoryTransaction
            {
                ProductId = productA.Id,
                TransactionType = InventoryTransactionType.StockReceived,
                Quantity = 10,
                PreviousQuantity = 0,
                NewQuantity = 10,
                Notes = "Reports test stock receipt",
                CreatedAt = startDate.AddHours(9),
                CreatedByUserId = _admin.Id
            },
            new InventoryTransaction
            {
                ProductId = productA.Id,
                TransactionType = InventoryTransactionType.StockIssued,
                Quantity = 6,
                PreviousQuantity = 11,
                NewQuantity = 5,
                Notes = "Reports test stock issue",
                CreatedAt = endDate.AddHours(10),
                CreatedByUserId = _employee.Id
            },
            new InventoryTransaction
            {
                ProductId = productB.Id,
                TransactionType = InventoryTransactionType.Adjustment,
                Quantity = 2,
                PreviousQuantity = 0,
                NewQuantity = 2,
                Notes = "Reports test adjustment",
                CreatedAt = endDate.AddDays(1).AddHours(1),
                CreatedByUserId = _admin.Id
            });

        await db.SaveChangesAsync();

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var report = await service.GetReportAsync(
            actor,
            startDate,
            endDate);

        Assert.IsNotNull(report);

        var summary = report.Summary;

        Assert.AreEqual(3, summary.SalesCount);
        Assert.AreEqual(180m, summary.SalesRevenue);
        Assert.AreEqual(90m, summary.PaymentsReceived);
        Assert.AreEqual(90m, summary.OutstandingBalance);
        Assert.AreEqual(75m, summary.CostOfGoodsSold);
        Assert.AreEqual(105m, summary.GrossProfit);

        Assert.AreEqual(1, summary.PaidSalesCount);
        Assert.AreEqual(1, summary.PartiallyPaidSalesCount);
        Assert.AreEqual(1, summary.UnpaidSalesCount);

        Assert.AreEqual(
            existingTotalProducts + 2,
            summary.TotalProducts);

        Assert.AreEqual(
            existingLowStockProducts + 1,
            summary.LowStockProducts);

        Assert.AreEqual(
            existingTotalUnitsInStock + 5L,
            summary.TotalUnitsInStock);

        Assert.AreEqual(
            existingStockValuation + 50m,
            summary.StockValuation);

        Assert.AreEqual(2, report.TopProducts.Count);

        var topProductA = report.TopProducts.Single(
            item => item.SKU == productA.SKU);

        Assert.AreEqual(6L, topProductA.QuantitySold);
        Assert.AreEqual(130m, topProductA.Revenue);
        Assert.AreEqual(60m, topProductA.CostOfGoodsSold);
        Assert.AreEqual(70m, topProductA.GrossProfit);

        var topProductB = report.TopProducts.Single(
            item => item.SKU == productB.SKU);

        Assert.AreEqual(3L, topProductB.QuantitySold);
        Assert.AreEqual(50m, topProductB.Revenue);
        Assert.AreEqual(15m, topProductB.CostOfGoodsSold);
        Assert.AreEqual(35m, topProductB.GrossProfit);

        var lowStockProduct = report.LowStockProducts.Single(
            item => item.ProductId == productB.Id);

        Assert.AreEqual(0, lowStockProduct.QuantityInStock);
        Assert.AreEqual(1, lowStockProduct.MinimumStockLevel);

        Assert.AreEqual(2, report.StockMovements.Count);

        var receivedMovement = report.StockMovements.Single(
            item => item.TransactionType ==
                InventoryTransactionType.StockReceived);

        Assert.AreEqual(1, receivedMovement.TransactionCount);
        Assert.AreEqual(10L, receivedMovement.TotalQuantity);

        var issuedMovement = report.StockMovements.Single(
            item => item.TransactionType ==
                InventoryTransactionType.StockIssued);

        Assert.AreEqual(1, issuedMovement.TransactionCount);
        Assert.AreEqual(6L, issuedMovement.TotalQuantity);
    }

    [TestMethod]
    public async Task ReportAllocatesSaleDiscountProportionallyAcrossProducts()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var startDate = await FindUnusedReportsDateAsync(db);

        var productA = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            10m,
            10,
            2);

        var productB = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            5m,
            10,
            2);

        await CreateDiscountedReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(10),
            100m,
            10m,
            PaymentStatus.Unpaid,
            (productA, 2, 30m),
            (productB, 1, 40m));

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var report = await service.GetReportAsync(
            actor,
            startDate,
            startDate);

        Assert.IsNotNull(report);

        Assert.AreEqual(1, report.Summary.SalesCount);
        Assert.AreEqual(90m, report.Summary.SalesRevenue);
        Assert.AreEqual(25m, report.Summary.CostOfGoodsSold);
        Assert.AreEqual(65m, report.Summary.GrossProfit);

        var topProductA = report.TopProducts.Single(
            item => item.SKU == productA.SKU);

        Assert.AreEqual(54m, topProductA.Revenue);
        Assert.AreEqual(20m, topProductA.CostOfGoodsSold);
        Assert.AreEqual(34m, topProductA.GrossProfit);

        var topProductB = report.TopProducts.Single(
            item => item.SKU == productB.SKU);

        Assert.AreEqual(36m, topProductB.Revenue);
        Assert.AreEqual(5m, topProductB.CostOfGoodsSold);
        Assert.AreEqual(31m, topProductB.GrossProfit);

        Assert.AreEqual(
            report.Summary.SalesRevenue,
            report.TopProducts.Sum(item => item.Revenue));

        Assert.AreEqual(
            report.Summary.GrossProfit,
            report.TopProducts.Sum(item => item.GrossProfit));
    }

    [TestMethod]
    public async Task ReportDistributesRoundingRemainderDeterministically()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var startDate = await FindUnusedReportsDateAsync(db);

        var productA = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            0.25m,
            10,
            2);

        var productB = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            0.25m,
            10,
            2);

        var productC = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            0.25m,
            10,
            2);

        var sale = await CreateDiscountedReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(10),
            3m,
            0.01m,
            PaymentStatus.Unpaid,
            (productA, 1, 1m),
            (productB, 1, 1m),
            (productC, 1, 1m));

        var firstItemId = sale.Items.Min(item => item.Id);

        var firstItem = sale.Items.Single(
            item => item.Id == firstItemId);

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var report = await service.GetReportAsync(
            actor,
            startDate,
            startDate);

        Assert.IsNotNull(report);

        Assert.AreEqual(2.99m, report.Summary.SalesRevenue);
        Assert.AreEqual(0.75m, report.Summary.CostOfGoodsSold);
        Assert.AreEqual(2.24m, report.Summary.GrossProfit);

        var firstProduct = report.TopProducts.Single(
            item => item.SKU == firstItem.SKU);

        Assert.AreEqual(0.99m, firstProduct.Revenue);
        Assert.AreEqual(0.25m, firstProduct.CostOfGoodsSold);
        Assert.AreEqual(0.74m, firstProduct.GrossProfit);

        Assert.AreEqual(
            report.Summary.SalesRevenue,
            report.TopProducts.Sum(item => item.Revenue));

        Assert.AreEqual(
            report.Summary.CostOfGoodsSold,
            report.TopProducts.Sum(item => item.CostOfGoodsSold));

        Assert.AreEqual(
            report.Summary.GrossProfit,
            report.TopProducts.Sum(item => item.GrossProfit));
    }

    [TestMethod]
    public async Task EmployeeCannotRetrieveReports()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var actor = CreateSalesServiceActor(
            _employee.Id,
            _employee.Email!,
            Roles.Employee);

        var date = DateTime.UtcNow.Date;

        var report = await service.GetReportAsync(
            actor,
            date,
            date);

        Assert.IsNull(report);
    }

    [TestMethod]
    public async Task UnauthenticatedUserCannotRetrieveReports()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var actor = new ClaimsPrincipal(new ClaimsIdentity());

        var date = DateTime.UtcNow.Date;

        var report = await service.GetReportAsync(
            actor,
            date,
            date);

        Assert.IsNull(report);
    }

    [TestMethod]
    public async Task InvalidReportDateRangeIsRejected()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var startDate = DateTime.UtcNow.Date;
        var endDate = startDate.AddDays(-1);

        var report = await service.GetReportAsync(
            actor,
            startDate,
            endDate);

        Assert.IsNull(report);
    }

    [TestMethod]
    public async Task ReportsExcludeVoidedSalesAndSalesOutsideSelectedDates()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var startDate = await FindUnusedReportsDateAsync(db);
        var endDate = startDate.AddDays(2);

        var product = await CreateReportsProductAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            10m,
            10,
            2);

        await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(8),
            100m,
            SaleStatus.Completed,
            PaymentStatus.Unpaid,
            (product, 2, 50m));

        await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            endDate.AddDays(1).AddHours(1),
            200m,
            SaleStatus.Completed,
            PaymentStatus.Unpaid,
            (product, 4, 50m));

        await CreateReportsSaleAsync(
            db,
            Guid.NewGuid().ToString("N")[..12],
            startDate.AddHours(10),
            300m,
            SaleStatus.Voided,
            PaymentStatus.Unpaid,
            (product, 6, 50m));

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var report = await service.GetReportAsync(
            actor,
            startDate,
            endDate);

        Assert.IsNotNull(report);

        Assert.AreEqual(1, report.Summary.SalesCount);
        Assert.AreEqual(100m, report.Summary.SalesRevenue);
        Assert.AreEqual(20m, report.Summary.CostOfGoodsSold);
        Assert.AreEqual(80m, report.Summary.GrossProfit);

        Assert.AreEqual(1, report.TopProducts.Count);
        Assert.AreEqual(2L, report.TopProducts.Single().QuantitySold);
    }

    [TestMethod]
    public async Task EmptyDateRangeReturnsZeroSalesAndEmptyReportCollections()
    {
        await using var scope = _factory.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var service = scope.ServiceProvider.GetRequiredService<ReportsService>();

        var actor = CreateSalesServiceActor(
            _admin.Id,
            _admin.Email!,
            Roles.Admin);

        var startDate = await FindUnusedReportsDateAsync(db);
        var endDate = startDate.AddDays(1);

        var activeProducts = db.Products
            .AsNoTracking()
            .Where(product => product.IsActive);

        var expectedTotalProducts =
            await activeProducts.CountAsync();

        var expectedLowStockProducts =
            await activeProducts.CountAsync(product =>
                product.QuantityInStock <= product.MinimumStockLevel);

        var expectedTotalUnitsInStock =
            await activeProducts.SumAsync(product =>
                (long?)product.QuantityInStock) ?? 0L;

        var expectedStockValuation =
            await activeProducts.SumAsync(product =>
                (decimal?)(product.QuantityInStock * product.CostPrice)) ?? 0m;

        var report = await service.GetReportAsync(
            actor,
            startDate,
            endDate);

        Assert.IsNotNull(report);

        Assert.AreEqual(0, report.Summary.SalesCount);
        Assert.AreEqual(0m, report.Summary.SalesRevenue);
        Assert.AreEqual(0m, report.Summary.PaymentsReceived);
        Assert.AreEqual(0m, report.Summary.OutstandingBalance);
        Assert.AreEqual(0m, report.Summary.CostOfGoodsSold);
        Assert.AreEqual(0m, report.Summary.GrossProfit);

        Assert.AreEqual(0, report.Summary.PaidSalesCount);
        Assert.AreEqual(0, report.Summary.PartiallyPaidSalesCount);
        Assert.AreEqual(0, report.Summary.UnpaidSalesCount);

        Assert.AreEqual(
            expectedTotalProducts,
            report.Summary.TotalProducts);

        Assert.AreEqual(
            expectedLowStockProducts,
            report.Summary.LowStockProducts);

        Assert.AreEqual(
            expectedTotalUnitsInStock,
            report.Summary.TotalUnitsInStock);

        Assert.AreEqual(
            expectedStockValuation,
            report.Summary.StockValuation);

        Assert.AreEqual(0, report.TopProducts.Count);
        Assert.AreEqual(expectedLowStockProducts, report.LowStockProducts.Count);
        Assert.AreEqual(0, report.StockMovements.Count);
    }
}
