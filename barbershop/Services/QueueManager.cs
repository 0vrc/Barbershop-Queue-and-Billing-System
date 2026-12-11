namespace Barbershop.Services;

/// <summary>Each branch has its own queue. Queue numbers restart at Q001 every business day.</summary>
public class QueueManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;
    private readonly BranchServiceManager _catalog;
    private readonly EmployeeManager _employees;

    public QueueManager(DataManager data, ActivityLogger log, BranchServiceManager catalog, EmployeeManager employees)
    {
        _data = data;
        _log = log;
        _catalog = catalog;
        _employees = employees;
    }

    public QueueEntry? Find(string? entryId) => _data.Queue.FirstOrDefault(q => q.Id == entryId);

    public QueueEntry AddToQueue(Session session, string branchId, string customerId, IReadOnlyCollection<string> serviceIds,
        string? barberId = null, bool autoAssign = false)
    {
        if (session.Role == UserRole.Customer)
        {
            AccessControl.Require(session, Permission.JoinQueue);
            if (session.Customer?.Id != customerId) throw new UnauthorizedAccessException("Customers can only queue themselves.");
            if (!_data.Settings.AllowCustomerSelfQueue) throw new BusinessRuleException("Online queueing is currently disabled. Please queue at the counter.");
        }
        else
        {
            AccessControl.RequireBranch(session, Permission.ManageQueue, branchId);
        }

        var branch = _data.Branches.FirstOrDefault(b => b.Id == branchId) ?? throw new BusinessRuleException("Branch not found.");
        if (!branch.IsActive) throw new BusinessRuleException($"{branch.Name} is currently not accepting customers.");
        var customer = _data.Customers.FirstOrDefault(c => c.Id == customerId) ?? throw new BusinessRuleException("Customer not found.");
        if (!customer.IsActive) throw new BusinessRuleException("This customer account is inactive.");

        ValidateServices(branchId, serviceIds);

        var openEntry = _data.Queue.FirstOrDefault(q => q.CustomerId == customerId && q.Status.IsOpen());
        if (openEntry != null)
        {
            var where = _data.Branches.FirstOrDefault(b => b.Id == openEntry.BranchId)?.Name ?? openEntry.BranchId;
            throw new BusinessRuleException($"{customer.FullName} is already in the queue ({openEntry.QueueNumber} at {where}).");
        }

        var today = DateTime.Today;
        int limit = branch.MaxDailyQueue > 0 ? branch.MaxDailyQueue : _data.Settings.MaxDailyQueuePerBranch;
        if (_data.Queue.Count(q => q.BranchId == branchId && q.BusinessDate == today) >= limit)
            throw new BusinessRuleException($"{branch.Name} has reached its daily queue limit of {limit}.");

        // Check the barber before anything is added, so a failed request leaves no half-created entry.
        Barber? barber = barberId != null ? CheckAssignable(barberId, branchId) : autoAssign ? PickAutoBarber(branchId) : null;

        var entry = new QueueEntry
        {
            Id = DataManager.NextId(_data.Queue.Select(q => q.Id), "QE-", 6),
            BranchId = branchId,
            QueueNumber = NextQueueNumber(branchId, today),
            BusinessDate = today,
            CustomerId = customer.Id,
            CustomerName = customer.FullName,
            ServiceIds = serviceIds.Distinct().ToList(),
            Status = QueueStatus.Waiting,
            SortOrder = _data.Queue.Where(q => q.BranchId == branchId).Select(q => q.SortOrder).DefaultIfEmpty(0).Max() + 1,
            CreatedAt = DateTime.Now,
            CreatedByUserId = session.User.Id
        };
        _data.Queue.Add(entry);
        _log.Log(session.User, "Queue Added", $"{entry.QueueNumber} {customer.FullName} joined the queue ({entry.ServiceIds.Count} service(s)).", branchId);

        if (barber != null) Assign(session, entry, barber.Id);

        _data.Save();
        return entry;
    }

    public string NextQueueNumber(string branchId, DateTime businessDate)
    {
        int max = _data.Queue
            .Where(q => q.BranchId == branchId && q.BusinessDate == businessDate.Date)
            .Select(q => int.TryParse(q.QueueNumber.TrimStart('Q'), out int n) ? n : 0)
            .DefaultIfEmpty(0)
            .Max();
        return $"Q{max + 1:000}";
    }

    /// <summary>Entries still in line, in the chair, or done but not yet paid.</summary>
    public IReadOnlyList<QueueEntry> GetCurrentQueue(Session session, string branchId)
    {
        RequireCanView(session, branchId);
        return _data.Queue
            .Where(q => q.BranchId == branchId && (q.Status.IsOpen() || q.Status == QueueStatus.Completed))
            .OrderBy(q => q.Status == QueueStatus.Completed ? 2 : q.Status == QueueStatus.InService ? 0 : 1)
            .ThenBy(q => q.SortOrder)
            .ToList();
    }

    public IReadOnlyList<QueueEntry> GetEntries(Session session, string branchId, Func<QueueEntry, bool> filter)
    {
        RequireCanView(session, branchId);
        return _data.Queue.Where(q => q.BranchId == branchId).Where(filter).OrderByDescending(q => q.CreatedAt).ToList();
    }

    /// <summary>Customers still waiting for service, in line order.</summary>
    public List<QueueEntry> GetWaitingLine(string branchId) =>
        _data.Queue.Where(q => q.BranchId == branchId && q.Status.IsWaitingForService()).OrderBy(q => q.SortOrder).ToList();

    public QueueEntry? FindByNumber(Session session, string branchId, string queueNumber, DateTime businessDate)
    {
        RequireCanView(session, branchId);
        var normalized = queueNumber.Trim().ToUpperInvariant();
        if (!normalized.StartsWith('Q')) normalized = "Q" + normalized;
        if (int.TryParse(normalized[1..], out int n)) normalized = $"Q{n:000}";
        return _data.Queue.FirstOrDefault(q => q.BranchId == branchId && q.BusinessDate == businessDate.Date && q.QueueNumber == normalized);
    }

    public IReadOnlyList<QueueEntry> GetBarberEntries(string barberId, params QueueStatus[] statuses) =>
        _data.Queue.Where(q => q.BarberId == barberId && statuses.Contains(q.Status)).OrderBy(q => q.SortOrder).ToList();

    public QueueEntry? GetOpenEntryForCustomer(string customerId) =>
        _data.Queue.FirstOrDefault(q => q.CustomerId == customerId && q.Status.IsOpen());

    public int TotalDuration(QueueEntry entry) =>
        entry.ServiceIds.Select(id => _catalog.Find(id)?.DurationMinutes ?? 0).Sum();

    public decimal EstimatedTotal(QueueEntry entry) =>
        entry.ServiceIds.Select(id => _catalog.Find(id)).Where(s => s != null).Sum(s => _catalog.PriceAt(entry.BranchId, s!));

    public string ServiceNames(QueueEntry entry) =>
        string.Join(", ", entry.ServiceIds.Select(id => _catalog.Find(id)?.Name ?? id));

    /// <summary>1-based place in line among customers not yet in service, or null.</summary>
    public int? GetPosition(QueueEntry entry)
    {
        if (!entry.Status.IsWaitingForService()) return null;
        var line = GetWaitingLine(entry.BranchId);
        int index = line.FindIndex(q => q.Id == entry.Id);
        return index < 0 ? null : index + 1;
    }

    /// <summary>
    /// Estimated minutes until service starts: the work ahead (in-service remainder plus waiting customers ahead),
    /// either for the assigned barber alone, or shared between barbers on duty.
    /// </summary>
    public int EstimateWaitMinutes(QueueEntry entry)
    {
        if (!entry.Status.IsWaitingForService()) return 0;
        var now = DateTime.Now;
        var line = GetWaitingLine(entry.BranchId);
        var ahead = line.TakeWhile(q => q.Id != entry.Id);
        var inService = _data.Queue.Where(q => q.BranchId == entry.BranchId && q.Status == QueueStatus.InService);

        if (entry.BarberId != null)
        {
            ahead = ahead.Where(q => q.BarberId == entry.BarberId);
            inService = inService.Where(q => q.BarberId == entry.BarberId);
        }

        double minutes = ahead.Sum(TotalDuration);
        minutes += inService.Sum(q => Math.Max(0, TotalDuration(q) - (now - (q.StartedAt ?? now)).TotalMinutes));

        if (entry.BarberId == null)
        {
            int onDuty = _data.Employees.OfType<Barber>().Count(b => b.BranchId == entry.BranchId &&
                b.Availability is BarberAvailability.Available or BarberAvailability.Busy && _employees.IsActive(b));
            minutes /= Math.Max(1, onDuty);
        }
        return (int)Math.Ceiling(minutes);
    }

    public Barber? PickAutoBarber(string branchId) =>
        _employees.GetAssignableBarbers(branchId)
            .OrderBy(b => _data.Queue.Count(q => q.BarberId == b.Id && q.Status.IsWaitingForService()))
            .ThenBy(b => b.Id)
            .FirstOrDefault();

    public void AssignBarber(Session session, QueueEntry entry, string barberId)
    {
        AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
        Assign(session, entry, barberId);
        _data.Save();
    }

    public Barber AutoAssign(Session session, QueueEntry entry)
    {
        AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
        var barber = PickAutoBarber(entry.BranchId) ?? throw new BusinessRuleException("No barbers are available right now.");
        Assign(session, entry, barber.Id);
        _data.Save();
        return barber;
    }

    public void Accept(Session session, QueueEntry entry)
    {
        var barber = RequireAssignedBarber(session, entry);
        if (entry.Status != QueueStatus.Assigned) throw new BusinessRuleException($"Only assigned customers can be accepted (status: {entry.Status.Label()}).");
        entry.Status = QueueStatus.Accepted;
        entry.AcceptedAt = DateTime.Now;
        _log.Log(session.User, "Queue Accepted", $"{entry.QueueNumber} {entry.CustomerName} accepted by {_employees.NameOf(barber.Id)}.", entry.BranchId);
        _data.Save();
    }

    public void StartService(Session session, QueueEntry entry)
    {
        var barber = RequireAssignedBarber(session, entry);
        if (entry.Status != QueueStatus.Accepted) throw new BusinessRuleException("Accept the customer before starting the service.");
        if (_employees.HasServiceInProgress(barber)) throw new BusinessRuleException("You already have a service in progress. Complete it first.");
        if (barber.Availability is BarberAvailability.OffDuty or BarberAvailability.OnBreak)
            throw new BusinessRuleException($"You are {barber.Availability.Label()}. Set yourself to Available first.");

        entry.Status = QueueStatus.InService;
        entry.StartedAt = DateTime.Now;
        barber.Availability = BarberAvailability.Busy;
        _log.Log(session.User, "Service Started", $"{entry.QueueNumber} {entry.CustomerName}: {ServiceNames(entry)}.", entry.BranchId);
        _data.Save();
    }

    public void CompleteService(Session session, QueueEntry entry)
    {
        var barber = RequireAssignedBarber(session, entry);
        if (entry.Status != QueueStatus.InService) throw new BusinessRuleException("Only a service in progress can be completed.");
        entry.Status = QueueStatus.Completed;
        entry.CompletedAt = DateTime.Now;
        barber.Availability = BarberAvailability.Available;
        _log.Log(session.User, "Service Completed", $"{entry.QueueNumber} {entry.CustomerName} completed and ready for billing.", entry.BranchId);
        _data.Save();
    }

    /// <summary>Moves a waiting customer to a new place (1-based) in the line.</summary>
    public void MoveTo(Session session, QueueEntry entry, int newPosition)
    {
        AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
        if (!entry.Status.IsWaitingForService()) throw new BusinessRuleException("Only customers still waiting can be moved.");
        var line = GetWaitingLine(entry.BranchId).ToList();
        if (newPosition < 1 || newPosition > line.Count) throw new BusinessRuleException($"Position must be between 1 and {line.Count}.");

        var orders = line.Select(q => q.SortOrder).ToList();
        line.Remove(entry);
        line.Insert(newPosition - 1, entry);
        for (int i = 0; i < line.Count; i++) line[i].SortOrder = orders[i];
        _log.Log(session.User, "Queue Reordered", $"{entry.QueueNumber} {entry.CustomerName} moved to position {newPosition}.", entry.BranchId);
        _data.Save();
    }

    public void UpdateServices(Session session, QueueEntry entry, IReadOnlyCollection<string> serviceIds)
    {
        AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
        if (!entry.Status.IsWaitingForService()) throw new BusinessRuleException("Services can only be changed before the service starts.");
        ValidateServices(entry.BranchId, serviceIds);
        entry.ServiceIds = serviceIds.Distinct().ToList();
        _log.Log(session.User, "Queue Updated", $"{entry.QueueNumber} services changed to: {ServiceNames(entry)}.", entry.BranchId);
        _data.Save();
    }

    public void Skip(Session session, QueueEntry entry, string reason)
    {
        AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
        if (!entry.Status.IsWaitingForService()) throw new BusinessRuleException("Only customers still waiting can be skipped.");
        Close(entry, QueueStatus.Skipped, reason);
        _log.Log(session.User, "Queue Skipped", $"{entry.QueueNumber} {entry.CustomerName} skipped: {reason}.", entry.BranchId);
        _data.Save();
    }

    public void Cancel(Session session, QueueEntry entry, string reason)
    {
        if (session.Role == UserRole.Customer)
        {
            if (session.Customer?.Id != entry.CustomerId) throw new UnauthorizedAccessException("You can only cancel your own queue entry.");
            if (entry.Status is not (QueueStatus.Waiting or QueueStatus.Assigned))
                throw new BusinessRuleException("Your barber has already accepted you. Please talk to the receptionist to cancel.");
        }
        else
        {
            AccessControl.RequireBranch(session, Permission.ManageQueue, entry.BranchId);
            if (!entry.Status.IsWaitingForService()) throw new BusinessRuleException("Only customers still waiting can be cancelled.");
        }

        Close(entry, QueueStatus.Cancelled, reason);
        _log.Log(session.User, "Queue Cancelled", $"{entry.QueueNumber} {entry.CustomerName} cancelled: {reason}.", entry.BranchId);
        _data.Save();
    }

    private void Close(QueueEntry entry, QueueStatus status, string reason)
    {
        Validation.Ensure(Validation.CheckText(reason, 120, "Reason"));
        entry.Status = status;
        entry.ClosedAt = DateTime.Now;
        entry.CloseReason = reason.Trim();
    }

    private void Assign(Session session, QueueEntry entry, string barberId)
    {
        if (!entry.Status.IsWaitingForService())
            throw new BusinessRuleException($"A barber can only be assigned before service starts (status: {entry.Status.Label()}).");
        var barber = CheckAssignable(barberId, entry.BranchId);

        var previous = entry.BarberId;
        entry.BarberId = barber.Id;
        entry.Status = QueueStatus.Assigned;
        entry.AssignedAt = DateTime.Now;
        entry.AcceptedAt = null;
        var action = previous == null ? "assigned to" : "reassigned to";
        _log.Log(session.User, "Queue Barber Assigned", $"{entry.QueueNumber} {entry.CustomerName} {action} {_employees.NameOf(barber.Id)}.", entry.BranchId);
    }

    /// <summary>Only active, Available barbers of the same branch can receive a customer.</summary>
    private Barber CheckAssignable(string barberId, string branchId)
    {
        var barber = _employees.Find(barberId) as Barber ?? throw new BusinessRuleException("Barber not found.");
        if (barber.BranchId != branchId) throw new BusinessRuleException("The barber does not work at this branch.");
        if (!_employees.IsActive(barber)) throw new BusinessRuleException("This barber's account is inactive.");
        if (barber.Availability != BarberAvailability.Available)
            throw new BusinessRuleException($"{_employees.NameOf(barber.Id)} is {barber.Availability.Label()} and cannot take new customers.");
        return barber;
    }

    private void ValidateServices(string branchId, IReadOnlyCollection<string> serviceIds)
    {
        if (serviceIds.Count == 0) throw new BusinessRuleException("Select at least one service.");
        var offered = _catalog.GetOffered(branchId).Select(o => o.Service.Id).ToHashSet();
        var missing = serviceIds.Where(id => !offered.Contains(id)).ToList();
        if (missing.Count > 0) throw new BusinessRuleException($"Not offered at this branch: {string.Join(", ", missing)}.");
    }

    private Barber RequireAssignedBarber(Session session, QueueEntry entry)
    {
        AccessControl.Require(session, Permission.ServeCustomers);
        if (session.Employee is not Barber barber || entry.BarberId != barber.Id)
            throw new UnauthorizedAccessException("This customer is not assigned to you.");
        return barber;
    }

    private static void RequireCanView(Session session, string branchId)
    {
        if (session.Role == UserRole.Barber && session.BranchId == branchId) return;
        if (session.Role == UserRole.Cashier && session.BranchId == branchId) return;
        AccessControl.RequireBranch(session, Permission.ManageQueue, branchId);
    }
}
