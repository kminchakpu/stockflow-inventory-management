using System.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Components.Services;

// Quantity only. The unit price is read from the product catalog when the sale is saved.
public sealed record SaleLineInput(int ProductId, int Quantity);

public sealed record DirectSaleListItem(
    int Id,
    string SaleNumber,
    string CustomerName,
    string? CustomerPhone,
    string EmployeeName,
    DateTime SoldAt,
    decimal TotalAmount,
    string ProductSummary);

public sealed record SaleLineDetail(
    string ProductName,
    string Sku,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public sealed record SaleDetail(
    int Id,
    string SaleNumber,
    string CustomerName,
    string? CustomerPhone,
    string EmployeeName,
    DateTime SoldAt,
    decimal TotalAmount,
    IReadOnlyList<SaleLineDetail> Lines);

public sealed record DirectSaleActionResult(bool Succeeded, string Code, string Detail, int? SaleId = null)
{
    public static DirectSaleActionResult Ok(string code, int saleId) => new(true, code, string.Empty, saleId);
    public static DirectSaleActionResult Fail(string code, string detail) => new(false, code, detail);
}

public sealed class SaleService
{
    public const string Created = "created";
    public const string Validation = "validation";
    public const string InsufficientStock = "insufficientstock";
    public const string NotFound = "notfound";
    public const string Forbidden = "forbidden";

    private readonly ApplicationDbContext _db;
    private readonly IAuthorizationService _authorization;

    public SaleService(ApplicationDbContext db, IAuthorizationService authorization)
    {
        _db = db;
        _authorization = authorization;
    }

    public async Task<IReadOnlyList<DirectSaleListItem>> ListAsync(ClaimsPrincipal actor, string? search = null)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return [];

        var query = _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed);

        var term = search?.Trim();

        if (!string.IsNullOrWhiteSpace(term))
        {
            var normalized = term.ToLower();
            var saleId = int.TryParse(term, out var parsedId) ? parsedId : 0;

            query = query.Where(sale =>
                sale.SaleNumber.ToLower().Contains(normalized) ||
                (sale.CustomerName != null && sale.CustomerName.ToLower().Contains(normalized)) ||
                sale.ProcessedByName.ToLower().Contains(normalized) ||
                (sale.CustomerPhone != null && sale.CustomerPhone.Contains(term)) ||
                (saleId > 0 && sale.Id == saleId));
        }

        var sales = await query
            .OrderByDescending(sale => sale.CreatedAt)
            .ThenByDescending(sale => sale.Id)
            .Include(sale => sale.Items)
            .ToListAsync();

        return sales.Select(sale => new DirectSaleListItem(
            sale.Id,
            sale.SaleNumber,
            DisplayCustomer(sale.CustomerName),
            sale.CustomerPhone,
            sale.ProcessedByName,
            sale.CreatedAt,
            sale.TotalAmount,
            Summarize(sale.Items))).ToList();
    }

    public async Task<SaleDetail?> GetAsync(ClaimsPrincipal actor, int saleId)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return null;

        var sale = await _db.Sales
            .AsNoTracking()
            .Include(item => item.Items)
            .FirstOrDefaultAsync(item => item.Id == saleId && item.Status == SaleStatus.Completed);

        if (sale is null)
            return null;

        var lines = sale.Items
            .OrderBy(item => item.ProductName)
            .ThenBy(item => item.Id)
            .Select(item => new SaleLineDetail(
                item.ProductName,
                item.SKU,
                item.UnitPrice,
                item.Quantity,
                item.LineTotal))
            .ToList();

        return new SaleDetail(
            sale.Id,
            sale.SaleNumber,
            DisplayCustomer(sale.CustomerName),
            sale.CustomerPhone,
            sale.ProcessedByName,
            sale.CreatedAt,
            sale.TotalAmount,
            lines);
    }

    public async Task<DirectSaleActionResult> CreateAsync(
        ClaimsPrincipal actor,
        int customerId,
        IReadOnlyList<SaleLineInput> lines)
    {
        if (!await IsEmployeeOrAdminAsync(actor))
            return DirectSaleActionResult.Fail(Forbidden, "You are not authorized to create a sale.");

        if (!SaleStock.TryCombine(lines, out var merged, out var lineError))
            return DirectSaleActionResult.Fail(Validation, lineError!);

        if (customerId <= 0)
            return DirectSaleActionResult.Fail(Validation, "Select a customer.");

        var userId = actor.FindFirstValue(ClaimTypes.NameIdentifier);

        if (string.IsNullOrWhiteSpace(userId))
            return DirectSaleActionResult.Fail(Forbidden, "Your account could not be identified.");

        var employee = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(user => user.Id == userId);

        if (employee is null || !employee.IsActive)
            return DirectSaleActionResult.Fail(Forbidden, "Your account cannot process sales.");

        var customer = await _db.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == customerId && item.IsActive);

        if (customer is null)
            return DirectSaleActionResult.Fail(Validation, "Select an active customer.");

        var productIds = merged.Select(line => line.ProductId).OrderBy(id => id).ToArray();

        // Lock the product rows, then re-read stock. The sale, its lines, and the
        // stock deduction commit together, so a rejected sale does not change inventory.
        await using var dbTransaction = await _db.Database.BeginTransactionAsync();

        try
        {
            foreach (var productId in productIds)
                await LockProductRowAsync(productId);

            foreach (var productId in productIds)
            {
                var tracked = _db.Products.Local.FirstOrDefault(product => product.Id == productId);

                if (tracked is not null)
                    _db.Entry(tracked).State = EntityState.Detached;
            }

            var products = await _db.Products
                .Where(product => productIds.Contains(product.Id))
                .ToListAsync();

            if (products.Count != productIds.Length)
                return DirectSaleActionResult.Fail(Validation, "One or more selected products could not be found.");

            if (products.Any(product => !product.IsActive))
                return DirectSaleActionResult.Fail(Validation, "One or more selected products are no longer available.");

            var productsById = products.ToDictionary(product => product.Id);
            var stockError = SaleStock.Validate(merged
                .Select(line =>
                {
                    var product = productsById[line.ProductId];
                    return new SaleStockLine(product.Name, product.QuantityInStock, line.Quantity);
                })
                .ToList());

            if (stockError is not null)
                return DirectSaleActionResult.Fail(InsufficientStock, stockError);

            var saleItems = new List<SaleItem>(merged.Count);
            var lineTotals = new List<decimal>(merged.Count);
            var stockChanges = new List<(Product Product, int Previous, int Next, int Sold)>();

            foreach (var line in merged)
            {
                var product = productsById[line.ProductId];

                decimal lineTotal;

                try
                {
                    lineTotal = SaleCalculator.LineTotal(product.SellingPrice, line.Quantity);
                }
                catch (ArgumentOutOfRangeException)
                {
                    return DirectSaleActionResult.Fail(
                        Validation,
                        $"Enter a valid quantity for {product.Name}.");
                }

                var previous = product.QuantityInStock;
                var next = SaleStock.Remaining(previous, line.Quantity);
                lineTotals.Add(lineTotal);
                stockChanges.Add((product, previous, next, line.Quantity));
                saleItems.Add(new SaleItem
                {
                    ProductId = product.Id,
                    ProductName = product.Name,
                    SKU = product.SKU,
                    UnitPrice = product.SellingPrice,
                    UnitCostPrice = product.CostPrice,
                    Quantity = line.Quantity,
                    LineTotal = lineTotal
                });
            }

            decimal total;

            try
            {
                total = SaleCalculator.SaleTotal(lineTotals);
            }
            catch (ArgumentOutOfRangeException)
            {
                return DirectSaleActionResult.Fail(Validation, "The sale total could not be calculated.");
            }

            var employeeName = $"{employee.FirstName} {employee.LastName}".Trim();

            if (string.IsNullOrWhiteSpace(employeeName))
                employeeName = employee.Email ?? "Employee";

            var customerName = $"{customer.FirstName} {customer.LastName}".Trim();
            var soldAt = DateTime.UtcNow;

            var sale = new Sale
            {
                SaleNumber = NewSaleNumber(),
                CustomerId = customer.Id,
                CustomerName = TrimTo(customerName, 200),
                CustomerPhone = customer.PhoneNumber,
                ProcessedByUserId = employee.Id,
                ProcessedByName = TrimTo(employeeName, 200),
                Subtotal = total,
                DiscountAmount = 0,
                TotalAmount = total,
                Status = SaleStatus.Completed,
                PaymentStatus = PaymentStatus.Unpaid,
                CreatedAt = soldAt,
                Items = saleItems
            };

            foreach (var change in stockChanges)
            {
                change.Product.QuantityInStock = change.Next;
                change.Product.UpdatedAt = soldAt;
                _db.InventoryTransactions.Add(new InventoryTransaction
                {
                    ProductId = change.Product.Id,
                    Sale = sale,
                    TransactionType = InventoryTransactionType.StockIssued,
                    Quantity = change.Sold,
                    PreviousQuantity = change.Previous,
                    NewQuantity = change.Next,
                    Notes = TrimTo($"Sale {sale.SaleNumber}", 500),
                    CreatedAt = soldAt,
                    CreatedByUserId = employee.Id
                });
            }

            _db.Sales.Add(sale);
            await _db.SaveChangesAsync();
            await dbTransaction.CommitAsync();

            return DirectSaleActionResult.Ok(Created, sale.Id);
        }
        catch (DbUpdateException)
        {
            await dbTransaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            return DirectSaleActionResult.Fail(Validation, "The sale could not be saved. Try again.");
        }
    }

    private async Task LockProductRowAsync(int productId)
    {
        var current = _db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("Stock cannot be locked without an open sale transaction.");

        var connection = _db.Database.GetDbConnection();

        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.Transaction = current.GetDbTransaction();
        command.CommandText = """SELECT "Id" FROM "Products" WHERE "Id" = @id FOR UPDATE""";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = productId;
        command.Parameters.Add(parameter);

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
        }
    }

    private static string Summarize(IEnumerable<SaleItem> items)
    {
        var list = items.OrderBy(item => item.ProductName).ToList();

        if (list.Count == 0)
            return "No products";

        var shown = list
            .Take(3)
            .Select(item => $"{item.ProductName} x {item.Quantity}");

        var summary = string.Join(", ", shown);

        if (list.Count > 3)
            summary += $" + {list.Count - 3} more";

        return summary;
    }

    private static string DisplayCustomer(string? customerName)
    {
        return string.IsNullOrWhiteSpace(customerName) ? "Customer" : customerName;
    }

    private static string NewSaleNumber()
    {
        return $"SF-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";
    }

    private static string TrimTo(string value, int maxLength)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private async Task<bool> IsEmployeeOrAdminAsync(ClaimsPrincipal actor)
    {
        var result = await _authorization.AuthorizeAsync(
            actor,
            StockFlowAuthorization.EmployeePolicy);

        return result.Succeeded;
    }
}
