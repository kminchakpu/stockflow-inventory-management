
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using StockFlow.Constants;
using StockFlow.Models;

namespace StockFlow.Components.Services;

public enum ReportExportStatus
{
    Ok,
    Forbidden,
    NotFound
}

public sealed record ReportDownload(
    byte[] Content,
    string ContentType,
    string FileName);

public sealed record ReportExportResult(
    ReportExportStatus Status,
    ReportDownload? Download)
{
    public static ReportExportResult Ok(ReportDownload download) =>
        new(ReportExportStatus.Ok, download);

    public static ReportExportResult Forbidden() =>
        new(ReportExportStatus.Forbidden, null);

    public static ReportExportResult NotFound() =>
        new(ReportExportStatus.NotFound, null);
}

public sealed partial class ReportService
{
    public async Task<ReportExportResult> ExportAsync(
        System.Security.Claims.ClaimsPrincipal actor,
        string reportName,
        string? format)
    {
        if (!await IsAdminAsync(actor))
            return ReportExportResult.Forbidden();

        if (string.IsNullOrWhiteSpace(reportName))
            return ReportExportResult.NotFound();

        var kind = string.IsNullOrWhiteSpace(format)
            ? "csv"
            : format.Trim().ToLowerInvariant();

        if (kind is not ("csv" or "xlsx" or "pdf"))
            return ReportExportResult.NotFound();

        var key = reportName.Trim().ToLowerInvariant();
        var stamp = DateTime.UtcNow.ToString(
            "yyyyMMdd",
            CultureInfo.InvariantCulture);

        var sheets = await SheetsAsync(actor, key, stamp);

        if (sheets is null)
            return ReportExportResult.NotFound();

        if (sheets.Count == 0)
            return ReportExportResult.Forbidden();

        var tables = sheets
            .Select(sheet => (
                sheet.Title,
                Rows: (IReadOnlyList<string[]>)
                    sheet.Lines.Select(ParseCsvLine).ToArray()))
            .ToList();

        if (kind == "xlsx")
        {
            var name = sheets.Count == 1
                ? $"{sheets[0].FileBase}.xlsx"
                : $"stockflow-reports-{stamp}.xlsx";

            return ReportExportResult.Ok(
                new ReportDownload(
                    SpreadsheetFile.Create(tables),
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    name));
        }

        if (kind == "pdf")
        {
            var name = sheets.Count == 1
                ? $"{sheets[0].FileBase}.pdf"
                : $"stockflow-reports-{stamp}.pdf";

            return ReportExportResult.Ok(
                new ReportDownload(
                    PdfFile.Create("StockFlow reports", tables),
                    "application/pdf",
                    name));
        }

        if (sheets.Count == 1)
        {
            return ReportExportResult.Ok(
                CsvFile(
                    $"{sheets[0].FileBase}.csv",
                    sheets[0].Lines));
        }

        var files = sheets
            .Select(sheet => (
                $"{sheet.FileBase}.csv",
                CsvBytes(sheet.Lines)))
            .ToList();

        return ReportExportResult.Ok(
            new ReportDownload(
                Zip(files),
                "application/zip",
                $"stockflow-reports-{stamp}.zip"));
    }

    private async Task<List<ReportSheet>?> SheetsAsync(
        System.Security.Claims.ClaimsPrincipal actor,
        string key,
        string stamp)
    {
        if (key == "all")
        {
            return new List<ReportSheet>
            {
                new(
                    "Summary",
                    $"stockflow-summary-{stamp}",
                    await SummaryRowsAsync(actor)),

                new(
                    "Inventory",
                    $"stockflow-inventory-{stamp}",
                    await InventoryRowsAsync()),

                new(
                    "Low stock",
                    $"stockflow-low-stock-{stamp}",
                    await LowStockRowsAsync()),

                new(
                    "Sales",
                    $"stockflow-sales-{stamp}",
                    await SalesRowsAsync()),

                new(
                    "Sale items",
                    $"stockflow-sale-items-{stamp}",
                    await SaleItemRowsAsync()),

                new(
                    "Customers",
                    $"stockflow-customers-{stamp}",
                    await CustomerRowsAsync()),

                new(
                    "Employees",
                    $"stockflow-employees-{stamp}",
                    await EmployeeRowsAsync())
            };
        }

        IReadOnlyList<string>? lines = key switch
        {
            "summary" => await SummaryRowsAsync(actor),
            "inventory" => await InventoryRowsAsync(),
            "low-stock" => await LowStockRowsAsync(),
            "sales" => await SalesRowsAsync(),
            "sale-items" => await SaleItemRowsAsync(),
            "customers" => await CustomerRowsAsync(),
            "employees" => await EmployeeRowsAsync(),
            _ => null
        };

        if (lines is null)
            return null;

        var title = key switch
        {
            "summary" => "Summary",
            "inventory" => "Inventory",
            "low-stock" => "Low stock",
            "sales" => "Sales",
            "sale-items" => "Sale items",
            "customers" => "Customers",
            "employees" => "Employees",
            _ => "Report"
        };

        var baseName = key switch
        {
            "low-stock" => "low-stock",
            "sale-items" => "sale-items",
            _ => key
        };

        return
        [
            new ReportSheet(
                title,
                $"stockflow-{baseName}-{stamp}",
                lines)
        ];
    }

    private sealed record ReportSheet(
        string Title,
        string FileBase,
        IReadOnlyList<string> Lines);

    private async Task<IReadOnlyList<string>> SummaryRowsAsync(
        System.Security.Claims.ClaimsPrincipal actor)
    {
        var report = await GetAsync(actor);

        if (report is null)
            return [];

        var rows = new List<string>
        {
            Row("Metric", "Value"),
            Row("Products", report.ProductCount.ToString(CultureInfo.InvariantCulture)),
            Row("Active products", report.ActiveProductCount.ToString(CultureInfo.InvariantCulture)),
            Row("Categories", report.CategoryCount.ToString(CultureInfo.InvariantCulture)),
            Row("Customers", report.CustomerCount.ToString(CultureInfo.InvariantCulture)),
            Row("Active customers", report.ActiveCustomerCount.ToString(CultureInfo.InvariantCulture)),
            Row("Low stock products", report.LowStockCount.ToString(CultureInfo.InvariantCulture)),
            Row("Units on hand", report.UnitsOnHand.ToString(CultureInfo.InvariantCulture)),
            Row("Inventory value", Money(report.InventoryValue)),
            Row("Completed sales", report.CompletedSaleCount.ToString(CultureInfo.InvariantCulture)),
            Row("Completed sales total", Money(report.CompletedSalesTotal))
        };

        if (report.EmployeeCount is int employees)
        {
            rows.Add(
                Row(
                    "Employee accounts",
                    employees.ToString(CultureInfo.InvariantCulture)));
        }

        return rows;
    }

    private async Task<IReadOnlyList<string>> InventoryRowsAsync()
    {
        var products = await _db.Products
            .AsNoTracking()
            .OrderBy(product => product.Name)
            .Select(product => new
            {
                product.Name,
                product.SKU,
                Category = product.Category.Name,
                product.QuantityInStock,
                product.MinimumStockLevel,
                product.CostPrice,
                product.SellingPrice,
                product.IsActive
            })
            .ToListAsync();

        var rows = new List<string>
        {
            Row(
                "Product",
                "SKU",
                "Category",
                "On hand",
                "Minimum",
                "Cost price",
                "Selling price",
                "Active",
                "Low stock")
        };

        rows.AddRange(products.Select(product => Row(
            product.Name,
            product.SKU,
            product.Category,
            product.QuantityInStock.ToString(CultureInfo.InvariantCulture),
            product.MinimumStockLevel.ToString(CultureInfo.InvariantCulture),
            Money(product.CostPrice),
            Money(product.SellingPrice),
            product.IsActive ? "Yes" : "No",
            product.IsActive &&
            product.QuantityInStock <= product.MinimumStockLevel
                ? "Yes"
                : "No")));

        return rows;
    }

    private async Task<IReadOnlyList<string>> LowStockRowsAsync()
    {
        var products = await _db.Products
            .AsNoTracking()
            .Where(product =>
                product.IsActive &&
                product.QuantityInStock <= product.MinimumStockLevel)
            .OrderBy(product => product.QuantityInStock)
            .ThenBy(product => product.Name)
            .Select(product => new
            {
                product.Name,
                product.SKU,
                Category = product.Category.Name,
                product.QuantityInStock,
                product.MinimumStockLevel,
                product.SellingPrice
            })
            .ToListAsync();

        var rows = new List<string>
        {
            Row(
                "Product",
                "SKU",
                "Category",
                "On hand",
                "Minimum",
                "Selling price")
        };

        rows.AddRange(products.Select(product => Row(
            product.Name,
            product.SKU,
            product.Category,
            product.QuantityInStock.ToString(CultureInfo.InvariantCulture),
            product.MinimumStockLevel.ToString(CultureInfo.InvariantCulture),
            Money(product.SellingPrice))));

        return rows;
    }

    private async Task<IReadOnlyList<string>> SalesRowsAsync()
    {
        var sales = await _db.Sales
            .AsNoTracking()
            .Where(sale => sale.Status == SaleStatus.Completed)
            .OrderByDescending(sale => sale.CreatedAt)
            .ThenByDescending(sale => sale.Id)
            .Select(sale => new
            {
                sale.Id,
                sale.SaleNumber,
                sale.CustomerName,
                sale.CustomerPhone,
                sale.ProcessedByName,
                sale.CreatedAt,
                sale.Subtotal,
                sale.DiscountAmount,
                sale.TotalAmount,
                sale.PaymentStatus,
                ItemCount = sale.Items.Count
            })
            .ToListAsync();

        var rows = new List<string>
        {
            Row(
                "Sale id",
                "Sale number",
                "Customer",
                "Phone",
                "Employee",
                "Sold at (UTC)",
                "Items",
                "Subtotal",
                "Discount",
                "Total",
                "Payment")
        };

        rows.AddRange(sales.Select(sale => Row(
            sale.Id.ToString(CultureInfo.InvariantCulture),
            sale.SaleNumber,
            string.IsNullOrWhiteSpace(sale.CustomerName)
                ? "Customer"
                : sale.CustomerName,
            sale.CustomerPhone,
            sale.ProcessedByName,
            When(sale.CreatedAt),
            sale.ItemCount.ToString(CultureInfo.InvariantCulture),
            Money(sale.Subtotal),
            Money(sale.DiscountAmount),
            Money(sale.TotalAmount),
            sale.PaymentStatus.ToString())));

        return rows;
    }

    private async Task<IReadOnlyList<string>> SaleItemRowsAsync()
    {
        var items = await _db.SaleItems
            .AsNoTracking()
            .Where(item => item.Sale.Status == SaleStatus.Completed)
            .OrderByDescending(item => item.Sale.CreatedAt)
            .ThenBy(item => item.SaleId)
            .ThenBy(item => item.Id)
            .Select(item => new
            {
                item.Sale.SaleNumber,
                item.Sale.CreatedAt,
                item.Sale.CustomerName,
                item.ProductName,
                item.SKU,
                item.Quantity,
                item.UnitPrice,
                item.LineTotal
            })
            .ToListAsync();

        var rows = new List<string>
        {
            Row(
                "Sale number",
                "Sold at (UTC)",
                "Customer",
                "Product",
                "SKU",
                "Quantity",
                "Unit price",
                "Line total")
        };

        rows.AddRange(items.Select(item => Row(
            item.SaleNumber,
            When(item.CreatedAt),
            string.IsNullOrWhiteSpace(item.CustomerName)
                ? "Customer"
                : item.CustomerName,
            item.ProductName,
            item.SKU,
            item.Quantity.ToString(CultureInfo.InvariantCulture),
            Money(item.UnitPrice),
            Money(item.LineTotal))));

        return rows;
    }

    private async Task<IReadOnlyList<string>> CustomerRowsAsync()
    {
        var customers = await _db.Customers
            .AsNoTracking()
            .OrderBy(customer => customer.LastName)
            .ThenBy(customer => customer.FirstName)
            .ToListAsync();

        var rows = new List<string>
        {
            Row(
                "First name",
                "Last name",
                "Email",
                "Phone",
                "Company",
                "Address",
                "Notes",
                "Active",
                "Created at (UTC)")
        };

        rows.AddRange(customers.Select(customer => Row(
            customer.FirstName,
            customer.LastName,
            customer.Email,
            customer.PhoneNumber,
            customer.CompanyName,
            customer.Address,
            customer.Notes,
            customer.IsActive ? "Yes" : "No",
            When(customer.CreatedAt))));

        return rows;
    }

    private async Task<IReadOnlyList<string>> EmployeeRowsAsync()
    {
        var employees = await _users.GetUsersInRoleAsync(Roles.Employee);

        var rows = new List<string>
        {
            Row("First name", "Last name", "Email", "Active")
        };

        rows.AddRange(employees
            .OrderBy(user => user.LastName)
            .ThenBy(user => user.FirstName)
            .Select(user => Row(
                user.FirstName,
                user.LastName,
                user.Email,
                user.IsActive ? "Yes" : "No")));

        return rows;
    }

    private static ReportDownload CsvFile(
        string name,
        IReadOnlyList<string> rows) =>
        new(
            CsvBytes(rows),
            "text/csv; charset=utf-8",
            name);

    private static byte[] CsvBytes(IReadOnlyList<string> rows)
    {
        var text = string.Join("\r\n", rows) + "\r\n";
        var body = Encoding.UTF8.GetBytes(text);
        var preamble = Encoding.UTF8.GetPreamble();
        var bytes = new byte[preamble.Length + body.Length];

        Buffer.BlockCopy(body, 0, bytes, preamble.Length, body.Length);
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);

        return bytes;
    }

    private static byte[] Zip(
        IReadOnlyList<(string Name, byte[] Bytes)> files)
    {
        using var stream = new MemoryStream();

        using (var archive = new ZipArchive(
            stream,
            ZipArchiveMode.Create,
            leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = archive.CreateEntry(
                    name,
                    CompressionLevel.Fastest);

                using var entryStream = entry.Open();
                entryStream.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    private static string[] ParseCsvLine(string line)
    {
        var cells = new List<string>();
        var current = new StringBuilder();
        var quoted = false;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];

            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < line.Length && line[index + 1] == '"')
                    {
                        current.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    current.Append(character);
                }
            }
            else if (character == '"')
            {
                quoted = true;
            }
            else if (character == ',')
            {
                cells.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(character);
            }
        }

        cells.Add(current.ToString());

        return cells.ToArray();
    }

    private static string Row(params string?[] cells) =>
        string.Join(",", cells.Select(Escape));

    private static string Escape(string? value)
    {
        var text = value ?? string.Empty;

        if (text.Contains(',') ||
            text.Contains('"') ||
            text.Contains('\n') ||
            text.Contains('\r'))
        {
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }

        return text;
    }

    private static string Money(decimal value) =>
        value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string When(DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Local => value.ToUniversalTime(),
            DateTimeKind.Utc => value,
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

        return utc.ToString(
            "yyyy-MM-dd HH:mm",
            CultureInfo.InvariantCulture);
    }
}
