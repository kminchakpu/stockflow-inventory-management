
namespace StockFlow.Models;

/// <summary>
/// A completed sale. The sale id is <see cref="Id"/>, the employee is
/// <see cref="ProcessedByUserId"/>, and the sale date is <see cref="CreatedAt"/>.
/// Line items are <see cref="Items"/>. Customer and product names are copied
/// onto the sale so later edits do not change the historical record.
/// </summary>
public enum SaleStatus
{
    Completed = 1,
    Voided = 2
}

public enum PaymentStatus
{
    Unpaid = 1,
    PartiallyPaid = 2,
    Paid = 3
}

/// <summary>
/// Represents a completed sale, including its originating order,
/// payment history, and any voiding audit information.
/// </summary>
public class Sale
{
    public int Id { get; set; }
    public string SaleNumber { get; set; } = string.Empty;

    public int? OrderId { get; set; }
    public Order? Order { get; set; }

    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }

    public string? ProcessedByUserId { get; set; }
    public ApplicationUser? ProcessedByUser { get; set; }
    public string ProcessedByName { get; set; } = string.Empty;

    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }

    public SaleStatus Status { get; set; } = SaleStatus.Completed;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Unpaid;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? VoidedAt { get; set; }
    public string? VoidedByUserId { get; set; }
    public ApplicationUser? VoidedByUser { get; set; }
    public string? VoidedByName { get; set; }
    public string? VoidReason { get; set; }

    public ICollection<SaleItem> Items { get; set; } = new List<SaleItem>();
    public ICollection<SalePayment> Payments { get; set; } = new List<SalePayment>();
}
