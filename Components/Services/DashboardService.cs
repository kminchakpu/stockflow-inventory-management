using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record DashboardStockItem(
    int Id,
    string Name,
    string Sku,
    int Quantity,
    int MinimumStock);

public sealed record DashboardSaleItem(
    int Id,
    string SaleNumber,
    string CustomerName,
    string EmployeeName,
    DateTime SoldAt,
    decimal TotalAmount,
    string ProductSummary);

public sealed record AdminDashboardData(
    int ProductCount,
    int ActiveProductCount,
    int CustomerCount,
    int ActiveCustomerCount,
    int LowStockCount,
    long UnitsOnHand,
    decimal InventoryValue,
    int SaleCount,
    decimal SalesTotal,
    IReadOnlyList<DashboardStockItem> Inventory,
    IReadOnlyList<DashboardStockItem> LowStock,
    IReadOnlyList<DashboardSaleItem> RecentSales);

public sealed class DashboardService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuthorizationService _authorization;

    public DashboardService(ApplicationDbContext db, IAuthorizationService authorization)
    {
        _db = db;
        _authorization = authorization;
    }

    public async Task<AdminDashboardData?> GetAdminAsync(ClaimsPrincipal actor)
    {
        if (!await IsAdminAsync(actor))
            return null;

        var products = await _db.Products
            .AsNoTracking()
            .OrderBy(product => product.QuantityInStock)
            .ThenBy(product => product.Name)
            .Select(product => new
            {
                product.Id,
                product.Name,
                product.SKU,
                product.QuantityInStock,
                product.MinimumStockLevel,
                product.SellingPrice,
                product.IsActive
            })
            .ToListAsync();

        var active = products.Where(product => product.IsActive).ToList();
        var lowStock = active
            .Where(product => product.QuantityInStock <= product.MinimumStockLevel)
            .Select(product => new DashboardStockItem(
                product.Id,
                product.Name,
                product.SKU,
                product.QuantityInStock,
                product.MinimumStockLevel))
            .ToList();

        var completed = _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed);

        var saleCount = await completed.CountAsync();
        var salesTotal = saleCount == 0
            ? 0m
            : await completed.SumAsync(sale => sale.TotalAmount);

        var recentSales = await RecentSalesAsync(actor, 6);

        return new AdminDashboardData(
            products.Count,
            active.Count,
            await _db.Customers.CountAsync(),
            await _db.Customers.CountAsync(customer => customer.IsActive),
            lowStock.Count,
            active.Sum(product => (long)product.QuantityInStock),
            active.Sum(product => product.SellingPrice * product.QuantityInStock),
            saleCount,
            salesTotal,
            active.Take(6).Select(product => new DashboardStockItem(
                product.Id,
                product.Name,
                product.SKU,
                product.QuantityInStock,
                product.MinimumStockLevel)).ToList(),
            lowStock.Take(8).ToList(),
            recentSales);
    }

    public async Task<EmployeeWorkspaceData?> GetEmployeeAsync(ClaimsPrincipal actor)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return null;

        var completed = _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed);

        var saleCount = await completed.CountAsync();
        var salesTotal = saleCount == 0
            ? 0m
            : await completed.SumAsync(sale => sale.TotalAmount);

        return new EmployeeWorkspaceData(
            saleCount,
            salesTotal,
            await RecentSalesAsync(actor, 6));
    }

    public async Task<IReadOnlyList<DashboardSaleItem>> RecentSalesAsync(ClaimsPrincipal actor, int take)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return [];

        var sales = await _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed)
            .Include(sale => sale.Items)
            .OrderByDescending(sale => sale.CreatedAt)
            .ThenByDescending(sale => sale.Id)
            .Take(take)
            .ToListAsync();

        return sales.Select(sale => new DashboardSaleItem(
            sale.Id,
            sale.SaleNumber,
            string.IsNullOrWhiteSpace(sale.CustomerName) ? "Customer" : sale.CustomerName,
            sale.ProcessedByName,
            sale.CreatedAt,
            sale.TotalAmount,
            Summarize(sale.Items))).ToList();
    }

    private static string Summarize(IEnumerable<SaleItem> items)
    {
        var list = items.OrderBy(item => item.ProductName).ToList();

        if (list.Count == 0)
            return "No products";

        var shown = string.Join(", ", list.Take(3).Select(item => $"{item.ProductName} x {item.Quantity}"));

        return list.Count > 3 ? $"{shown} + {list.Count - 3} more" : shown;
    }

    private async Task<bool> IsAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(actor, StockFlowAuthorization.AdminPolicy);
        return result.Succeeded;
    }

    private async Task<bool> IsEmployeeOrAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(actor, StockFlowAuthorization.EmployeePolicy);
        return result.Succeeded;
    }
}

public sealed record EmployeeWorkspaceData(
    int SaleCount,
    decimal SalesTotal,
    IReadOnlyList<DashboardSaleItem> RecentSales);
