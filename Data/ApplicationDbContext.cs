
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using StockFlow.Models;

namespace StockFlow.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<InventoryTransaction> InventoryTransactions => Set<InventoryTransaction>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<SalePayment> SalePayments => Set<SalePayment>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Category>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Categories_Name_NotEmpty",
                    "LENGTH(BTRIM(\"Name\")) > 0");
            });

            entity.Property(category => category.Name)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(category => category.Description)
                .HasMaxLength(500);

            entity.HasIndex(category => category.Name)
                .IsUnique();
        });

        builder.Entity<Product>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Products_CostPrice_NonNegative",
                    "\"CostPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_Products_SellingPrice_NonNegative",
                    "\"SellingPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_Products_QuantityInStock_NonNegative",
                    "\"QuantityInStock\" >= 0");

                table.HasCheckConstraint(
                    "CK_Products_MinimumStockLevel_NonNegative",
                    "\"MinimumStockLevel\" >= 0");

                table.HasCheckConstraint(
                    "CK_Products_SKU_NotEmpty",
                    "LENGTH(BTRIM(\"SKU\")) > 0");

                table.HasCheckConstraint(
                    "CK_Products_Name_NotEmpty",
                    "LENGTH(BTRIM(\"Name\")) > 0");
            });

            entity.Property(product => product.SKU)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(product => product.Name)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(product => product.Description)
                .HasMaxLength(1000);

            entity.Property(product => product.CostPrice)
                .HasPrecision(18, 2);

            entity.Property(product => product.SellingPrice)
                .HasPrecision(18, 2);

            entity.HasIndex(product => product.SKU)
                .IsUnique();

            entity.HasOne(product => product.Category)
                .WithMany()
                .HasForeignKey(product => product.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<InventoryTransaction>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_InventoryTransactions_PreviousQuantity_NonNegative",
                    "\"PreviousQuantity\" >= 0");

                table.HasCheckConstraint(
                    "CK_InventoryTransactions_NewQuantity_NonNegative",
                    "\"NewQuantity\" >= 0");

                table.HasCheckConstraint(
                    "CK_InventoryTransactions_TransactionType_Valid",
                    "\"TransactionType\" IN (1, 2, 3, 4)");
            });

            entity.Property(transaction => transaction.Notes)
                .HasMaxLength(500);

            entity.HasOne(transaction => transaction.Product)
                .WithMany()
                .HasForeignKey(transaction => transaction.ProductId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(transaction => transaction.CreatedByUser)
                .WithMany()
                .HasForeignKey(transaction => transaction.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(transaction => transaction.Sale)
                .WithMany()
                .HasForeignKey(transaction => transaction.SaleId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<Customer>(entity =>
        {
            entity.Property(customer => customer.FirstName)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(customer => customer.LastName)
                .IsRequired()
                .HasMaxLength(100);

            entity.Property(customer => customer.Email)
                .HasMaxLength(254);

            entity.Property(customer => customer.PhoneNumber)
                .IsRequired()
                .HasMaxLength(30);

            entity.Property(customer => customer.CompanyName)
                .HasMaxLength(150);

            entity.Property(customer => customer.Address)
                .HasMaxLength(500);

            entity.Property(customer => customer.Notes)
                .HasMaxLength(1000);

            entity.HasIndex(customer => customer.PhoneNumber)
                .IsUnique();

            entity.HasIndex(customer => customer.Email)
                .IsUnique()
                .HasFilter("\"Email\" IS NOT NULL");
        });

        builder.Entity<Order>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Orders_Subtotal_NonNegative",
                    "\"Subtotal\" >= 0");

                table.HasCheckConstraint(
                    "CK_Orders_DiscountAmount_NonNegative",
                    "\"DiscountAmount\" >= 0");

                table.HasCheckConstraint(
                    "CK_Orders_Discount_NotGreaterThanSubtotal",
                    "\"DiscountAmount\" <= \"Subtotal\"");

                table.HasCheckConstraint(
                    "CK_Orders_TotalAmount_NonNegative",
                    "\"TotalAmount\" >= 0");

                table.HasCheckConstraint(
                    "CK_Orders_Status_Valid",
                    "\"Status\" IN (1, 2, 3, 4)");
            });

            entity.Property(order => order.OrderNumber)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(order => order.CustomerName)
                .HasMaxLength(200);

            entity.Property(order => order.CustomerPhone)
                .HasMaxLength(30);

            entity.Property(order => order.CreatedByName)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(order => order.Notes)
                .HasMaxLength(500);

            entity.Property(order => order.Subtotal)
                .HasPrecision(18, 2);

            entity.Property(order => order.DiscountAmount)
                .HasPrecision(18, 2);

            entity.Property(order => order.TotalAmount)
                .HasPrecision(18, 2);

            entity.HasIndex(order => order.OrderNumber)
                .IsUnique();

            entity.HasOne(order => order.Customer)
                .WithMany()
                .HasForeignKey(order => order.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(order => order.CreatedByUser)
                .WithMany()
                .HasForeignKey(order => order.CreatedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(order => order.ConfirmedByUser)
                .WithMany()
                .HasForeignKey(order => order.ConfirmedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.Entity<OrderItem>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_OrderItems_Quantity_Positive",
                    "\"Quantity\" > 0");

                table.HasCheckConstraint(
                    "CK_OrderItems_UnitPrice_NonNegative",
                    "\"UnitPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_OrderItems_UnitCostPrice_NonNegative",
                    "\"UnitCostPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_OrderItems_LineTotal_NonNegative",
                    "\"LineTotal\" >= 0");
            });

            entity.Property(item => item.ProductName)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(item => item.SKU)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(item => item.UnitPrice)
                .HasPrecision(18, 2);

            entity.Property(item => item.UnitCostPrice)
                .HasPrecision(18, 2);

            entity.Property(item => item.LineTotal)
                .HasPrecision(18, 2);

            entity.HasOne(item => item.Order)
                .WithMany(order => order.Items)
                .HasForeignKey(item => item.OrderId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(item => item.Product)
                .WithMany()
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Sale>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_Sales_Subtotal_NonNegative",
                    "\"Subtotal\" >= 0");

                table.HasCheckConstraint(
                    "CK_Sales_DiscountAmount_NonNegative",
                    "\"DiscountAmount\" >= 0");

                table.HasCheckConstraint(
                    "CK_Sales_Discount_NotGreaterThanSubtotal",
                    "\"DiscountAmount\" <= \"Subtotal\"");

                table.HasCheckConstraint(
                    "CK_Sales_TotalAmount_NonNegative",
                    "\"TotalAmount\" >= 0");

                table.HasCheckConstraint(
                    "CK_Sales_Status_Valid",
                    "\"Status\" IN (1, 2)");

                table.HasCheckConstraint(
                    "CK_Sales_PaymentStatus_Valid",
                    "\"PaymentStatus\" IN (1, 2, 3)");

                table.HasCheckConstraint(
                    "CK_Sales_VoidingMetadata_Consistent",
                    "(\"Status\" = 1 " +
                    "AND \"VoidReason\" IS NULL " +
                    "AND \"VoidedAt\" IS NULL " +
                    "AND \"VoidedByName\" IS NULL " +
                    "AND \"VoidedByUserId\" IS NULL) " +
                    "OR " +
                    "(\"Status\" = 2 " +
                    "AND \"VoidReason\" IS NOT NULL " +
                    "AND LENGTH(BTRIM(\"VoidReason\")) > 0 " +
                    "AND \"VoidedAt\" IS NOT NULL)");
            });

            entity.Property(sale => sale.SaleNumber)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(sale => sale.CustomerName)
                .HasMaxLength(200);

            entity.Property(sale => sale.CustomerPhone)
                .HasMaxLength(30);

            entity.Property(sale => sale.ProcessedByName)
                .IsRequired()
                .HasMaxLength(200);

            entity.Property(sale => sale.VoidedByName)
                .HasMaxLength(200);

            entity.Property(sale => sale.VoidReason)
                .HasMaxLength(500);

            entity.Property(sale => sale.Subtotal)
                .HasPrecision(18, 2);

            entity.Property(sale => sale.DiscountAmount)
                .HasPrecision(18, 2);

            entity.Property(sale => sale.TotalAmount)
                .HasPrecision(18, 2);

            entity.HasIndex(sale => sale.SaleNumber)
                .IsUnique();

            entity.HasOne(sale => sale.Customer)
                .WithMany()
                .HasForeignKey(sale => sale.CustomerId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(sale => sale.ProcessedByUser)
                .WithMany()
                .HasForeignKey(sale => sale.ProcessedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(sale => sale.VoidedByUser)
                .WithMany()
                .HasForeignKey(sale => sale.VoidedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(sale => sale.Order)
                .WithOne(order => order.Sale)
                .HasForeignKey<Sale>(sale => sale.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(sale => sale.OrderId)
                .IsUnique();
        });

        builder.Entity<SaleItem>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_SaleItems_Quantity_Positive",
                    "\"Quantity\" > 0");

                table.HasCheckConstraint(
                    "CK_SaleItems_UnitPrice_NonNegative",
                    "\"UnitPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_SaleItems_UnitCostPrice_NonNegative",
                    "\"UnitCostPrice\" >= 0");

                table.HasCheckConstraint(
                    "CK_SaleItems_LineTotal_NonNegative",
                    "\"LineTotal\" >= 0");
            });

            entity.Property(item => item.ProductName)
                .IsRequired()
                .HasMaxLength(150);

            entity.Property(item => item.SKU)
                .IsRequired()
                .HasMaxLength(50);

            entity.Property(item => item.UnitPrice)
                .HasPrecision(18, 2);

            entity.Property(item => item.UnitCostPrice)
                .HasPrecision(18, 2);

            entity.Property(item => item.LineTotal)
                .HasPrecision(18, 2);

            entity.HasOne(item => item.Sale)
                .WithMany(sale => sale.Items)
                .HasForeignKey(item => item.SaleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(item => item.Product)
                .WithMany()
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SalePayment>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    "CK_SalePayments_Amount_Positive",
                    "\"Amount\" > 0");

                table.HasCheckConstraint(
                    "CK_SalePayments_Method_Valid",
                    "\"Method\" IN (1, 2, 3, 4)");
            });

            entity.Property(payment => payment.Amount)
                .HasPrecision(18, 2);

            entity.Property(payment => payment.Reference)
                .HasMaxLength(150);

            entity.Property(payment => payment.ReceivedByName)
                .IsRequired()
                .HasMaxLength(200);

            entity.HasOne(payment => payment.Sale)
                .WithMany(sale => sale.Payments)
                .HasForeignKey(payment => payment.SaleId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(payment => payment.ReceivedByUser)
                .WithMany()
                .HasForeignKey(payment => payment.ReceivedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }
}
