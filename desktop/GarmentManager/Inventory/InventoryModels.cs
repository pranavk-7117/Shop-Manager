using System;
using System.Collections.Generic;

namespace GarmentManager.Inventory
{
    public sealed class InvoiceLine
    {
        public string name { get; set; }
        public string size { get; set; }
        public string colour { get; set; }
        public string quantity { get; set; }
        public string unit_cost { get; set; }
        public string selling_price { get; set; }
    }

    internal sealed class ProductDraft
    {
        internal string Name { get; set; }
        internal string Description { get; set; }
        internal string Category { get; set; }
        internal int LowStockThreshold { get; set; }
    }

    internal sealed class VariantDraft
    {
        internal string Size { get; set; }
        internal string Colour { get; set; }
        internal int InitialQuantity { get; set; }
        internal decimal? CostPrice { get; set; }
        internal decimal SellingPrice { get; set; }
    }

    internal sealed class InventoryItem
    {
        public long ProductId { get; set; }
        public long VariantId { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public string Barcode { get; set; }
        public decimal? CostPrice { get; set; }
        public decimal SellingPrice { get; set; }
        public int Quantity { get; set; }
        public int Received { get; set; }
        public long MovementId { get; set; }
        public string AddedAt { get; set; }
        public string Source { get; set; }
        public int OriginalReceived { get; set; }
        public decimal? OriginalCost { get; set; }
        public bool InHistory { get { return MovementId>0; } }
        public string HistoryLabel { get { return IsArchived ? "Deleted" : "Edit"; } }
        public int LowStockThreshold { get; set; }
        public bool IsArchived { get; set; }
    }

    internal sealed class InventoryPage
    {
        internal IList<InventoryItem> Items { get; set; }
        internal int Page { get; set; }
        internal int PageSize { get; set; }
        internal long TotalItems { get; set; }
    }

    internal sealed class MobileStockCommandResult
    {
        internal bool Applied { get; set; }
        internal string Reason { get; set; }
        internal long? VariantId { get; set; }
    }

    internal sealed class ProductTemplate
    {
        public long Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    internal sealed class StockMovement
    {
        internal string EventId { get; set; }
        internal long VariantId { get; set; }
        internal string MovementType { get; set; }
        internal int QuantityDelta { get; set; }
        internal decimal? UnitCostSnapshot { get; set; }
        internal string Reason { get; set; }
        internal long? ActorUserId { get; set; }
        internal DateTime CreatedUtc { get; set; }
    }
}
