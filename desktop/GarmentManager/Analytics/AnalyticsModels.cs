using System;
using System.Collections.Generic;

namespace GarmentManager.Analytics
{
    internal sealed class BusinessReport
    {
        public DateTime FromDate { get; set; }
        public DateTime ToDate { get; set; }
        public long SaleCount { get; set; }
        public long ReturnCount { get; set; }
        public long ExchangeCount { get; set; }
        public decimal GrossSales { get; set; }
        public decimal NetSales { get; set; }
        public decimal CashNet { get; set; }
        public decimal UpiNet { get; set; }
        public decimal Refunds { get; set; }
        public decimal Expenses { get; set; }
        public decimal? OperatingProfitEstimate { get; set; }
        public decimal? GrossProfit { get; set; }
        public decimal StockValue { get; set; }
        public long VariantsWithUnknownCost { get; set; }
        public IList<ReportProductRow> TopProducts { get; set; }
        public IList<ReportCategoryRow> Categories { get; set; }
        public IList<ReportExpenseRow> ExpenseCategories { get; set; }
        public IList<ReportTrendRow> Trends { get; set; }
        public IList<ReportLowStockRow> LowStock { get; set; }
    }

    internal sealed class ReportProductRow
    {
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public long NetQuantity { get; set; }
        public decimal NetSales { get; set; }
    }

    internal sealed class ReportCategoryRow
    {
        public string Category { get; set; }
        public long Quantity { get; set; }
        public decimal NetSales { get; set; }
    }

    internal sealed class ReportTrendRow
    {
        public string Date { get; set; }
        public decimal NetSales { get; set; }
        public decimal? GrossProfit { get; set; }
    }

    internal sealed class ReportLowStockRow
    {
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public string Barcode { get; set; }
        public int Quantity { get; set; }
        public int Threshold { get; set; }
    }

    internal sealed class ReportExpenseRow
    {
        public string Category { get; set; }
        public long EntryCount { get; set; }
        public decimal Amount { get; set; }
    }
}
