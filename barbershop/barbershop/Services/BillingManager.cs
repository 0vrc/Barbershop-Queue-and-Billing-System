namespace Barbershop.Services;

public class BillingManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;
    private readonly BranchServiceManager _catalog;
    private readonly EmployeeManager _employees;

    public BillingManager(DataManager data, ActivityLogger log, BranchServiceManager catalog, EmployeeManager employees)
    {
        _data = data;
        _log = log;
        _catalog = catalog;
        _employees = employees;
    }

    private AppSettings Settings => _data.Settings;

    public Payment? GetPayment(Transaction transaction) => _data.Payments.FirstOrDefault(p => p.Id == transaction.PaymentId);

    /// <summary>Completed services that do not yet have a pending or paid bill.</summary>
    public IReadOnlyList<QueueEntry> GetBillableEntries(Session session, string branchId)
    {
        AccessControl.RequireBranch(session, Permission.CreateBills, branchId);
        return _data.Queue
            .Where(q => q.BranchId == branchId && q.Status == QueueStatus.Completed && FindOpenBill(q) == null)
            .OrderBy(q => q.CompletedAt)
            .ToList();
    }

    public IReadOnlyList<Transaction> GetPending(Session session, string branchId)
    {
        AccessControl.RequireBranch(session, Permission.ProcessPayments, branchId);
        return _data.Transactions.Where(t => t.BranchId == branchId && t.Status == PaymentStatus.Pending).OrderBy(t => t.CreatedAt).ToList();
    }

    public Transaction CreateBill(Session session, QueueEntry entry)
    {
        AccessControl.RequireBranch(session, Permission.CreateBills, entry.BranchId);
        if (entry.Status == QueueStatus.Paid) throw new BusinessRuleException($"{entry.QueueNumber} has already been paid.");
        if (entry.Status != QueueStatus.Completed) throw new BusinessRuleException($"Only completed services can be billed ({entry.QueueNumber} is {entry.Status.Label()}).");
        var existing = FindOpenBill(entry);
        if (existing != null) throw new BusinessRuleException($"{entry.QueueNumber} already has a bill: {existing.Id} ({existing.Status}).");

        var items = entry.ServiceIds.Select(id =>
        {
            var service = _catalog.Find(id) ?? throw new BusinessRuleException($"Service {id} no longer exists.");
            return new TransactionItem
            {
                ServiceId = service.Id,
                ServiceName = service.Name,
                Category = service.Category,
                Price = _catalog.PriceAt(entry.BranchId, service)
            };
        }).ToList();

        var transaction = new Transaction
        {
            Id = DataManager.NextId(_data.Transactions.Select(t => t.Id), "TXN-", 5),
            BranchId = entry.BranchId,
            QueueEntryId = entry.Id,
            QueueNumber = entry.QueueNumber,
            CustomerId = entry.CustomerId,
            CustomerName = entry.CustomerName,
            BarberId = entry.BarberId,
            BarberName = _employees.NameOf(entry.BarberId),
            Items = items,
            Status = PaymentStatus.Pending,
            CreatedAt = DateTime.Now,
            CreatedByUserId = session.User.Id
        };
        transaction.Recalculate();
        _data.Transactions.Add(transaction);
        entry.TransactionId = transaction.Id;
        _log.Log(session.User, "Bill Created", $"{transaction.Id} for {entry.QueueNumber} {entry.CustomerName}: {transaction.Total:N2}.", entry.BranchId);
        _data.Save();
        return transaction;
    }

    public decimal CalculateDiscount(Transaction transaction, DiscountType type, decimal value) => type switch
    {
        DiscountType.None => 0m,
        DiscountType.SeniorCitizen or DiscountType.PWD => Round(transaction.Subtotal * Settings.SeniorPwdDiscountPercent / 100m),
        DiscountType.Percentage => Round(transaction.Subtotal * value / 100m),
        DiscountType.FixedAmount => Round(value),
        _ => 0m
    };

    /// <summary>True when a cashier needs a manager's approval for this discount.</summary>
    public bool NeedsApproval(Session session, Transaction transaction, DiscountType type, decimal value)
    {
        if (session.Role != UserRole.Cashier || type is DiscountType.None or DiscountType.SeniorCitizen or DiscountType.PWD) return false;
        if (transaction.Subtotal == 0) return false;
        return CalculateDiscount(transaction, type, value) / transaction.Subtotal * 100m > Settings.CashierMaxDiscountPercent;
    }

    public void ApplyDiscount(Session session, Transaction transaction, DiscountType type, decimal value, string? note, User? approver)
    {
        AccessControl.RequireBranch(session, Permission.ProcessPayments, transaction.BranchId);
        if (transaction.Status != PaymentStatus.Pending) throw new BusinessRuleException("Discounts can only be applied to unpaid bills.");
        if (type == DiscountType.Percentage && value is <= 0 or > 100) throw new BusinessRuleException("Percentage must be between 0 and 100.");
        if (type == DiscountType.FixedAmount && value <= 0) throw new BusinessRuleException("Discount amount must be greater than zero.");
        if (type is DiscountType.SeniorCitizen or DiscountType.PWD && string.IsNullOrWhiteSpace(note))
            throw new BusinessRuleException("Enter the Senior Citizen / PWD ID number.");

        var amount = CalculateDiscount(transaction, type, value);
        if (amount > transaction.Subtotal) throw new BusinessRuleException("The discount cannot be larger than the subtotal.");
        if (NeedsApproval(session, transaction, type, value))
        {
            if (approver == null) throw new UnauthorizedAccessException($"Discounts above {Settings.CashierMaxDiscountPercent}% need a manager's approval.");
            EnsureApprover(approver, transaction.BranchId);
        }

        transaction.DiscountType = type;
        transaction.DiscountAmount = amount;
        transaction.DiscountNote = type == DiscountType.None ? null : note?.Trim();
        transaction.ApprovedByUserId = approver?.Id;
        transaction.Recalculate();
        _log.Log(session.User, "Discount Applied", $"{transaction.Id}: {type.Label()} discount {amount:N2}{(approver != null ? $" approved by {approver.Username}" : "")}.", transaction.BranchId);
        _data.Save();
    }

    /// <summary>
    /// Records a payment. Cash must cover the total. GCash, Maya and other electronic payments are NOT verified by
    /// this program: the cashier records the reference number and must confirm they checked the payment themselves.
    /// </summary>
    public Payment ProcessPayment(Session session, Transaction transaction, PaymentMethod method, decimal amountReceived,
        string? referenceNumber, bool electronicPaymentConfirmed)
    {
        AccessControl.RequireBranch(session, Permission.ProcessPayments, transaction.BranchId);
        if (transaction.Status == PaymentStatus.Paid) throw new BusinessRuleException($"{transaction.Id} has already been paid.");
        if (transaction.Status != PaymentStatus.Pending) throw new BusinessRuleException($"{transaction.Id} is {transaction.Status} and cannot be paid.");
        var entry = _data.Queue.FirstOrDefault(q => q.Id == transaction.QueueEntryId);
        if (entry?.Status == QueueStatus.Paid) throw new BusinessRuleException($"{entry.QueueNumber} has already been paid.");

        decimal change = 0m;
        if (method == PaymentMethod.Cash)
        {
            if (amountReceived < transaction.Total)
                throw new BusinessRuleException($"Insufficient payment: amount due is {transaction.Total:N2} but only {amountReceived:N2} was received.");
            if (amountReceived > 1_000_000m) throw new BusinessRuleException("Amount received is unrealistically large.");
            change = amountReceived - transaction.Total;
            referenceNumber = null;
        }
        else
        {
            Validation.Ensure(Validation.CheckReference(referenceNumber ?? ""));
            if (!electronicPaymentConfirmed)
                throw new BusinessRuleException("Confirm that you have verified the electronic payment before marking it paid.");
            amountReceived = transaction.Total;
        }

        var payment = new Payment
        {
            Id = DataManager.NextId(_data.Payments.Select(p => p.Id), "PAY-", 5),
            TransactionId = transaction.Id,
            BranchId = transaction.BranchId,
            Method = method,
            AmountDue = transaction.Total,
            AmountReceived = amountReceived,
            Change = change,
            ReferenceNumber = referenceNumber?.Trim(),
            ReceivedByUserId = session.User.Id,
            PaidAt = DateTime.Now,
            Status = PaymentStatus.Paid
        };
        _data.Payments.Add(payment);
        transaction.Status = PaymentStatus.Paid;
        transaction.PaidAt = payment.PaidAt;
        transaction.PaymentId = payment.Id;
        if (entry != null) entry.Status = QueueStatus.Paid;

        _log.Log(session.User, "Payment", $"{transaction.Id} paid by {method}: {transaction.Total:N2} (received {amountReceived:N2}, change {change:N2}).", transaction.BranchId);
        _data.Save();
        return payment;
    }

    /// <summary>Voids an unpaid bill. The service goes back to the billing list so it can be billed again correctly.</summary>
    public void VoidBill(Session session, Transaction transaction, string reason)
    {
        AccessControl.RequireBranch(session, Permission.VoidTransactions, transaction.BranchId);
        if (transaction.Status != PaymentStatus.Pending)
            throw new BusinessRuleException("Only unpaid bills can be voided. Paid transactions must be refunded.");
        Validation.Ensure(Validation.CheckText(reason, 120, "Reason"));

        transaction.Status = PaymentStatus.Voided;
        transaction.ClosedAt = DateTime.Now;
        transaction.ClosedByUserId = session.User.Id;
        transaction.CloseReason = reason.Trim();
        var entry = _data.Queue.FirstOrDefault(q => q.Id == transaction.QueueEntryId);
        if (entry != null && entry.TransactionId == transaction.Id) entry.TransactionId = null;

        _log.Log(session.User, "Void", $"{transaction.Id} voided: {reason.Trim()}.", transaction.BranchId);
        _data.Save();
    }

    /// <summary>Refunds a paid transaction. Requires the owner or the branch manager (directly or as approver).</summary>
    public void Refund(Session session, Transaction transaction, string reason, User? approver)
    {
        AccessControl.RequireBranch(session, Permission.VoidTransactions, transaction.BranchId);
        if (transaction.Status != PaymentStatus.Paid) throw new BusinessRuleException("Only paid transactions can be refunded.");
        Validation.Ensure(Validation.CheckText(reason, 120, "Reason"));

        if (AccessControl.Has(session, Permission.ApproveRefunds)) approver ??= session.User;
        if (approver == null) throw new UnauthorizedAccessException("Refunds need approval from the owner or the branch manager.");
        EnsureApprover(approver, transaction.BranchId);

        var now = DateTime.Now;
        transaction.Status = PaymentStatus.Refunded;
        transaction.ClosedAt = now;
        transaction.ClosedByUserId = session.User.Id;
        transaction.ApprovedByUserId = approver.Id;
        transaction.CloseReason = reason.Trim();
        var payment = GetPayment(transaction);
        if (payment != null)
        {
            payment.Status = PaymentStatus.Refunded;
            payment.RefundedAt = now;
        }

        _log.Log(session.User, "Refund", $"{transaction.Id} refunded {transaction.Total:N2} (approved by {approver.Username}): {reason.Trim()}.", transaction.BranchId);
        _data.Save();
    }

    /// <summary>Transactions the session may see: all (owner), own branch (staff), or own (customer).</summary>
    public IReadOnlyList<Transaction> GetTransactions(Session session, string? branchId = null)
    {
        IEnumerable<Transaction> query = _data.Transactions;
        if (session.Role == UserRole.Customer)
            query = query.Where(t => t.CustomerId == session.Customer?.Id);
        else if (session.IsOwner)
        {
            AccessControl.Require(session, Permission.ViewTransactions);
            if (branchId != null) query = query.Where(t => t.BranchId == branchId);
        }
        else
        {
            AccessControl.RequireBranch(session, Permission.ViewTransactions, branchId ?? session.BranchId);
            query = query.Where(t => t.BranchId == session.BranchId);
        }
        return query.OrderByDescending(t => t.CreatedAt).ToList();
    }

    public Transaction? Find(Session session, string transactionId)
    {
        var id = transactionId.Trim().ToUpperInvariant();
        if (int.TryParse(id, out int n)) id = $"TXN-{n:00000}";
        else if (id.StartsWith("TXN") && !id.StartsWith("TXN-") && int.TryParse(id[3..], out n)) id = $"TXN-{n:00000}";
        return GetTransactions(session).FirstOrDefault(t => t.Id == id);
    }

    private Transaction? FindOpenBill(QueueEntry entry) =>
        _data.Transactions.FirstOrDefault(t => t.QueueEntryId == entry.Id && t.Status is PaymentStatus.Pending or PaymentStatus.Paid);

    private void EnsureApprover(User approver, string branchId)
    {
        if (!approver.IsActive) throw new UnauthorizedAccessException("The approver's account is inactive.");
        if (approver.Role == UserRole.BusinessOwner) return;
        var employee = _data.Employees.FirstOrDefault(e => e.UserId == approver.Id);
        if (approver.Role == UserRole.BranchManager && employee?.BranchId == branchId) return;
        throw new UnauthorizedAccessException("Only the owner or this branch's manager can approve.");
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
