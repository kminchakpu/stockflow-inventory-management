namespace StockFlow.Models;
public enum OrderStatus
{
    Pending = 1,
    Confirmed = 2,
    Converted = 3,
    Cancelled = 4
}
public class Order
{
    public int Id { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? CustomerName { get; set; }
    public string? CustomerPhone { get; set; }
    public string? CreatedByUserId { get; set; }
    public ApplicationUser? CreatedByUser { get; set; }
    public string CreatedByName { get; set; } = string.Empty;
    public string? ConfirmedByUserId { get; set; }
    public ApplicationUser? ConfirmedByUser { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public DateTime? ConvertedAt { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public ICollection<OrderItem> Items { get; set; } = new List<OrderItem>();
    public Sale? Sale { get; set; }
}
