using System.Text.Json.Serialization;

namespace Barbershop.Models;

public class Customer
{
    public string Id { get; set; } = "";
    /// <summary>Linked login account, or null for walk-in customers registered at the counter.</summary>
    public string? UserId { get; set; }
    public string FullName { get; set; } = "";
    public DateTime DateRegistered { get; set; } = DateTime.Now;
    public AccountStatus Status { get; set; } = AccountStatus.Active;
    public string? HomeBranchId { get; set; }
    public string? PreferredBarberId { get; set; }

    [JsonIgnore]
    public bool IsActive => Status == AccountStatus.Active;
}

public class Branch
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Location { get; set; } = "";
    public BranchStatus Status { get; set; } = BranchStatus.Active;
    public DateTime DateCreated { get; set; } = DateTime.Now;
    public TimeOnly OpeningTime { get; set; } = new(9, 0);
    public TimeOnly ClosingTime { get; set; } = new(20, 0);
    /// <summary>Maximum queue entries per business day; 0 means use the system-wide setting.</summary>
    public int MaxDailyQueue { get; set; }

    [JsonIgnore]
    public bool IsActive => Status == BranchStatus.Active;
}

public class Service
{
    public string Id { get; set; } = "";
    public string Category { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public int DurationMinutes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime DateCreated { get; set; } = DateTime.Now;
}

/// <summary>Links a service to a branch: whether the branch offers it and an optional branch price.</summary>
public class BranchService
{
    public string BranchId { get; set; } = "";
    public string ServiceId { get; set; } = "";
    public bool IsAvailable { get; set; } = true;
    public decimal? PriceOverride { get; set; }
}

public class QueueEntry
{
    public string Id { get; set; } = "";
    public string BranchId { get; set; } = "";
    public string QueueNumber { get; set; } = "";
    public DateTime BusinessDate { get; set; }
    public string CustomerId { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public List<string> ServiceIds { get; set; } = new();
    public string? BarberId { get; set; }
    public QueueStatus Status { get; set; } = QueueStatus.Waiting;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string CreatedByUserId { get; set; } = "";
    public DateTime? AssignedAt { get; set; }
    public DateTime? AcceptedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? CloseReason { get; set; }
    public string? TransactionId { get; set; }
}

public class TransactionItem
{
    public string ServiceId { get; set; } = "";
    public string ServiceName { get; set; } = "";
    public string Category { get; set; } = "";
    /// <summary>The price at the time of billing. Later price changes never touch this value.</summary>
    public decimal Price { get; set; }
}

public class Transaction
{
    public string Id { get; set; } = "";
    public string BranchId { get; set; } = "";
    public string QueueEntryId { get; set; } = "";
    public string QueueNumber { get; set; } = "";
    public string CustomerId { get; set; } = "";
    public string CustomerName { get; set; } = "";
    public string? BarberId { get; set; }
    public string BarberName { get; set; } = "";
    public List<TransactionItem> Items { get; set; } = new();
    public decimal Subtotal { get; set; }
    public DiscountType DiscountType { get; set; } = DiscountType.None;
    public string? DiscountNote { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal Total { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string CreatedByUserId { get; set; } = "";
    public DateTime? PaidAt { get; set; }
    public string? PaymentId { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? ClosedByUserId { get; set; }
    public string? ApprovedByUserId { get; set; }
    public string? CloseReason { get; set; }

    public void Recalculate()
    {
        Subtotal = Items.Sum(i => i.Price);
        DiscountAmount = Math.Min(DiscountAmount, Subtotal);
        Total = Subtotal - DiscountAmount;
    }
}

public class Payment
{
    public string Id { get; set; } = "";
    public string TransactionId { get; set; } = "";
    public string BranchId { get; set; } = "";
    public PaymentMethod Method { get; set; }
    public decimal AmountDue { get; set; }
    public decimal AmountReceived { get; set; }
    public decimal Change { get; set; }
    public string? ReferenceNumber { get; set; }
    public string ReceivedByUserId { get; set; } = "";
    public DateTime PaidAt { get; set; } = DateTime.Now;
    public PaymentStatus Status { get; set; } = PaymentStatus.Paid;
    public DateTime? RefundedAt { get; set; }
}

public class Attendance
{
    public string Id { get; set; } = "";
    public string EmployeeId { get; set; } = "";
    public string? BranchId { get; set; }
    public DateTime Date { get; set; }
    public DateTime ClockIn { get; set; }
    public DateTime? ClockOut { get; set; }

    [JsonIgnore]
    public TimeSpan? Worked => ClockOut.HasValue ? ClockOut.Value - ClockIn : null;
}

public class ActivityLog
{
    public string Id { get; set; } = "";
    public string UserId { get; set; } = "";
    public string Username { get; set; } = "";
    public string Action { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string? BranchId { get; set; }
}

public class AppSettings
{
    public string BusinessName { get; set; } = "Barbershop Management System";
    public string BusinessAddress { get; set; } = "Cebu City, Cebu, Philippines";
    public string BusinessEmail { get; set; } = "";

    public string CurrencySymbol { get; set; } = "₱";
    public string CurrencyCode { get; set; } = "PHP";

    public int MaxDailyQueuePerBranch { get; set; } = 150;
    public bool AutoAssignBarber { get; set; } = true;
    public bool AllowCustomerSelfQueue { get; set; } = true;

    public string ReceiptHeaderNote { get; set; } = "";
    public string ReceiptFooter { get; set; } = "Thank you for visiting!";
    public bool ReceiptShowBarber { get; set; } = true;

    public int MinPasswordLength { get; set; } = 8;
    public int MaxFailedLogins { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 5;

    public decimal SeniorPwdDiscountPercent { get; set; } = 20m;
    public decimal CashierMaxDiscountPercent { get; set; } = 10m;
    public bool AllowManagerPriceOverride { get; set; } = true;

    public CommissionType CommissionType { get; set; } = CommissionType.None;
    public decimal CommissionValue { get; set; }
}
