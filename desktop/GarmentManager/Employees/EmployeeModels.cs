using System;
using System.Collections.Generic;

namespace GarmentManager.Employees
{
    internal sealed class EmployeeProfile
    {
        public long Id { get; set; }
        public string EmployeeCode { get; set; }
        public string FullName { get; set; }
        public string Phone { get; set; }
        public string JobTitle { get; set; }
        public decimal MonthlySalary { get; set; }
        public bool IsActive { get; set; }
    }

    internal sealed class EmployeeBalances
    {
        public decimal SalaryDue { get; set; }
        public decimal SalaryPaid { get; set; }
        public decimal SalaryPending { get; set; }
        public decimal AdvanceOutstanding { get; set; }
        public decimal LoanOutstanding { get; set; }
    }

    internal sealed class EmployeeLedgerEntry
    {
        public string Date { get; set; }
        public string Type { get; set; }
        public decimal Amount { get; set; }
        public string Note { get; set; }
    }

    internal sealed class AttendanceRecord
    {
        public long EmployeeId { get; set; }
        public string EmployeeName { get; set; }
        public string WorkDate { get; set; }
        public string Status { get; set; }
        public string Note { get; set; }
    }

    internal enum EmployeeTransactionType
    {
        SalaryPayment,
        Advance,
        AdvanceRepayment,
        LoanDisbursement,
        LoanRepayment
    }
}
