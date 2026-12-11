namespace Barbershop.Services;

public record CustomerSummary(int Visits, decimal TotalSpending, DateTime? LastVisit, string FavoriteService);

public class CustomerManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;

    public CustomerManager(DataManager data, ActivityLogger log)
    {
        _data = data;
        _log = log;
    }

    public Customer? Find(string? customerId) => _data.Customers.FirstOrDefault(c => c.Id == customerId);

    /// <summary>Counter registration of a walk-in customer by branch staff.</summary>
    public Customer Register(Session session, string fullName)
    {
        AccessControl.Require(session, Permission.RegisterCustomers);
        Validation.Ensure(Validation.CheckName(fullName));

        var customer = new Customer
        {
            Id = DataManager.NextId(_data.Customers.Select(c => c.Id), "CUS-", 5),
            FullName = fullName.Trim(),
            DateRegistered = DateTime.Now,
            HomeBranchId = session.BranchId
        };
        _data.Customers.Add(customer);
        _log.Log(session.User, "Customer Registered", $"{customer.Id} {customer.FullName} registered at the counter.", session.BranchId);
        _data.Save();
        return customer;
    }

    public bool HasSimilarName(string fullName) =>
        _data.Customers.Any(c => c.FullName.Equals(fullName.Trim(), StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<Customer> GetAll(Session session)
    {
        AccessControl.Require(session, Permission.ViewCustomers);
        var query = _data.Customers.AsEnumerable();
        if (!session.IsOwner)
        {
            // Branch staff see customers who registered at, or have visited, their branch.
            var visited = _data.Queue.Where(q => q.BranchId == session.BranchId).Select(q => q.CustomerId).ToHashSet();
            query = query.Where(c => c.HomeBranchId == session.BranchId || visited.Contains(c.Id));
        }
        return query.OrderBy(c => c.FullName).ToList();
    }

    /// <summary>Search by name or customer ID. Branch staff can look up any customer so
    /// returning customers from another branch can be served, but their history stays branch-scoped.</summary>
    public IReadOnlyList<Customer> Search(Session session, string term)
    {
        AccessControl.Require(session, Permission.ViewCustomers);
        term = term.Trim();
        if (term.Length == 0) return Array.Empty<Customer>();
        return _data.Customers
            .Where(c => c.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || c.Id.Equals(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.FullName)
            .Take(50)
            .ToList();
    }

    public void Update(Session session, Customer customer, string fullName)
    {
        AccessControl.Require(session, Permission.EditCustomers);
        Validation.Ensure(Validation.CheckName(fullName));

        customer.FullName = fullName.Trim();
        var account = _data.Users.FirstOrDefault(u => u.Id == customer.UserId);
        if (account != null) account.FullName = customer.FullName;
        _log.Log(session.User, "Customer Edited", $"{customer.Id} {customer.FullName} details updated.", session.BranchId);
        _data.Save();
    }

    public void SetStatus(Session session, Customer customer, bool active)
    {
        AccessControl.Require(session, Permission.EditCustomers);
        if (!active && _data.Queue.Any(q => q.CustomerId == customer.Id && q.Status.IsOpen()))
            throw new BusinessRuleException("The customer has an active queue entry.");
        customer.Status = active ? AccountStatus.Active : AccountStatus.Inactive;
        var account = _data.Users.FirstOrDefault(u => u.Id == customer.UserId);
        if (account != null) account.Status = customer.Status;
        _log.Log(session.User, active ? "Account Activated" : "Account Deactivated", $"Customer {customer.Id} {customer.FullName}.", session.BranchId);
        _data.Save();
    }

    public void SetPreferredBarber(Session session, Customer customer, string? barberId)
    {
        if (session.Customer?.Id != customer.Id) AccessControl.Require(session, Permission.EditCustomers);
        customer.PreferredBarberId = barberId;
        _data.Save();
    }

    /// <summary>Queue history: own records for a customer, branch-only for staff, everything for the owner.</summary>
    public IReadOnlyList<QueueEntry> GetVisitHistory(Session session, Customer customer)
    {
        RequireCanView(session, customer);
        var query = _data.Queue.Where(q => q.CustomerId == customer.Id);
        if (!session.IsOwner && session.Role != UserRole.Customer) query = query.Where(q => q.BranchId == session.BranchId);
        return query.OrderByDescending(q => q.CreatedAt).ToList();
    }

    public IReadOnlyList<Transaction> GetTransactions(Session session, Customer customer)
    {
        RequireCanView(session, customer);
        var query = _data.Transactions.Where(t => t.CustomerId == customer.Id);
        if (!session.IsOwner && session.Role != UserRole.Customer) query = query.Where(t => t.BranchId == session.BranchId);
        return query.OrderByDescending(t => t.CreatedAt).ToList();
    }

    public CustomerSummary GetSummary(Session session, Customer customer)
    {
        var paid = GetTransactions(session, customer).Where(t => t.Status == PaymentStatus.Paid).ToList();
        var visits = GetVisitHistory(session, customer).Where(q => q.Status is QueueStatus.Completed or QueueStatus.Paid).ToList();
        var favorite = paid.SelectMany(t => t.Items).GroupBy(i => i.ServiceName).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? "-";
        return new CustomerSummary(visits.Count, paid.Sum(t => t.Total), visits.Max(v => v.CompletedAt), favorite);
    }

    private static void RequireCanView(Session session, Customer customer)
    {
        if (session.Role == UserRole.Customer)
        {
            if (session.Customer?.Id != customer.Id) throw new UnauthorizedAccessException("You can only view your own records.");
            return;
        }
        AccessControl.Require(session, Permission.ViewCustomers);
    }
}
