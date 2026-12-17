using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;

namespace GarmentManager.Billing
{
    internal enum PaymentMethod
    {
        Cash,
        Upi
    }

    internal sealed class SaleLineDraft
    {
        internal string Barcode { get; set; }
        internal int Quantity { get; set; }
        internal decimal FinalUnitPrice { get; set; }
    }

    internal sealed class SaleDraft
    {
        internal string RequestId { get; set; }
        internal PaymentMethod PaymentMethod { get; set; }
        internal decimal? FinalTotal { get; set; }
        internal IList<SaleLineDraft> Lines { get; set; }
    }

    internal sealed class SaleLineRecord
    {
        public long Id { get; set; }
        public string Barcode { get; set; }
        public string ProductName { get; set; }
        public string Size { get; set; }
        public string Colour { get; set; }
        public string Category { get; set; }
        public int Quantity { get; set; }
        public decimal UnitSellingPrice { get; set; }
        public decimal LineTotal { get; set; }
        public decimal? UnitCost { get; set; }
        public decimal? LineProfit { get; set; }
    }

    internal sealed class SaleRecord
    {
        public long Id { get; set; }
        public string BillNumber { get; set; }
        public string RequestId { get; set; }
        public string CashierName { get; set; }
        public PaymentMethod PaymentMethod { get; set; }
        public string PaymentLabel { get; set; }
        public decimal Total { get; set; }
        public decimal? GrossProfit { get; set; }
        public DateTime CreatedUtc { get; set; }
        public IList<SaleLineRecord> Lines { get; set; }
    }

    internal sealed class SaleCartRow : INotifyPropertyChanged
    {
        private string _quantity;
        private string _finalUnitPrice;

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
                OnPropertyChanged("Quantity");
                OnPropertyChanged("LineTotal");
            }
        }

        public string FinalUnitPrice
        {
            get { return _finalUnitPrice; }
            set
            {
                if (_finalUnitPrice == value) return;
                _finalUnitPrice = value;
                OnPropertyChanged("FinalUnitPrice");
                OnPropertyChanged("LineTotal");
            }
        }

        public string LineTotal
        {
            get
            {
                int quantity;
                decimal price;
                if (!Int32.TryParse(Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity) ||
                    !Decimal.TryParse(FinalUnitPrice, NumberStyles.Number, CultureInfo.CurrentCulture, out price))
                    return String.Empty;
                return (quantity * price).ToString("0.00", CultureInfo.CurrentCulture);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        internal void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
