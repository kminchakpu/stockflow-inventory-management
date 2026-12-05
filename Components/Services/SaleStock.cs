namespace StockFlow.Components.Services;

public sealed record SaleStockLine(string ProductName, int Available, int Requested);

public static class SaleStock
{
    public static bool TryCombine(
        IReadOnlyList<SaleLineInput>? lines,
        out IReadOnlyList<SaleLineInput> combined,
        out string? error)
    {
        combined = [];
        error = null;

        if (lines is null || lines.Count == 0)
        {
            error = "Add at least one product.";
            return false;
        }

        var quantities = new Dictionary<int, int>();

        foreach (var line in lines)
        {
            if (line.ProductId <= 0)
            {
                error = "Select a valid product.";
                return false;
            }

            if (line.Quantity <= 0)
            {
                error = "Quantity must be greater than zero.";
                return false;
            }

            if (quantities.TryGetValue(line.ProductId, out var existing))
            {
                try
                {
                    quantities[line.ProductId] = checked(existing + line.Quantity);
                }
                catch (OverflowException)
                {
                    error = "Quantity is too large.";
                    return false;
                }
            }
            else
            {
                quantities[line.ProductId] = line.Quantity;
            }
        }

        combined = quantities
            .Select(pair => new SaleLineInput(pair.Key, pair.Value))
            .ToList();

        return true;
    }

    public static string? Validate(IReadOnlyList<SaleStockLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
            return "Add at least one product.";

        var messages = new List<string>();

        foreach (var line in lines)
        {
            var name = string.IsNullOrWhiteSpace(line.ProductName)
                ? "A selected product"
                : line.ProductName.Trim();

            if (line.Requested <= 0)
            {
                messages.Add($"Enter a quantity greater than zero for {name}.");
                continue;
            }

            if (line.Available < line.Requested)
            {
                messages.Add($"{name} has {line.Available} available, but {line.Requested} was requested.");
            }
        }

        return messages.Count == 0 ? null : string.Join(" ", messages);
    }

    public static int Remaining(int available, int requested)
    {
        if (requested <= 0)
            throw new ArgumentOutOfRangeException(nameof(requested), "Quantity must be greater than zero.");

        if (available < requested)
            throw new InvalidOperationException("There is not enough stock available.");

        return available - requested;
    }
}
