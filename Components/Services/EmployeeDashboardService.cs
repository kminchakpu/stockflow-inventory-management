
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record EmployeeDashboardSummary(
    int ActiveProducts,
    int LowStockProducts,
    int PendingOrders,
    int TotalUnitsInStock);

public sealed record EmployeeDashboardLowStockItem(
    int ProductId,
    string ProductName,
    string SKU,
    string CategoryName,
    int QuantityInStock,
    int MinimumStockLevel);

public sealed record EmployeeDashboardRecentOrder(
    int Id,
    string OrderNumber,
    DateTime CreatedAt,
    string CreatedByName,
    OrderStatus Status,
    int ItemCount);

public sealed record EmployeeDashboardData(
    EmployeeDashboardSummary Summary,
    IReadOnlyList<EmployeeDashboardLowStockItem> LowStockProducts,
    IReadOnlyList<EmployeeDashboardRecentOrder> RecentOrders);

public sealed class EmployeeDashboardService
{
    private readonly ApplicationDbContext _db;
    private readonly IAuthorizationService _authorization;

    public EmployeeDashboardService(
        ApplicationDbContext db,
        IAuthorizationService authorization)
    {
        _db = db;
        _authorization = authorization;
    }

    public async Task<EmployeeDashboardData?> GetDashboardAsync(
        ClaimsPrincipal actor)
    {
        var authorization = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.EmployeePolicy);

        if (!authorization.Succeeded)
            return null;

        var activeProducts = _db.Products
            .AsNoTracking()
            .Where(product => product.IsActive);

        var activeProductCount = await activeProducts.CountAsync();

        var lowStockProductsCount = await activeProducts.CountAsync(
            product => product.QuantityInStock <= product.MinimumStockLevel);

        var totalUnitsInStock = await activeProducts
            .SumAsync(product => (int?)product.QuantityInStock) ?? 0;

        var pendingOrdersCount = await _db.Orders
            .AsNoTracking()
            .CountAsync(order => order.Status == OrderStatus.Pending);

        var lowStockProducts = await activeProducts
            .Where(product => product.QuantityInStock <= product.MinimumStockLevel)
            .OrderBy(product => product.QuantityInStock)
            .ThenBy(product => product.Name)
            .Take(5)
            .Select(product => new EmployeeDashboardLowStockItem(
                product.Id,
                product.Name,
                product.SKU,
                product.Category.Name,
                product.QuantityInStock,
                product.MinimumStockLevel))
            .ToListAsync();

        var recentOrders = await _db.Orders
            .AsNoTracking()
            .OrderByDescending(order => order.CreatedAt)
            .ThenByDescending(order => order.Id)
            .Take(5)
            .Select(order => new EmployeeDashboardRecentOrder(
                order.Id,
                order.OrderNumber,
                order.CreatedAt,
                order.CreatedByName,
                order.Status,
                order.Items.Count))
            .ToListAsync();

        var summary = new EmployeeDashboardSummary(
            activeProductCount,
            lowStockProductsCount,
            pendingOrdersCount,
            totalUnitsInStock);

        return new EmployeeDashboardData(
            summary,
            lowStockProducts,
            recentOrders);
    }
}
