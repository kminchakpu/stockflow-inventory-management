using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockFlow.Migrations
{
    /// <inheritdoc />
    public partial class AddDatabaseIntegrityConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_Discount_NotGreaterThanSubtotal",
                table: "Sales",
                sql: "\"DiscountAmount\" <= \"Subtotal\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_DiscountAmount_NonNegative",
                table: "Sales",
                sql: "\"DiscountAmount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_PaymentStatus_Valid",
                table: "Sales",
                sql: "\"PaymentStatus\" IN (1, 2, 3)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_Status_Valid",
                table: "Sales",
                sql: "\"Status\" IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_Subtotal_NonNegative",
                table: "Sales",
                sql: "\"Subtotal\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_TotalAmount_NonNegative",
                table: "Sales",
                sql: "\"TotalAmount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Sales_VoidingMetadata_Consistent",
                table: "Sales",
                sql: "(\"Status\" = 1 AND \"VoidReason\" IS NULL AND \"VoidedAt\" IS NULL AND \"VoidedByName\" IS NULL AND \"VoidedByUserId\" IS NULL) OR (\"Status\" = 2 AND \"VoidReason\" IS NOT NULL AND LENGTH(BTRIM(\"VoidReason\")) > 0 AND \"VoidedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePayments_Amount_Positive",
                table: "SalePayments",
                sql: "\"Amount\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SalePayments_Method_Valid",
                table: "SalePayments",
                sql: "\"Method\" IN (1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_LineTotal_NonNegative",
                table: "SaleItems",
                sql: "\"LineTotal\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_Quantity_Positive",
                table: "SaleItems",
                sql: "\"Quantity\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_UnitCostPrice_NonNegative",
                table: "SaleItems",
                sql: "\"UnitCostPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_SaleItems_UnitPrice_NonNegative",
                table: "SaleItems",
                sql: "\"UnitPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_CostPrice_NonNegative",
                table: "Products",
                sql: "\"CostPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_MinimumStockLevel_NonNegative",
                table: "Products",
                sql: "\"MinimumStockLevel\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_Name_NotEmpty",
                table: "Products",
                sql: "LENGTH(BTRIM(\"Name\")) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_QuantityInStock_NonNegative",
                table: "Products",
                sql: "\"QuantityInStock\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_SellingPrice_NonNegative",
                table: "Products",
                sql: "\"SellingPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Products_SKU_NotEmpty",
                table: "Products",
                sql: "LENGTH(BTRIM(\"SKU\")) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_Discount_NotGreaterThanSubtotal",
                table: "Orders",
                sql: "\"DiscountAmount\" <= \"Subtotal\"");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_DiscountAmount_NonNegative",
                table: "Orders",
                sql: "\"DiscountAmount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_Status_Valid",
                table: "Orders",
                sql: "\"Status\" IN (1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_Subtotal_NonNegative",
                table: "Orders",
                sql: "\"Subtotal\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Orders_TotalAmount_NonNegative",
                table: "Orders",
                sql: "\"TotalAmount\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItems_LineTotal_NonNegative",
                table: "OrderItems",
                sql: "\"LineTotal\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItems_Quantity_Positive",
                table: "OrderItems",
                sql: "\"Quantity\" > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItems_UnitCostPrice_NonNegative",
                table: "OrderItems",
                sql: "\"UnitCostPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderItems_UnitPrice_NonNegative",
                table: "OrderItems",
                sql: "\"UnitPrice\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryTransactions_NewQuantity_NonNegative",
                table: "InventoryTransactions",
                sql: "\"NewQuantity\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryTransactions_PreviousQuantity_NonNegative",
                table: "InventoryTransactions",
                sql: "\"PreviousQuantity\" >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_InventoryTransactions_TransactionType_Valid",
                table: "InventoryTransactions",
                sql: "\"TransactionType\" IN (1, 2, 3, 4)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Categories_Name_NotEmpty",
                table: "Categories",
                sql: "LENGTH(BTRIM(\"Name\")) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_Discount_NotGreaterThanSubtotal",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_DiscountAmount_NonNegative",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_PaymentStatus_Valid",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_Status_Valid",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_Subtotal_NonNegative",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_TotalAmount_NonNegative",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Sales_VoidingMetadata_Consistent",
                table: "Sales");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalePayments_Amount_Positive",
                table: "SalePayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SalePayments_Method_Valid",
                table: "SalePayments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_LineTotal_NonNegative",
                table: "SaleItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_Quantity_Positive",
                table: "SaleItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_UnitCostPrice_NonNegative",
                table: "SaleItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_SaleItems_UnitPrice_NonNegative",
                table: "SaleItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_CostPrice_NonNegative",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_MinimumStockLevel_NonNegative",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_Name_NotEmpty",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_QuantityInStock_NonNegative",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_SellingPrice_NonNegative",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Products_SKU_NotEmpty",
                table: "Products");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_Discount_NotGreaterThanSubtotal",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_DiscountAmount_NonNegative",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_Status_Valid",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_Subtotal_NonNegative",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Orders_TotalAmount_NonNegative",
                table: "Orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItems_LineTotal_NonNegative",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItems_Quantity_Positive",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItems_UnitCostPrice_NonNegative",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderItems_UnitPrice_NonNegative",
                table: "OrderItems");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryTransactions_NewQuantity_NonNegative",
                table: "InventoryTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryTransactions_PreviousQuantity_NonNegative",
                table: "InventoryTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_InventoryTransactions_TransactionType_Valid",
                table: "InventoryTransactions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Categories_Name_NotEmpty",
                table: "Categories");
        }
    }
}
