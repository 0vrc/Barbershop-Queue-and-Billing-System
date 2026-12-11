namespace Barbershop.Services;

/// <summary>Report filters. From and To are inclusive calendar dates.</summary>
public record ReportFilter(DateTime From, DateTime To)
{
    public string? BranchId { get; init; }
    public string? BarberId { get; init; }
    public string? ServiceId { get; init; }
    public PaymentMethod? Method { get; init; }

    public ReportFilter ForRange(DateTime from, DateTime to) => this with { From = from.Date, To = to.Date };

    public static ReportFilter LastDays(int days) => new(DateTime.Today.AddDays(1 - days), DateTime.Today);
}

/// <summary>One confirmed paid transaction counted as revenue (Amount respects a service filter).</summary>
public record RevenueRecord(Transaction Transaction, Payment? Payment, DateTime PaidAt, decimal Amount);

public record GroupTotal(string Label, decimal Amount, int Count);

public record DailySummary(
    DateTime Date, decimal TotalSales, int Transactions, int CustomersServed, decimal AverageTransaction,
    Dictionary<PaymentMethod, decimal> ByMethod, int RefundCount, decimal RefundAmount, int VoidCount, decimal[] Hourly);

public record BarberPerformance(
    Barber Barber, int CustomersServed, int ServicesCompleted, decimal Revenue, double AverageMinutes,
    decimal EstimatedCommission, int PendingInQueue);

public record BusinessOverview(int Branches, int ActiveBranches, int ActiveEmployees, int CustomersToday, decimal RevenueToday, int WaitingNow);

/// <summary>
/// All revenue figures come from confirmed paid transactions using the prices recorded on each transaction.
/// Pending bills, voided bills and refunded transactions are never counted as revenue.
/// </summary>
public class ReportManager
{
    private readonly DataManager _data;
    public ReportManager(DataManager data) => _data = data;

    /// <summary>Restricts a filter to what the session may see: everything (owner), own branch (manager), own work (barber).</summary>
    public ReportFilter ApplyScope(Session session, ReportFilter filter)
    {
        if (session.IsOwner)
        {
            AccessControl.Require(session, Permission.ViewAllReports);
            return filter;
        }
        if (session.Role == UserRole.BranchManager)
        {
            AccessControl.RequireBranch(session, Permission.ViewBranchReports, session.BranchId);
            return filter with { BranchId = session.BranchId };
        }
        if (session.Role == UserRole.Barber && session.Employee != null)
        {
            AccessControl.Require(session, Permission.ViewOwnPerformance);
            return filter with { BranchId = session.BranchId, BarberId = session.Employee.Id };
        }
        throw new UnauthorizedAccessException("Your role cannot view revenue reports.");
    }

    public IReadOnlyList<RevenueRecord> GetRevenue(Session session, ReportFilter filter)
    {
        filter = ApplyScope(session, filter);
        var from = filter.From.Date;
        var toExclusive = filter.To.Date.AddDays(1);
        var payments = _data.Payments.ToDictionary(p => p.Id);

        var records = new List<RevenueRecord>();
        foreach (var t in _data.Transactions)
        {
            if (t.Status != PaymentStatus.Paid || t.PaidAt is not { } paidAt || paidAt < from || paidAt >= toExclusive) continue;
            if (filter.BranchId != null && t.BranchId != filter.BranchId) continue;
            if (filter.BarberId != null && t.BarberId != filter.BarberId) continue;
            Payment? payment = t.PaymentId != null && payments.TryGetValue(t.PaymentId, out var p) ? p : null;
            if (filter.Method != null && payment?.Method != filter.Method) continue;

            decimal amount = t.Total;
            if (filter.ServiceId != null)
            {
                var serviceGross = t.Items.Where(i => i.ServiceId == filter.ServiceId).Sum(i => i.Price);
                if (serviceGross == 0) continue;
                // Share the discount proportionally so service revenue never exceeds what was collected.
                amount = t.Subtotal == 0 ? 0 : Math.Round(t.Total * serviceGross / t.Subtotal, 2);
            }
            records.Add(new RevenueRecord(t, payment, paidAt, amount));
        }
        return records;
    }

    public DailySummary GetDailySummary(Session session, DateTime day, ReportFilter baseFilter)
    {
        var filter = ApplyScope(session, baseFilter.ForRange(day, day));
        var records = GetRevenue(session, filter);
        var hourly = new decimal[24];
        foreach (var r in records) hourly[r.PaidAt.Hour] += r.Amount;

        var byMethod = Enum.GetValues<PaymentMethod>().ToDictionary(m => m, m => records.Where(r => r.Payment?.Method == m).Sum(r => r.Amount));
        var closed = ScopedTransactions(filter).Where(t => t.ClosedAt?.Date == day.Date).ToList();
        var refunds = closed.Where(t => t.Status == PaymentStatus.Refunded).ToList();
        decimal total = records.Sum(r => r.Amount);

        return new DailySummary(day.Date, total, records.Count, records.Select(r => r.Transaction.CustomerId).Distinct().Count(),
            records.Count == 0 ? 0 : Math.Round(total / records.Count, 2), byMethod,
            refunds.Count, refunds.Sum(t => t.Total), closed.Count(t => t.Status == PaymentStatus.Voided), hourly);
    }

    public IReadOnlyList<(DateTime Day, decimal Amount)> RevenueByDay(Session session, ReportFilter filter)
    {
        var records = GetRevenue(session, filter);
        var totals = records.GroupBy(r => r.PaidAt.Date).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
        var days = new List<(DateTime, decimal)>();
        for (var d = filter.From.Date; d <= filter.To.Date; d = d.AddDays(1))
            days.Add((d, totals.GetValueOrDefault(d)));
        return days;
    }

    public decimal[] RevenueByMonth(Session session, int year, ReportFilter baseFilter)
    {
        var months = new decimal[12];
        foreach (var r in GetRevenue(session, baseFilter.ForRange(new DateTime(year, 1, 1), new DateTime(year, 12, 31))))
            months[r.PaidAt.Month - 1] += r.Amount;
        return months;
    }

    public IReadOnlyList<GroupTotal> RevenueByBranch(Session session, ReportFilter filter)
    {
        var records = GetRevenue(session, filter);
        var branches = session.IsOwner ? _data.Branches : _data.Branches.Where(b => b.Id == session.BranchId).ToList();
        return branches
            .Select(b => new GroupTotal(b.Name, records.Where(r => r.Transaction.BranchId == b.Id).Sum(r => r.Amount), records.Count(r => r.Transaction.BranchId == b.Id)))
            .OrderByDescending(g => g.Amount)
            .ToList();
    }

    public IReadOnlyList<GroupTotal> RevenueByBarber(Session session, ReportFilter filter)
    {
        return GetRevenue(session, filter)
            .GroupBy(r => r.Transaction.BarberId ?? "")
            .Select(g => new GroupTotal(g.First().Transaction.BarberName, g.Sum(r => r.Amount), g.Count()))
            .OrderByDescending(g => g.Amount)
            .ToList();
    }

    /// <summary>How many times each service was paid for, with its recorded (historical) gross price.</summary>
    public IReadOnlyList<GroupTotal> ServicePopularity(Session session, ReportFilter filter, bool byCategory = false)
    {
        return GetRevenue(session, filter)
            .SelectMany(r => r.Transaction.Items)
            .Where(i => filter.ServiceId == null || i.ServiceId == filter.ServiceId)
            .GroupBy(i => byCategory ? i.Category : $"{i.ServiceName} ({ShortCategory(i.Category)})")
            .Select(g => new GroupTotal(g.Key, g.Sum(i => i.Price), g.Count()))
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Amount)
            .ToList();
    }

    public IReadOnlyList<GroupTotal> PaymentMethodSummary(Session session, ReportFilter filter)
    {
        var records = GetRevenue(session, filter);
        return Enum.GetValues<PaymentMethod>()
            .Select(m => new GroupTotal(m.Label(), records.Where(r => r.Payment?.Method == m).Sum(r => r.Amount), records.Count(r => r.Payment?.Method == m)))
            .ToList();
    }

    public (int Count, decimal Amount, int Voided) RefundsAndVoids(Session session, ReportFilter filter)
    {
        filter = ApplyScope(session, filter);
        var closed = ScopedTransactions(filter).Where(t => t.ClosedAt?.Date >= filter.From.Date && t.ClosedAt?.Date <= filter.To.Date).ToList();
        var refunds = closed.Where(t => t.Status == PaymentStatus.Refunded).ToList();
        return (refunds.Count, refunds.Sum(t => t.Total), closed.Count(t => t.Status == PaymentStatus.Voided));
    }

    public BarberPerformance GetBarberPerformance(Session session, Barber barber, DateTime from, DateTime to)
    {
        bool isSelf = session.Employee?.Id == barber.Id;
        if (!isSelf)
        {
            if (!session.IsOwner) AccessControl.RequireBranch(session, Permission.ViewBranchReports, barber.BranchId);
            else AccessControl.Require(session, Permission.ViewAllReports);
        }

        var start = from.Date;
        var end = to.Date.AddDays(1);
        var done = _data.Queue.Where(q => q.BarberId == barber.Id && q.CompletedAt >= start && q.CompletedAt < end
                                          && q.Status is QueueStatus.Completed or QueueStatus.Paid).ToList();
        var durations = done.Where(q => q.StartedAt.HasValue).Select(q => (q.CompletedAt!.Value - q.StartedAt!.Value).TotalMinutes).ToList();
        var paid = _data.Transactions.Where(t => t.BarberId == barber.Id && t.Status == PaymentStatus.Paid && t.PaidAt >= start && t.PaidAt < end).ToList();
        decimal revenue = paid.Sum(t => t.Total);

        decimal commission = _data.Settings.CommissionType switch
        {
            CommissionType.Percentage => Math.Round(revenue * _data.Settings.CommissionValue / 100m, 2),
            CommissionType.FixedPerService => paid.Sum(t => t.Items.Count) * _data.Settings.CommissionValue,
            _ => 0m
        };
        int pending = _data.Queue.Count(q => q.BarberId == barber.Id && q.Status.IsWaitingForService());

        return new BarberPerformance(barber, done.Select(q => q.CustomerId).Distinct().Count(), done.Sum(q => q.ServiceIds.Count),
            revenue, durations.Count == 0 ? 0 : durations.Average(), commission, pending);
    }

    public BusinessOverview GetOverview(Session session)
    {
        AccessControl.Require(session, Permission.ViewAllReports);
        var today = DateTime.Today;
        var activeUsers = _data.Users.Where(u => u.IsActive).Select(u => u.Id).ToHashSet();
        return new BusinessOverview(
            _data.Branches.Count,
            _data.Branches.Count(b => b.IsActive),
            _data.Employees.Count(e => activeUsers.Contains(e.UserId)),
            _data.Queue.Where(q => q.BusinessDate == today && q.Status != QueueStatus.Cancelled).Select(q => q.CustomerId).Distinct().Count(),
            _data.Transactions.Where(t => t.Status == PaymentStatus.Paid && t.PaidAt?.Date == today).Sum(t => t.Total),
            _data.Queue.Count(q => q.Status.IsWaitingForService()));
    }

    public static string ShortCategory(string category) => category switch
    {
        "Men's Haircuts" => "Men",
        "Women's Haircuts" => "Women",
        "Shaving & Grooming" => "Grooming",
        "Hair Treatments" => "Treatment",
        _ => category
    };

    private IEnumerable<Transaction> ScopedTransactions(ReportFilter filter) =>
        _data.Transactions.Where(t => (filter.BranchId == null || t.BranchId == filter.BranchId)
                                      && (filter.BarberId == null || t.BarberId == filter.BarberId));
}
