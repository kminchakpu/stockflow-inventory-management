
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record OrderItemInput(int ProductId, int Quantity);
public sealed record OrderItemListItem(int Id, int ProductId, string ProductName, string SKU, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record OrderListItem(int Id, string OrderNumber, int? CustomerId, string? CustomerName, string? CustomerPhone, string CreatedByName, DateTime CreatedAt, decimal Subtotal, decimal DiscountAmount, decimal TotalAmount, OrderStatus Status, int ItemCount);
public sealed record OrderActionResult(bool Succeeded, string Code, string Detail)
{
    public static OrderActionResult Ok(string code) => new(true, code, string.Empty);
    public static OrderActionResult Fail(string code, string detail) => new(false, code, detail);
}

public sealed class OrdersService
{
    public const string Created = "created";
    public const string Confirmed = "confirmed";
    public const string Cancelled = "cancelled";
    public const string Validation = "validation";
    public const string NotFound = "notfound";
    public const string Forbidden = "forbidden";
    public const string InsufficientStock = "insufficientstock";
    public const string InvalidStatus = "invalidstatus";
    private const decimal MaxMoney = 9999999999999999.99m;
    private readonly ApplicationDbContext _db;
    private readonly IDbContextFactory<ApplicationDbContext> _dbFactory;
    private readonly IAuthorizationService _authorization;

    public OrdersService(
        ApplicationDbContext db,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        IAuthorizationService authorization)
    {
        _db = db;
        _dbFactory = dbFactory;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<OrderListItem>> ListAsync(
        ClaimsPrincipal actor,
        string? search = null,
        OrderStatus? status = null)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return [];

        var query = _db.Orders
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(order =>
                order.OrderNumber.ToLower().Contains(term) ||
                (order.CustomerName != null && order.CustomerName.ToLower().Contains(term)) ||
                (order.CustomerPhone != null && order.CustomerPhone.Contains(term)));
        }

        if (status.HasValue)
            query = query.Where(order => order.Status == status.Value);

        return await query
            .OrderByDescending(order => order.CreatedAt)
            .ThenByDescending(order => order.Id)
            .Select(order => new OrderListItem(
                order.Id,
                order.OrderNumber,
                order.CustomerId,
                order.CustomerName,
                order.CustomerPhone,
                order.CreatedByName,
                order.CreatedAt,
                order.Subtotal,
                order.DiscountAmount,
                order.TotalAmount,
                order.Status,
                order.Items.Count))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<OrderItemListItem>> GetItemsAsync(
        ClaimsPrincipal actor,
        int orderId)
    {
        if (!await IsEmployeeOrAdminAsync(actor) || orderId <= 0)
            return [];

        return await _db.OrderItems
            .AsNoTracking()
            .Where(item => item.OrderId == orderId)
            .OrderBy(item => item.Id)
            .Select(item => new OrderItemListItem(
                item.Id,
                item.ProductId,
                item.ProductName,
                item.SKU,
                item.UnitPrice,
                item.Quantity,
                item.LineTotal))
            .ToListAsync();
    }

    public async Task<OrderActionResult> CreateAsync(
        ClaimsPrincipal actor,
        int? customerId,
        string? customerName,
        string? customerPhone,
        IReadOnlyCollection<OrderItemInput>? items,
        decimal discountAmount,
        string? notes)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return OrderActionResult.Fail(Forbidden, "You are not authorized to create orders.");

        if (items is null || items.Count == 0)
            return OrderActionResult.Fail(Validation, "An order must contain at least one product.");

        if (items.Any(item => item.ProductId <= 0 || item.Quantity <= 0))
            return OrderActionResult.Fail(Validation, "Select valid products and enter quantities greater than zero.");

        if (items.GroupBy(item => item.ProductId).Any(group => group.Count() > 1))
            return OrderActionResult.Fail(Validation, "Each product can only appear once in an order. Combine duplicate product quantities.");

        if (discountAmount < 0 || discountAmount > MaxMoney)
            return OrderActionResult.Fail(Validation, "Enter a valid discount amount.");

        if (notes?.Trim().Length > 500)
            return OrderActionResult.Fail(Validation, "Notes cannot exceed 500 characters.");

        var normalizedCustomerName = NormalizeOptional(customerName);
        var normalizedCustomerPhone = NormalizeOptional(customerPhone);

        if (normalizedCustomerName?.Length > 200)
            return OrderActionResult.Fail(Validation, "Customer name cannot exceed 200 characters.");

        if (normalizedCustomerPhone?.Length > 30)
            return OrderActionResult.Fail(Validation, "Customer phone cannot exceed 30 characters.");

        Customer? customer = null;

        if (customerId.HasValue)
        {
            if (customerId.Value <= 0)
                return OrderActionResult.Fail(Validation, "Select a valid customer.");

            customer = await _db.Customers.FirstOrDefaultAsync(item =>
                item.Id == customerId.Value && item.IsActive);

            if (customer is null)
                return OrderActionResult.Fail(NotFound, "The selected customer was not found or is inactive.");

            normalizedCustomerName = $"{customer.FirstName} {customer.LastName}";
            normalizedCustomerPhone = customer.PhoneNumber;
        }

        var productIds = items.Select(item => item.ProductId).ToArray();

        var products = await _db.Products
            .Where(product => productIds.Contains(product.Id) && product.IsActive)
            .ToDictionaryAsync(product => product.Id);

        if (products.Count != productIds.Length)
            return OrderActionResult.Fail(Validation, "One or more selected products do not exist or are inactive.");

        decimal subtotal = 0;
        var orderItems = new List<OrderItem>();

        try
        {
            foreach (var input in items)
            {
                var product = products[input.ProductId];
                var lineTotal = checked(product.SellingPrice * input.Quantity);

                if (lineTotal < 0 || lineTotal > MaxMoney)
                    return OrderActionResult.Fail(Validation, "A product line total is outside the supported range.");

                subtotal = checked(subtotal + lineTotal);

                if (subtotal > MaxMoney)
                    return OrderActionResult.Fail(Validation, "The order total is outside the supported range.");

                orderItems.Add(new OrderItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    SKU = product.SKU,
                    UnitPrice = product.SellingPrice,
                    UnitCostPrice = product.CostPrice,
                    Quantity = input.Quantity,
                    LineTotal = lineTotal
                });
            }
        }
        catch (OverflowException)
        {
            return OrderActionResult.Fail(Validation, "The order total is outside the supported range.");
        }

        if (discountAmount > subtotal)
            return OrderActionResult.Fail(Validation, "Discount cannot exceed the order subtotal.");

        var userId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

        var user = userId is null
            ? null
            : await _db.Users.AsNoTracking().FirstOrDefaultAsync(item => item.Id == userId);

        var createdByName = user is null
            ? actor.Identity?.Name ?? "Unknown user"
            : $"{user.FirstName} {user.LastName}".Trim();

        var order = new Order
        {
            OrderNumber = GenerateOrderNumber(),
            CustomerId = customer?.Id,
            CustomerName = normalizedCustomerName,
            CustomerPhone = normalizedCustomerPhone,
            CreatedByUserId = userId,
            CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Unknown user" : createdByName,
            Subtotal = subtotal,
            DiscountAmount = discountAmount,
            TotalAmount = subtotal - discountAmount,
            Status = OrderStatus.Pending,
            Notes = NormalizeOptional(notes),
            CreatedAt = DateTime.UtcNow,
            Items = orderItems
        };

        _db.Orders.Add(order);

        try
        {
            await _db.SaveChangesAsync();
            return OrderActionResult.Ok(Created);
        }
        catch (DbUpdateException)
        {
            DetachOrderGraph(order);
            return OrderActionResult.Fail(Validation, "The order could not be saved. Please try again.");
        }
    }

    public async Task<OrderActionResult> ConfirmAsync(
        ClaimsPrincipal actor,
        int orderId)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return OrderActionResult.Fail(Forbidden, "You are not authorized to confirm orders.");

        if (orderId <= 0)
            return OrderActionResult.Fail(Validation, "Select a valid order.");

        return await ExecuteSerializableAsync(
            async db =>
            {
                var order = await db.Orders
                    .Include(item => item.Items)
                    .FirstOrDefaultAsync(item => item.Id == orderId);

                if (order is null)
                    return OrderActionResult.Fail(NotFound, "The selected order was not found.");

                if (order.Status != OrderStatus.Pending)
                    return OrderActionResult.Fail(InvalidStatus, "Only pending orders can be confirmed.");

                if (order.Items.Count == 0)
                    return OrderActionResult.Fail(Validation, "An order without products cannot be confirmed.");

                var quantities = order.Items
                    .GroupBy(item => item.ProductId)
                    .Select(group => new
                    {
                        ProductId = group.Key,
                        Quantity = group.Aggregate(
                            0L,
                            (total, item) => checked(total + item.Quantity))
                    })
                    .ToList();

                foreach (var item in quantities)
                {
                    if (item.Quantity > int.MaxValue)
                        return OrderActionResult.Fail(Validation, "The requested product quantity exceeds the supported range.");

                    var product = await db.Products.FirstOrDefaultAsync(product =>
                        product.Id == item.ProductId && product.IsActive);

                    if (product is null)
                        return OrderActionResult.Fail(Validation, "A product in this order is no longer available.");

                    if (product.QuantityInStock < item.Quantity)
                    {
                        return OrderActionResult.Fail(
                            InsufficientStock,
                            $"Insufficient stock for {product.Name}. Available: {product.QuantityInStock}; requested: {item.Quantity}.");
                    }
                }

                order.Status = OrderStatus.Confirmed;
                order.ConfirmedByUserId = actor.FindFirstValue(ClaimTypes.NameIdentifier);
                order.ConfirmedAt = DateTime.UtcNow;
                order.UpdatedAt = DateTime.UtcNow;

                await db.SaveChangesAsync();

                return OrderActionResult.Ok(Confirmed);
            },
            "The order could not be confirmed. Please try again.");
    }

    public async Task<OrderActionResult> CancelAsync(
        ClaimsPrincipal actor,
        int orderId)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return OrderActionResult.Fail(Forbidden, "You are not authorized to cancel orders.");

        if (orderId <= 0)
            return OrderActionResult.Fail(Validation, "Select a valid order.");

        return await ExecuteSerializableAsync(
            async db =>
            {
                var order = await db.Orders
                    .FirstOrDefaultAsync(item => item.Id == orderId);

                if (order is null)
                    return OrderActionResult.Fail(NotFound, "The selected order was not found.");

                if (order.Status != OrderStatus.Pending && order.Status != OrderStatus.Confirmed)
                    return OrderActionResult.Fail(InvalidStatus, "Only pending or confirmed orders can be cancelled.");

                order.Status = OrderStatus.Cancelled;
                order.UpdatedAt = DateTime.UtcNow;

                await db.SaveChangesAsync();

                return OrderActionResult.Ok(Cancelled);
            },
            "The order could not be cancelled. Please try again.");
    }

    private async Task<OrderActionResult> ExecuteSerializableAsync(
        Func<ApplicationDbContext, Task<OrderActionResult>> operation,
        string saveFailureMessage)
    {
        await using var strategyContext = await _dbFactory.CreateDbContextAsync();
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                await using var db = await _dbFactory.CreateDbContextAsync();
                await using var transaction = await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable);

                var result = await operation(db);

                if (!result.Succeeded)
                    return result;

                await transaction.CommitAsync();

                return result;
            });
        }
        catch (RetryLimitExceededException exception)
            when (ContainsConcurrencyFailure(exception))
        {
            return OrderActionResult.Fail(
                InvalidStatus,
                "The order was changed by another operation. Refresh the order and try again.");
        }
        catch (PostgresException exception)
            when (IsConcurrencyFailure(exception))
        {
            return OrderActionResult.Fail(
                InvalidStatus,
                "The order was changed by another operation. Refresh the order and try again.");
        }
        catch (DbUpdateException)
        {
            return OrderActionResult.Fail(Validation, saveFailureMessage);
        }
    }

    private async Task<bool> IsEmployeeOrAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.EmployeePolicy);

        return result.Succeeded;
    }

    private static bool IsConcurrencyFailure(PostgresException exception)
    {
        return exception.SqlState == "40001" || exception.SqlState == "40P01";
    }

    private static bool ContainsConcurrencyFailure(Exception exception)
    {
        Exception? current = exception;

        while (current is not null)
        {
            if (current is PostgresException postgresException &&
                IsConcurrencyFailure(postgresException))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    private void DetachOrderGraph(Order order)
    {
        foreach (var item in order.Items)
            _db.Entry(item).State = EntityState.Detached;

        _db.Entry(order).State = EntityState.Detached;
    }

    private static string GenerateOrderNumber()
    {
        return $"ORD-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }
}
