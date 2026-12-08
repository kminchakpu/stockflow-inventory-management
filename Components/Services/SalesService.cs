using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public sealed record SaleListItem(int Id, string SaleNumber, int? OrderId, string? CustomerName, string? CustomerPhone, string ProcessedByName, DateTime CreatedAt, decimal Subtotal, decimal DiscountAmount, decimal TotalAmount, SaleStatus Status, PaymentStatus PaymentStatus, int ItemCount, decimal AmountPaid, decimal BalanceDue);
public sealed record SaleItemListItem(int Id, int ProductId, string ProductName, string SKU, decimal UnitPrice, int Quantity, decimal LineTotal);
public sealed record SalePaymentListItem(int Id, decimal Amount, PaymentMethod Method, string? Reference, DateTime ReceivedAt, string ReceivedByName);
public sealed record SaleDetails(int Id, string SaleNumber, int? OrderId, int? CustomerId, string? CustomerName, string? CustomerPhone, string ProcessedByName, DateTime CreatedAt, decimal Subtotal, decimal DiscountAmount, decimal TotalAmount, SaleStatus Status, PaymentStatus PaymentStatus, decimal AmountPaid, decimal BalanceDue, DateTime? VoidedAt, string? VoidedByName, string? VoidReason);

public sealed record SaleActionResult(bool Succeeded, string Code, string Detail)
{
    public static SaleActionResult Ok(string code) => new(true, code, string.Empty);
    public static SaleActionResult Fail(string code, string detail) => new(false, code, detail);
}

public sealed class SalesService
{
    public const string Converted = "converted";
    public const string PaymentRecorded = "paymentrecorded";
    public const string Voided = "voided";
    public const string Validation = "validation";
    public const string NotFound = "notfound";
    public const string Forbidden = "forbidden";
    public const string InsufficientStock = "insufficientstock";
    public const string InvalidStatus = "invalidstatus";
    public const string Duplicate = "duplicate";
    public const string Overpayment = "overpayment";
    public const string ConcurrencyConflict = "concurrencyconflict";

    private readonly IDbContextFactory<ApplicationDbContext> _dbFactory;
    private readonly IAuthorizationService _authorization;

    public SalesService(
        IDbContextFactory<ApplicationDbContext> dbFactory,
        IAuthorizationService authorization)
    {
        _dbFactory = dbFactory;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<SaleListItem>> ListAsync(
        ClaimsPrincipal actor,
        string? search = null,
        PaymentStatus? paymentStatus = null)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return [];

        await using var db = await _dbFactory.CreateDbContextAsync();

        var query = db.Sales.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();

            query = query.Where(sale =>
                sale.SaleNumber.ToLower().Contains(term) ||
                (sale.CustomerName != null && sale.CustomerName.ToLower().Contains(term)) ||
                (sale.CustomerPhone != null && sale.CustomerPhone.Contains(term)) ||
                sale.ProcessedByName.ToLower().Contains(term));
        }

        if (paymentStatus.HasValue)
            query = query.Where(sale => sale.PaymentStatus == paymentStatus.Value);

        return await query
            .OrderByDescending(sale => sale.CreatedAt)
            .ThenByDescending(sale => sale.Id)
            .Select(sale => new SaleListItem(
                sale.Id,
                sale.SaleNumber,
                sale.OrderId,
                sale.CustomerName,
                sale.CustomerPhone,
                sale.ProcessedByName,
                sale.CreatedAt,
                sale.Subtotal,
                sale.DiscountAmount,
                sale.TotalAmount,
                sale.Status,
                sale.PaymentStatus,
                sale.Items.Count,
                sale.Payments.Sum(payment => (decimal?)payment.Amount) ?? 0m,
                sale.TotalAmount - (sale.Payments.Sum(payment => (decimal?)payment.Amount) ?? 0m)))
            .ToListAsync();
    }

    public async Task<SaleDetails?> GetDetailsAsync(
        ClaimsPrincipal actor,
        int saleId)
    {
        if (!await IsEmployeeOrAdminAsync(actor) || saleId <= 0)
            return null;

        await using var db = await _dbFactory.CreateDbContextAsync();

        return await db.Sales
            .AsNoTracking()
            .Where(sale => sale.Id == saleId)
            .Select(sale => new SaleDetails(
                sale.Id,
                sale.SaleNumber,
                sale.OrderId,
                sale.CustomerId,
                sale.CustomerName,
                sale.CustomerPhone,
                sale.ProcessedByName,
                sale.CreatedAt,
                sale.Subtotal,
                sale.DiscountAmount,
                sale.TotalAmount,
                sale.Status,
                sale.PaymentStatus,
                sale.Payments.Sum(payment => (decimal?)payment.Amount) ?? 0m,
                sale.TotalAmount - (sale.Payments.Sum(payment => (decimal?)payment.Amount) ?? 0m),
                sale.VoidedAt,
                sale.VoidedByName,
                sale.VoidReason))
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<SaleItemListItem>> GetItemsAsync(
        ClaimsPrincipal actor,
        int saleId)
    {
        if (!await IsEmployeeOrAdminAsync(actor) || saleId <= 0)
            return [];

        await using var db = await _dbFactory.CreateDbContextAsync();

        return await db.SaleItems
            .AsNoTracking()
            .Where(item => item.SaleId == saleId)
            .OrderBy(item => item.Id)
            .Select(item => new SaleItemListItem(
                item.Id,
                item.ProductId,
                item.ProductName,
                item.SKU,
                item.UnitPrice,
                item.Quantity,
                item.LineTotal))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<SalePaymentListItem>> GetPaymentsAsync(
        ClaimsPrincipal actor,
        int saleId)
    {
        if (!await IsEmployeeOrAdminAsync(actor) || saleId <= 0)
            return [];

        await using var db = await _dbFactory.CreateDbContextAsync();

        return await db.SalePayments
            .AsNoTracking()
            .Where(payment => payment.SaleId == saleId)
            .OrderByDescending(payment => payment.ReceivedAt)
            .ThenByDescending(payment => payment.Id)
            .Select(payment => new SalePaymentListItem(
                payment.Id,
                payment.Amount,
                payment.Method,
                payment.Reference,
                payment.ReceivedAt,
                payment.ReceivedByName))
            .ToListAsync();
    }

    public async Task<SaleActionResult> ConvertOrderAsync(
        ClaimsPrincipal actor,
        int orderId)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
        {
            return SaleActionResult.Fail(
                Forbidden,
                "You are not authorized to convert orders into sales.");
        }

        if (orderId <= 0)
            return SaleActionResult.Fail(Validation, "Select a valid order.");

        return await ExecuteSerializableAsync(
            async db =>
            {
                var order = await db.Orders
                    .Include(item => item.Items)
                    .Include(item => item.Sale)
                    .FirstOrDefaultAsync(item => item.Id == orderId);

                if (order is null)
                {
                    return SaleActionResult.Fail(
                        NotFound,
                        "The selected order was not found.");
                }

                if (order.Status == OrderStatus.Converted ||
                    order.Sale is not null ||
                    await db.Sales.AnyAsync(sale => sale.OrderId == orderId))
                {
                    return SaleActionResult.Fail(
                        Duplicate,
                        "This order has already been converted into a sale.");
                }

                if (order.Status != OrderStatus.Confirmed)
                {
                    return SaleActionResult.Fail(
                        InvalidStatus,
                        "Only confirmed orders can be converted into sales.");
                }

                if (order.Items.Count == 0)
                {
                    return SaleActionResult.Fail(
                        Validation,
                        "An order without products cannot be converted.");
                }

                var quantities = order.Items
                    .GroupBy(item => item.ProductId)
                    .Select(group => new
                    {
                        ProductId = group.Key,
                        Quantity = group.Sum(item => item.Quantity)
                    })
                    .ToList();

                var productIds = quantities
                    .Select(item => item.ProductId)
                    .ToArray();

                var products = await db.Products
                    .Where(product =>
                        productIds.Contains(product.Id) &&
                        product.IsActive)
                    .ToDictionaryAsync(product => product.Id);

                if (products.Count != productIds.Length)
                {
                    return SaleActionResult.Fail(
                        Validation,
                        "A product in this order is no longer available.");
                }

                foreach (var item in quantities)
                {
                    var product = products[item.ProductId];

                    if (item.Quantity <= 0)
                    {
                        return SaleActionResult.Fail(
                            Validation,
                            $"The quantity for {product.Name} is invalid.");
                    }

                    if (product.QuantityInStock < item.Quantity)
                    {
                        return SaleActionResult.Fail(
                            InsufficientStock,
                            $"Insufficient stock for {product.Name}. Available: {product.QuantityInStock}; requested: {item.Quantity}.");
                    }
                }

                var userId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

                var user = userId is null
                    ? null
                    : await db.Users
                        .AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == userId);

                var processedByName = user is null
                    ? actor.Identity?.Name ?? "Unknown user"
                    : $"{user.FirstName} {user.LastName}".Trim();

                if (string.IsNullOrWhiteSpace(processedByName))
                    processedByName = "Unknown user";

                var now = DateTime.UtcNow;

                var sale = new Sale
                {
                    SaleNumber = GenerateSaleNumber(),
                    OrderId = order.Id,
                    CustomerId = order.CustomerId,
                    CustomerName = order.CustomerName,
                    CustomerPhone = order.CustomerPhone,
                    ProcessedByUserId = userId,
                    ProcessedByName = processedByName,
                    Subtotal = order.Subtotal,
                    DiscountAmount = order.DiscountAmount,
                    TotalAmount = order.TotalAmount,
                    Status = SaleStatus.Completed,
                    PaymentStatus = PaymentStatus.Unpaid,
                    CreatedAt = now,
                    Items = order.Items.Select(item => new SaleItem
                    {
                        ProductId = item.ProductId,
                        ProductName = item.ProductName,
                        SKU = item.SKU,
                        UnitPrice = item.UnitPrice,
                        UnitCostPrice = item.UnitCostPrice,
                        Quantity = item.Quantity,
                        LineTotal = item.LineTotal
                    }).ToList()
                };

                db.Sales.Add(sale);

                foreach (var item in quantities)
                {
                    var product = products[item.ProductId];
                    var previousQuantity = product.QuantityInStock;

                    product.QuantityInStock -= item.Quantity;
                    product.UpdatedAt = now;

                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        ProductId = product.Id,
                        Sale = sale,
                        TransactionType = InventoryTransactionType.StockIssued,
                        Quantity = item.Quantity,
                        PreviousQuantity = previousQuantity,
                        NewQuantity = product.QuantityInStock,
                        Notes = $"Stock issued for sale {sale.SaleNumber} from order {order.OrderNumber}.",
                        CreatedAt = now,
                        CreatedByUserId = userId
                    });
                }

                order.Status = OrderStatus.Converted;
                order.ConvertedAt = now;
                order.UpdatedAt = now;

                await db.SaveChangesAsync();

                return SaleActionResult.Ok(Converted);
            },
            "The sale could not be created. Please try again. The order and inventory have not been changed.");
    }

    public async Task<SaleActionResult> RecordPaymentAsync(
        ClaimsPrincipal actor,
        int saleId,
        decimal amount,
        PaymentMethod method,
        string? reference)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
        {
            return SaleActionResult.Fail(
                Forbidden,
                "You are not authorized to record payments.");
        }

        if (saleId <= 0)
            return SaleActionResult.Fail(Validation, "Select a valid sale.");

        if (amount <= 0)
            return SaleActionResult.Fail(Validation, "Payment amount must be greater than zero.");

        if (!Enum.IsDefined(method))
            return SaleActionResult.Fail(Validation, "Select a valid payment method.");

        var normalizedReference = NormalizeOptional(reference);

        if (normalizedReference?.Length > 150)
        {
            return SaleActionResult.Fail(
                Validation,
                "Payment reference cannot exceed 150 characters.");
        }

        return await ExecuteSerializableAsync(
            async db =>
            {
                var sale = await db.Sales
                    .FirstOrDefaultAsync(item => item.Id == saleId);

                if (sale is null)
                {
                    return SaleActionResult.Fail(
                        NotFound,
                        "The selected sale was not found.");
                }

                if (sale.Status != SaleStatus.Completed)
                {
                    return SaleActionResult.Fail(
                        InvalidStatus,
                        "Payments can only be recorded against completed sales.");
                }

                var amountAlreadyPaid = await db.SalePayments
                    .Where(payment => payment.SaleId == saleId)
                    .SumAsync(payment => (decimal?)payment.Amount) ?? 0m;

                var balanceDue = sale.TotalAmount - amountAlreadyPaid;

                if (balanceDue <= 0)
                {
                    return SaleActionResult.Fail(
                        Overpayment,
                        "This sale has already been paid in full.");
                }

                if (amount > balanceDue)
                {
                    return SaleActionResult.Fail(
                        Overpayment,
                        $"Payment exceeds the outstanding balance of {balanceDue:N2}.");
                }

                var userId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

                var user = userId is null
                    ? null
                    : await db.Users
                        .AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == userId);

                var receivedByName = user is null
                    ? actor.Identity?.Name ?? "Unknown user"
                    : $"{user.FirstName} {user.LastName}".Trim();

                if (string.IsNullOrWhiteSpace(receivedByName))
                    receivedByName = "Unknown user";

                var now = DateTime.UtcNow;

                db.SalePayments.Add(new SalePayment
                {
                    SaleId = sale.Id,
                    Amount = amount,
                    Method = method,
                    Reference = normalizedReference,
                    ReceivedAt = now,
                    ReceivedByUserId = userId,
                    ReceivedByName = receivedByName
                });

                var newAmountPaid = amountAlreadyPaid + amount;

                sale.PaymentStatus = newAmountPaid >= sale.TotalAmount
                    ? PaymentStatus.Paid
                    : PaymentStatus.PartiallyPaid;

                await db.SaveChangesAsync();

                return SaleActionResult.Ok(PaymentRecorded);
            },
            "The payment could not be recorded. Please try again.");
    }

    public async Task<SaleActionResult> VoidSaleAsync(
        ClaimsPrincipal actor,
        int saleId,
        string? reason)
    {
        var authorization = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.AdminPolicy);

        if (!authorization.Succeeded)
        {
            return SaleActionResult.Fail(
                Forbidden,
                "Only administrators can void sales.");
        }

        if (saleId <= 0)
            return SaleActionResult.Fail(Validation, "Select a valid sale.");

        var normalizedReason = NormalizeOptional(reason);

        if (normalizedReason is null)
        {
            return SaleActionResult.Fail(
                Validation,
                "A reason is required to void a sale.");
        }

        if (normalizedReason.Length > 500)
        {
            return SaleActionResult.Fail(
                Validation,
                "The void reason cannot exceed 500 characters.");
        }

        var userId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
        {
            return SaleActionResult.Fail(
                Validation,
                "The administrator identity could not be verified.");
        }

        return await ExecuteSerializableAsync(
            async db =>
            {
                var sale = await db.Sales
                    .Include(item => item.Items)
                    .FirstOrDefaultAsync(item => item.Id == saleId);

                if (sale is null)
                {
                    return SaleActionResult.Fail(
                        NotFound,
                        "The selected sale was not found.");
                }

                if (sale.Status != SaleStatus.Completed)
                {
                    return SaleActionResult.Fail(
                        InvalidStatus,
                        "Only completed sales can be voided. This sale may already have been voided.");
                }

                if (sale.Items.Count == 0)
                {
                    return SaleActionResult.Fail(
                        Validation,
                        "This sale has no recorded items. Inventory cannot be restored safely.");
                }

                var admin = await db.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(user => user.Id == userId);

                if (admin is null)
                {
                    return SaleActionResult.Fail(
                        Validation,
                        "The administrator account could not be found. The sale was not changed.");
                }

                var voidedByName = $"{admin.FirstName} {admin.LastName}".Trim();

                if (string.IsNullOrWhiteSpace(voidedByName))
                    voidedByName = admin.Email ?? actor.Identity?.Name ?? "Administrator";

                var quantities = sale.Items
                    .GroupBy(item => item.ProductId)
                    .Select(group => new
                    {
                        ProductId = group.Key,
                        Quantity = group.Sum(item => (long)item.Quantity)
                    })
                    .ToList();

                foreach (var item in quantities)
                {
                    if (item.Quantity <= 0 || item.Quantity > int.MaxValue)
                    {
                        return SaleActionResult.Fail(
                            Validation,
                            "A sale item has an invalid quantity. Inventory was not changed.");
                    }
                }

                var productIds = quantities
                    .Select(item => item.ProductId)
                    .ToArray();

                var products = await db.Products
                    .Where(product => productIds.Contains(product.Id))
                    .ToDictionaryAsync(product => product.Id);

                if (products.Count != productIds.Length)
                {
                    return SaleActionResult.Fail(
                        Validation,
                        "A product associated with this sale could not be found. Inventory was not changed.");
                }

                foreach (var item in quantities)
                {
                    var product = products[item.ProductId];

                    if ((long)product.QuantityInStock + item.Quantity > int.MaxValue)
                    {
                        return SaleActionResult.Fail(
                            Validation,
                            $"Restoring stock for {product.Name} would exceed the maximum supported inventory quantity.");
                    }
                }

                var now = DateTime.UtcNow;

                foreach (var item in quantities)
                {
                    var product = products[item.ProductId];
                    var quantity = (int)item.Quantity;
                    var previousQuantity = product.QuantityInStock;

                    product.QuantityInStock += quantity;
                    product.UpdatedAt = now;

                    var notes = $"Sale {sale.SaleNumber} voided. Reason: {normalizedReason}";

                    if (notes.Length > 500)
                        notes = notes[..500];

                    db.InventoryTransactions.Add(new InventoryTransaction
                    {
                        ProductId = product.Id,
                        SaleId = sale.Id,
                        TransactionType = InventoryTransactionType.StockReturned,
                        Quantity = quantity,
                        PreviousQuantity = previousQuantity,
                        NewQuantity = product.QuantityInStock,
                        Notes = notes,
                        CreatedAt = now,
                        CreatedByUserId = userId
                    });
                }

                sale.Status = SaleStatus.Voided;
                sale.VoidedAt = now;
                sale.VoidedByUserId = userId;
                sale.VoidedByName = voidedByName;
                sale.VoidReason = normalizedReason;

                await db.SaveChangesAsync();

                return SaleActionResult.Ok(Voided);
            },
            "The sale could not be voided. The sale and inventory changes have been rolled back.");
    }

    private async Task<SaleActionResult> ExecuteSerializableAsync(
        Func<ApplicationDbContext, Task<SaleActionResult>> operation,
        string saveFailureMessage)
    {
        await using var strategyContext = await _dbFactory.CreateDbContextAsync();
        var strategy = strategyContext.Database.CreateExecutionStrategy();

        try
        {
            return await strategy.ExecuteAsync(async () =>
            {
                await using var db = await _dbFactory.CreateDbContextAsync();
                await using var transaction =
                    await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);

                try
                {
                    var result = await operation(db);

                    if (!result.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return result;
                    }

                    await transaction.CommitAsync();
                    return result;
                }
                catch
                {
                    try
                    {
                        await transaction.RollbackAsync();
                    }
                    catch
                    {
                        // Preserve the original transaction exception.
                    }

                    throw;
                }
            });
        }
        catch (RetryLimitExceededException exception)
            when (ContainsRetryableDatabaseFailure(exception))
        {
            return SaleActionResult.Fail(
                ConcurrencyConflict,
                "This sale or order was modified by another operation. Refresh the information and try again.");
        }
        catch (PostgresException exception)
            when (IsRetryableDatabaseFailure(exception))
        {
            return SaleActionResult.Fail(
                ConcurrencyConflict,
                "This sale or order was modified by another operation. Refresh the information and try again.");
        }
        catch (DbUpdateException exception)
        {
            if (ContainsRetryableDatabaseFailure(exception))
            {
                return SaleActionResult.Fail(
                    ConcurrencyConflict,
                    "This sale or order was modified by another operation. Refresh the information and try again.");
            }

            return SaleActionResult.Fail(
                Validation,
                saveFailureMessage);
        }
    }

    private async Task<bool> IsEmployeeOrAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.EmployeePolicy);

        return result.Succeeded;
    }

    private static bool ContainsRetryableDatabaseFailure(Exception exception)
    {
        Exception? current = exception;

        while (current is not null)
        {
            if (current is PostgresException postgresException &&
                IsRetryableDatabaseFailure(postgresException))
            {
                return true;
            }

            current = current.InnerException;
        }

        return false;
    }

    private static bool IsRetryableDatabaseFailure(PostgresException exception)
    {
        return exception.SqlState == PostgresErrorCodes.SerializationFailure ||
               exception.SqlState == PostgresErrorCodes.DeadlockDetected;
    }

    private static string GenerateSaleNumber()
    {
        return $"SAL-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();

        return string.IsNullOrWhiteSpace(normalized)
            ? null
            : normalized;
    }
}