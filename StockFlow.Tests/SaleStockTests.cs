using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;

namespace StockFlow.Tests;

[TestClass]
public class SaleStockTests
{
    [TestMethod]
    public void TryCombine_SumsRepeatedEntriesForTheSameProduct()
    {
        var combined = Combine(
            new SaleLineInput(4, 2),
            new SaleLineInput(4, 3),
            new SaleLineInput(9, 1));

        Assert.AreEqual(2, combined.Count);
        Assert.AreEqual(5, combined.Single(line => line.ProductId == 4).Quantity);
        Assert.AreEqual(1, combined.Single(line => line.ProductId == 9).Quantity);
    }

    [TestMethod]
    public void TryCombine_RejectsZeroAndNegativeQuantities()
    {
        Assert.IsFalse(SaleStock.TryCombine([new SaleLineInput(1, 0)], out _, out var zeroError));
        Assert.IsNotNull(zeroError);
        StringAssert.Contains(zeroError, "greater than zero");

        Assert.IsFalse(SaleStock.TryCombine([new SaleLineInput(1, -2)], out _, out var negativeError));
        Assert.IsNotNull(negativeError);
        StringAssert.Contains(negativeError, "greater than zero");
    }

    [TestMethod]
    public void Validate_RejectsARequestAboveAvailableStock()
    {
        var message = SaleStock.Validate([new SaleStockLine("Coffee", 5, 8)]);

        Assert.IsNotNull(message);
        StringAssert.Contains(message, "Coffee");
        StringAssert.Contains(message, "5");
        StringAssert.Contains(message, "8");
    }

    [TestMethod]
    public void Validate_AcceptsARequestThatUsesAllAvailableStock()
    {
        Assert.IsNull(SaleStock.Validate([new SaleStockLine("Rice", 3, 3)]));
    }

    [TestMethod]
    public void Validate_RejectsARequestWhenNothingIsInStock()
    {
        var message = SaleStock.Validate([new SaleStockLine("Soap", 0, 1)]);

        Assert.IsNotNull(message);
        StringAssert.Contains(message, "Soap");
        StringAssert.Contains(message, "0");
    }

    [TestMethod]
    public void Validate_ChecksEveryProductAndKeepsTheValidOnesQuiet()
    {
        var message = SaleStock.Validate(
        [
            new SaleStockLine("Coffee", 5, 2),
            new SaleStockLine("Soap", 0, 1)
        ]);

        Assert.IsNotNull(message);
        StringAssert.Contains(message, "Soap");
        Assert.IsFalse(message.Contains("Coffee", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Validate_UsesTheCombinedQuantityForARepeatedProduct()
    {
        var combined = Combine(new SaleLineInput(4, 3), new SaleLineInput(4, 3));
        var requested = combined.Single().Quantity;

        var message = SaleStock.Validate([new SaleStockLine("Coffee", 5, requested)]);

        Assert.IsNotNull(message);
        StringAssert.Contains(message, "6");
    }

    [TestMethod]
    public void Remaining_SubtractsTheSoldQuantity()
    {
        Assert.AreEqual(6, SaleStock.Remaining(10, 4));
        Assert.AreEqual(0, SaleStock.Remaining(3, 3));
    }

    [TestMethod]
    public void Remaining_RejectsASaleThatWouldMakeStockNegative()
    {
        Assert.ThrowsException<InvalidOperationException>(() => SaleStock.Remaining(5, 8));
        Assert.ThrowsException<InvalidOperationException>(() => SaleStock.Remaining(0, 1));
    }

    private static IReadOnlyList<SaleLineInput> Combine(params SaleLineInput[] lines)
    {
        Assert.IsTrue(SaleStock.TryCombine(lines, out var combined, out var error), error);
        return combined;
    }
}
