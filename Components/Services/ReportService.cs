using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StockFlow.Constants;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record StockReportLine(
    string Name,
    string Sku,
    int Quantity,
    int MinimumStock,
    decimal SellingPrice);

public sealed record SaleReportLine(
    int Id,
    string SaleNumber,
    string CustomerName,
    string EmployeeName,
    DateTime SoldAt,
    decimal TotalAmount,
    string ProductSummary);

public sealed record BusinessReport(
    int ProductCount,
    int ActiveProductCount,
    int CategoryCount,
    int CustomerCount,
    int ActiveCustomerCount,
    int? EmployeeCount,
    int LowStockCount,
    long UnitsOnHand,
    decimal InventoryValue,
    int CompletedSaleCount,
    decimal CompletedSalesTotal,
    IReadOnlyList<StockReportLine> LowestStock,
    IReadOnlyList<StockReportLine> LowStock,
    IReadOnlyList<SaleReportLine> RecentSales);

public sealed partial class ReportService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuthorizationService _authorization;
    private readonly UserManager<ApplicationUser> _users;

    public ReportService(
        ApplicationDbContext db,
        IAuthorizationService authorization,
        UserManager<ApplicationUser> users)
    {
        _db = db;
        _authorization = authorization;
        _users = users;
    }

    public async Task<BusinessReport?> GetAsync(ClaimsPrincipal actor)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return null;

        var products = await _db.Products
            .AsNoTracking()
            .OrderBy(product => product.QuantityInStock)
            .ThenBy(product => product.Name)
            .Select(product => new ProductRow(
                product.Name,
                product.SKU,
                product.QuantityInStock,
                product.MinimumStockLevel,
                product.SellingPrice,
                product.IsActive))
            .ToListAsync();

        var active = products.Where(product => product.IsActive).ToList();
        var lowStock = active
            .Where(product => product.Quantity <= product.MinimumStock)
            .Select(product => product.ToLine())
            .ToList();

        var completed = _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed);
        var saleCount = await completed.CountAsync();
        var salesTotal = saleCount == 0
            ? 0m
            : await completed.SumAsync(sale => sale.TotalAmount);

        int? employeeCount = null;
        if (await IsAdminAsync(actor))
            employeeCount = (await _users.GetUsersInRoleAsync(Roles.Employee)).Count;

        return new BusinessReport(
            products.Count,
            active.Count,
            await _db.Categories.CountAsync(),
            await _db.Customers.CountAsync(),
            await _db.Customers.CountAsync(customer => customer.IsActive),
            employeeCount,
            lowStock.Count,
            active.Sum(product => (long)product.Quantity),
            active.Sum(product => product.SellingPrice * product.Quantity),
            saleCount,
            salesTotal,
            active.Take(6).Select(product => product.ToLine()).ToList(),
            lowStock.Take(12).ToList(),
            await RecentSalesAsync());
    }

    private async Task<IReadOnlyList<SaleReportLine>> RecentSalesAsync()
    {
        var sales = await _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed)
            .Include(sale => sale.Items)
            .OrderByDescending(sale => sale.CreatedAt)
            .ThenByDescending(sale => sale.Id)
            .Take(8)
            .ToListAsync();

        return sales.Select(sale => new SaleReportLine(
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

    private sealed record ProductRow(
        string Name,
        string Sku,
        int Quantity,
        int MinimumStock,
        decimal SellingPrice,
        bool IsActive)
    {
        public StockReportLine ToLine() => new(Name, Sku, Quantity, MinimumStock, SellingPrice);
    }
}
