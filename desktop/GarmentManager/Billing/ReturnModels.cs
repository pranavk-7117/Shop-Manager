using System.Collections.Generic;

namespace GarmentManager.Billing
{
    internal enum ReturnType
    {
        Return,
        Exchange
    }

    internal enum ReturnedItemCondition
    {
        Resalable,
        Damaged
    }

    internal sealed class ReturnLineDraft
    {
        internal long OriginalSaleLineId { get; set; }
        internal int Quantity { get; set; }
        internal ReturnedItemCondition Condition { get; set; }
    }

    internal sealed class ExchangeLineDraft
    {
        internal string Barcode { get; set; }
        internal int Quantity { get; set; }
        internal decimal FinalUnitPrice { get; set; }
    }

    internal sealed class ReturnDraft
    {
        internal string RequestId { get; set; }
        internal string OriginalBillNumber { get; set; }
        internal ReturnType Type { get; set; }
        internal PaymentMethod SettlementMethod { get; set; }
        internal string Reason { get; set; }
        internal IList<ReturnLineDraft> Lines { get; set; }
        internal IList<ExchangeLineDraft> ExchangeLines { get; set; }
    }

    internal sealed class ReturnRecord
    {
        public string ReturnNumber { get; set; }
        public string OriginalBillNumber { get; set; }
        public string CashierName { get; set; }
        public ReturnType Type { get; set; }
        public PaymentMethod SettlementMethod { get; set; }
        public decimal Refund { get; set; }
        public decimal Collected { get; set; }
        public decimal Difference { get; set; }
        public string Reason { get; set; }
        public bool IsReversed { get; set; }
    }

    internal sealed class ReturnableLine
    {
        public ReturnableLine() { QuantityToReturn = "0"; ConditionLabel = "Resalable"; }
        public long SaleLineId { get; set; }
        public string Barcode { get; set; }
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public int SoldQuantity { get; set; }
        public int AlreadyReturnedQuantity { get; set; }
        public int RemainingQuantity { get; set; }
        public decimal UnitRefund { get; set; }
        public string QuantityToReturn { get; set; }
        public string ConditionLabel { get; set; }
    }

    internal sealed class ExchangeCartRow : System.ComponentModel.INotifyPropertyChanged
    {
        private string _quantity;
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        public string Barcode { get; set; }
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public string Quantity
        {
            get { return _quantity; }
            set
            {
                if (_quantity == value) return;
                _quantity = value;
                var handler = PropertyChanged;
                if (handler != null) handler(this, new System.ComponentModel.PropertyChangedEventArgs("Quantity"));
            }
        }
        public string FinalUnitPrice { get; set; }
    }
}
