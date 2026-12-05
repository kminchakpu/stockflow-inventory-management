namespace StockFlow.Components.Services;

public static class SaleCalculator
{
    public static decimal LineTotal(decimal unitPrice, int quantity)
    {
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Quantity must be greater than zero.");

        if (unitPrice < 0)
            throw new ArgumentOutOfRangeException(nameof(unitPrice), "Unit price cannot be negative.");

        try
        {
            return decimal.Round(unitPrice * quantity, 2, MidpointRounding.AwayFromZero);
        }
        catch (OverflowException)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), "Line total is too large.");
        }
    }

    public static decimal SaleTotal(IEnumerable<decimal> lineTotals)
    {
        ArgumentNullException.ThrowIfNull(lineTotals);

        decimal total = 0;

        foreach (var lineTotal in lineTotals)
        {
            if (lineTotal < 0)
                throw new ArgumentOutOfRangeException(nameof(lineTotals), "Line totals cannot be negative.");

            try
            {
                total += lineTotal;
            }
            catch (OverflowException)
            {
                throw new ArgumentOutOfRangeException(nameof(lineTotals), "Sale total is too large.");
            }
        }

        return decimal.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}
