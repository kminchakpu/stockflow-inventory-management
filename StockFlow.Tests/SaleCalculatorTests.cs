using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;

namespace StockFlow.Tests;

[TestClass]
public class SaleCalculatorTests
{
    [TestMethod]
    public void LineTotal_MultipliesUnitPriceByQuantity()
    {
        Assert.AreEqual(21.00m, SaleCalculator.LineTotal(10.50m, 2));
        Assert.AreEqual(29.97m, SaleCalculator.LineTotal(9.99m, 3));
        Assert.AreEqual(50.00m, SaleCalculator.LineTotal(12.50m, 4));
        Assert.AreEqual(0.30m, SaleCalculator.LineTotal(0.10m, 3));
    }

    [TestMethod]
    public void LineTotal_RoundsHalfAwayFromZeroToCurrency()
    {
        Assert.AreEqual(1.01m, SaleCalculator.LineTotal(1.005m, 1));
        Assert.AreEqual(20.00m, SaleCalculator.LineTotal(19.999m, 1));
    }

    [TestMethod]
    public void LineTotal_AllowsAZeroPrice()
    {
        Assert.AreEqual(0m, SaleCalculator.LineTotal(0m, 5));
    }

    [TestMethod]
    public void LineTotal_RejectsQuantityBelowOne()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => SaleCalculator.LineTotal(10m, 0));
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => SaleCalculator.LineTotal(10m, -1));
    }

    [TestMethod]
    public void LineTotal_RejectsANegativePrice()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => SaleCalculator.LineTotal(-0.01m, 1));
    }

    [TestMethod]
    public void LineTotal_RejectsAnOverflowingTotal()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => SaleCalculator.LineTotal(decimal.MaxValue, 2));
    }

    [TestMethod]
    public void SaleTotal_SumsDifferentLineTotals()
    {
        var total = SaleCalculator.SaleTotal(
        [
            SaleCalculator.LineTotal(10.50m, 2),
            SaleCalculator.LineTotal(3.25m, 1)
        ]);

        Assert.AreEqual(24.25m, total);
    }

    [TestMethod]
    public void SaleTotal_RoundsTheCombinedAmount()
    {
        Assert.AreEqual(1.23m, SaleCalculator.SaleTotal([1.225m]));
    }

    [TestMethod]
    public void SaleTotal_RejectsANegativeLine()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => SaleCalculator.SaleTotal([10m, -1m]));
    }
}
