
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record ReportSummary(
    int SalesCount,
    decimal SalesRevenue,
    decimal PaymentsReceived,
    decimal OutstandingBalance,
    decimal CostOfGoodsSold,
    decimal GrossProfit,
    int PaidSalesCount,
    int PartiallyPaidSalesCount,
    int UnpaidSalesCount,
    int TotalProducts,
    int LowStockProducts,
    long TotalUnitsInStock,
    decimal StockValuation);

public sealed record TopProductReportItem(
    string ProductName,
    string SKU,
    long QuantitySold,
    decimal Revenue,
    decimal CostOfGoodsSold,
    decimal GrossProfit);

public sealed record LowStockReportItem(
    int ProductId,
    string ProductName,
    string SKU,
    string CategoryName,
    int QuantityInStock,
    int MinimumStockLevel);

public sealed record StockMovementReportItem(
    InventoryTransactionType TransactionType,
    int TransactionCount,
    long TotalQuantity);

public sealed record ReportsData(
    ReportSummary Summary,
    IReadOnlyList<TopProductReportItem> TopProducts,
    IReadOnlyList<LowStockReportItem> LowStockProducts,
    IReadOnlyList<StockMovementReportItem> StockMovements);

public sealed class ReportsService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuthorizationService _authorization;

    private sealed record ReportSaleItemRow(
        int Id,
        int SaleId,
        decimal SaleSubtotal,
        decimal SaleDiscount,
        int ProductId,
        string ProductName,
        string SKU,
        decimal LineTotal,
        decimal UnitCostPrice,
        int Quantity);

    public ReportsService(
        ApplicationDbContext db,
        IAuthorizationService authorization)
    {
        _db = db;
        _authorization = authorization;
    }

    public async Task<ReportsData?> GetReportAsync(
        ClaimsPrincipal actor,
        DateTime startDate,
        DateTime endDate)
    {
        var authorization = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.AdminPolicy);

        if (!authorization.Succeeded)
            return null;

        if (startDate.Date > endDate.Date)
            return null;

        var start = DateTime.SpecifyKind(
            startDate.Date,
            DateTimeKind.Utc);

        var endExclusive = DateTime.SpecifyKind(
            endDate.Date.AddDays(1),
            DateTimeKind.Utc);

        var salesQuery = _db.Sales
            .AsNoTracking()
            .Where(sale =>
                sale.Status == SaleStatus.Completed &&
                sale.CreatedAt >= start &&
                sale.CreatedAt < endExclusive);

        var salesCount = await salesQuery.CountAsync();

        var salesRevenue = await salesQuery
            .SumAsync(sale => (decimal?)sale.TotalAmount) ?? 0m;

        var paidSalesCount = await salesQuery
            .CountAsync(sale =>
                sale.PaymentStatus == PaymentStatus.Paid);

        var partiallyPaidSalesCount = await salesQuery
            .CountAsync(sale =>
                sale.PaymentStatus == PaymentStatus.PartiallyPaid);

        var unpaidSalesCount = await salesQuery
            .CountAsync(sale =>
                sale.PaymentStatus == PaymentStatus.Unpaid);

        var paymentsReceived = await _db.SalePayments
            .AsNoTracking()
            .Where(payment =>
                payment.ReceivedAt >= start &&
                payment.ReceivedAt < endExclusive &&
                payment.Sale.Status == SaleStatus.Completed)
            .SumAsync(payment => (decimal?)payment.Amount) ?? 0m;

        var outstandingBalance = await salesQuery
            .Select(sale => new
            {
                sale.TotalAmount,
                AmountPaid = sale.Payments.Sum(
                    payment => (decimal?)payment.Amount) ?? 0m
            })
            .SumAsync(sale =>
                (decimal?)(sale.TotalAmount - sale.AmountPaid)) ?? 0m;

        var saleItems = await _db.SaleItems
            .AsNoTracking()
            .Where(item =>
                item.Sale.Status == SaleStatus.Completed &&
                item.Sale.CreatedAt >= start &&
                item.Sale.CreatedAt < endExclusive)
            .Select(item => new ReportSaleItemRow(
                item.Id,
                item.SaleId,
                item.Sale.Subtotal,
                item.Sale.DiscountAmount,
                item.ProductId,
                item.ProductName,
                item.SKU,
                item.LineTotal,
                item.UnitCostPrice,
                item.Quantity))
            .ToListAsync();

        var allocatedDiscounts = new Dictionary<int, decimal>();

        foreach (var saleGroup in saleItems.GroupBy(item => item.SaleId))
        {
            var items = saleGroup.ToList();

            var subtotal = items[0].SaleSubtotal;
            var discount = items[0].SaleDiscount;

            var allocations = AllocateSaleDiscount(
                items,
                subtotal,
                discount);

            foreach (var allocation in allocations)
            {
                allocatedDiscounts[allocation.Key] = allocation.Value;
            }
        }

        var costOfGoodsSold = saleItems.Sum(item =>
            item.UnitCostPrice * item.Quantity);

        var grossProfit = saleItems.Sum(item =>
            item.LineTotal -
            allocatedDiscounts[item.Id] -
            (item.UnitCostPrice * item.Quantity));

        var topProductRows = saleItems
            .GroupBy(item => new
            {
                item.ProductId,
                item.ProductName,
                item.SKU
            })
            .Select(group => new
            {
                ProductName = group.Key.ProductName,
                SKU = group.Key.SKU,
                QuantitySold = group.Sum(item => (long)item.Quantity),
                Revenue = group.Sum(item =>
                    item.LineTotal - allocatedDiscounts[item.Id]),
                CostOfGoodsSold = group.Sum(item =>
                    item.UnitCostPrice * item.Quantity),
                GrossProfit = group.Sum(item =>
                    item.LineTotal -
                    allocatedDiscounts[item.Id] -
                    (item.UnitCostPrice * item.Quantity))
            })
            .OrderByDescending(item => item.QuantitySold)
            .ThenByDescending(item => item.Revenue)
            .Take(10)
            .ToList();

        var topProducts = topProductRows
            .Select(item => new TopProductReportItem(
                item.ProductName,
                item.SKU,
                item.QuantitySold,
                item.Revenue,
                item.CostOfGoodsSold,
                item.GrossProfit))
            .ToList();

        var activeProducts = _db.Products
            .AsNoTracking()
            .Where(product => product.IsActive);

        var totalProducts = await activeProducts.CountAsync();

        var lowStockProductsCount = await activeProducts
            .CountAsync(product =>
                product.QuantityInStock <= product.MinimumStockLevel);

        var totalUnitsInStock = await activeProducts
            .SumAsync(product =>
                (long?)product.QuantityInStock) ?? 0L;

        var stockValuation = await activeProducts
            .SumAsync(product =>
                (decimal?)(product.QuantityInStock * product.CostPrice)) ?? 0m;

        var lowStockProducts = await activeProducts
            .Where(product =>
                product.QuantityInStock <= product.MinimumStockLevel)
            .OrderBy(product => product.QuantityInStock)
            .ThenBy(product => product.Name)
            .Select(product => new LowStockReportItem(
                product.Id,
                product.Name,
                product.SKU,
                product.Category.Name,
                product.QuantityInStock,
                product.MinimumStockLevel))
            .ToListAsync();

        var stockMovementRows = await _db.InventoryTransactions
            .AsNoTracking()
            .Where(transaction =>
                transaction.CreatedAt >= start &&
                transaction.CreatedAt < endExclusive)
            .GroupBy(transaction => transaction.TransactionType)
            .Select(group => new
            {
                TransactionType = group.Key,
                TransactionCount = group.Count(),
                TotalQuantity = group.Sum(
                    transaction => (long)transaction.Quantity)
            })
            .OrderBy(item => item.TransactionType)
            .ToListAsync();

        var stockMovements = stockMovementRows
            .Select(item => new StockMovementReportItem(
                item.TransactionType,
                item.TransactionCount,
                item.TotalQuantity))
            .ToList();

        var summary = new ReportSummary(
            salesCount,
            salesRevenue,
            paymentsReceived,
            outstandingBalance,
            costOfGoodsSold,
            grossProfit,
            paidSalesCount,
            partiallyPaidSalesCount,
            unpaidSalesCount,
            totalProducts,
            lowStockProductsCount,
            totalUnitsInStock,
            stockValuation);

        return new ReportsData(
            summary,
            topProducts,
            lowStockProducts,
            stockMovements);
    }

    private static Dictionary<int, decimal> AllocateSaleDiscount(
        IReadOnlyList<ReportSaleItemRow> items,
        decimal subtotal,
        decimal discount)
    {
        var allocations = new Dictionary<int, decimal>();

        foreach (var item in items)
        {
            allocations[item.Id] = 0m;
        }

        if (discount == 0m)
            return allocations;

        if (subtotal <= 0m ||
            discount < 0m ||
            discount > subtotal ||
            items.Any(item => item.LineTotal < 0m))
        {
            throw new InvalidOperationException(
                "A sale contains invalid subtotal, discount, or item totals.");
        }

        var allocationDetails = items
            .Select(item =>
            {
                var exactShare = discount * item.LineTotal / subtotal;
                var roundedDownShare =
                    decimal.Floor(exactShare * 100m) / 100m;

                return new
                {
                    item.Id,
                    Allocated = roundedDownShare,
                    Remainder = exactShare - roundedDownShare
                };
            })
            .ToList();

        foreach (var item in allocationDetails)
        {
            allocations[item.Id] = item.Allocated;
        }

        var allocatedTotal = allocationDetails.Sum(item => item.Allocated);
        var remainingCents = decimal.ToInt32(
            (discount - allocatedTotal) * 100m);

        var itemsReceivingExtraCent = allocationDetails
            .OrderByDescending(item => item.Remainder)
            .ThenBy(item => item.Id)
            .Take(remainingCents);

        foreach (var item in itemsReceivingExtraCent)
        {
            allocations[item.Id] += 0.01m;
        }

        return allocations;
    }
}
