
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using StockFlow.Components.Services;
using StockFlow.Constants;
using StockFlow.Data;
using StockFlow.Models;

namespace StockFlow.Tests;

public partial class AuthenticationAuthorizationTests
{
    private async Task<InventoryActionResult> ExecuteConcurrentIssueAsync(
        int productId,
        int quantity)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        return await service.IssueStockAsync(actor, productId, quantity, "Concurrent issue test");
    }

    private async Task<InventoryActionResult> ExecuteConcurrentReceiptAsync(
        int productId,
        int quantity)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<InventoryService>();
        var actor = CreateProductTestActor(_employee.Id, _employee.Email!, Roles.Employee);

        return await service.ReceiveStockAsync(actor, productId, quantity, "Concurrent receipt test");
    }

    [TestMethod]
    public async Task ConcurrentStockIssuesCannotCauseNegativeStock()
    {
        int productId;

        await using (var setupScope = _factory.Services.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var product = await CreateInventoryTestProductAsync(db, quantity: 10);
            productId = product.Id;
        }

        var operations = await Task.WhenAll(
            Task.Run(() => ExecuteConcurrentIssueAsync(productId, 7)),
            Task.Run(() => ExecuteConcurrentIssueAsync(productId, 7)));

        Assert.AreEqual(1, operations.Count(result => result.Succeeded),
            "Exactly one issue should succeed when two operations each request 7 units from stock of 10.");

        Assert.IsTrue(
            operations.All(result =>
                result.Succeeded ||
                result.Code == "insufficientstock"),
            "The unsuccessful operation should return a controlled insufficient-stock result.");

        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var updatedProduct = await verificationDb.Products.SingleAsync(p => p.Id == productId);
        var transactions = await verificationDb.InventoryTransactions
            .Where(t => t.ProductId == productId)
            .ToListAsync();

        Assert.AreEqual(3, updatedProduct.QuantityInStock);
        Assert.IsTrue(updatedProduct.QuantityInStock >= 0);
        Assert.AreEqual(1, transactions.Count);
        Assert.AreEqual(InventoryTransactionType.StockIssued, transactions[0].TransactionType);
        Assert.AreEqual(7, transactions[0].Quantity);
        Assert.AreEqual(10, transactions[0].PreviousQuantity);
        Assert.AreEqual(3, transactions[0].NewQuantity);
    }

    [TestMethod]
    public async Task ConcurrentStockReceiptsDoNotLoseUpdates()
    {
        int productId;

        await using (var setupScope = _factory.Services.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var product = await CreateInventoryTestProductAsync(db, quantity: 10);
            productId = product.Id;
        }

        var operations = await Task.WhenAll(
            Task.Run(() => ExecuteConcurrentReceiptAsync(productId, 5)),
            Task.Run(() => ExecuteConcurrentReceiptAsync(productId, 5)));

        Assert.IsTrue(
            operations.All(result => result.Succeeded),
            "Both concurrent receipts should succeed. " +
            string.Join("; ", operations.Select(result => $"{result.Code}: {result.Detail}")));

        await using var verificationScope = _factory.Services.CreateAsyncScope();
        var verificationDb = verificationScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var updatedProduct = await verificationDb.Products.SingleAsync(p => p.Id == productId);
        var transactions = await verificationDb.InventoryTransactions
            .Where(t => t.ProductId == productId)
            .OrderBy(t => t.Id)
            .ToListAsync();

        Assert.AreEqual(20, updatedProduct.QuantityInStock);
        Assert.AreEqual(2, transactions.Count);
        Assert.AreEqual(InventoryTransactionType.StockReceived, transactions[0].TransactionType);
        Assert.AreEqual(InventoryTransactionType.StockReceived, transactions[1].TransactionType);
        Assert.AreEqual(10, transactions.Sum(t => t.Quantity));

        Assert.AreEqual(
            updatedProduct.QuantityInStock,
            transactions.OrderBy(t => t.Id).Last().NewQuantity,
            "The latest inventory transaction must agree with the product's stock balance.");
    }
}
