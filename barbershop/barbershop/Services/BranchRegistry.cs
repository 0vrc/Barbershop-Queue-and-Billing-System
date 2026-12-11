namespace Barbershop.Services;

public record BranchSnapshot(int ActiveStaff, int AvailableServices, int CustomersInQueue, decimal SalesToday, int ServedToday);

/// <summary>Creates and maintains branches. Named "registry" to avoid confusion with the BranchManager employee class.</summary>
public class BranchRegistry
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;
    private readonly BranchServiceManager _catalog;

    public BranchRegistry(DataManager data, ActivityLogger log, BranchServiceManager catalog)
    {
        _data = data;
        _log = log;
        _catalog = catalog;
    }

    public Branch? Find(string? branchId) => _data.Branches.FirstOrDefault(b => b.Id == branchId);

    public string NameOf(string? branchId) => Find(branchId)?.Name ?? "(no branch)";

    public IReadOnlyList<Branch> GetAll(Session session)
    {
        AccessControl.Require(session, Permission.ViewAllBranches);
        return _data.Branches.OrderBy(b => b.Id).ToList();
    }

    /// <summary>Active branches, visible to everyone (customers choose from these).</summary>
    public IReadOnlyList<Branch> GetActive() => _data.Branches.Where(b => b.IsActive).OrderBy(b => b.Id).ToList();

    /// <summary>Returns a branch the user is allowed to see: any for the owner, otherwise only their own.</summary>
    public Branch GetAccessible(Session session, string branchId)
    {
        if (!session.IsOwner && session.BranchId != branchId)
            throw new UnauthorizedAccessException("You can only access your own branch.");
        return Find(branchId) ?? throw new BusinessRuleException("Branch not found.");
    }

    public Branch Create(Session session, string name, string location)
    {
        AccessControl.Require(session, Permission.ManageBranches);
        ValidateBranch(name, location, null);

        var branch = new Branch
        {
            Id = DataManager.NextId(_data.Branches.Select(b => b.Id), "BR-", 3),
            Name = name.Trim(),
            Location = location.Trim(),
            Status = BranchStatus.Active,
            DateCreated = DateTime.Now
        };
        _data.Branches.Add(branch);
        _catalog.EnsureBranchRecords();
        _log.Log(session.User, "Branch Created", $"{branch.Id} {branch.Name} ({branch.Location}) created.", branch.Id);
        _data.Save();
        return branch;
    }

    public void Update(Session session, Branch branch, string name, string location)
    {
        AccessControl.Require(session, Permission.ManageBranches);
        ValidateBranch(name, location, branch.Id);
        branch.Name = name.Trim();
        branch.Location = location.Trim();
        _log.Log(session.User, "Branch Edited", $"{branch.Id} details updated.", branch.Id);
        _data.Save();
    }

    public void SetStatus(Session session, Branch branch, BranchStatus status)
    {
        AccessControl.Require(session, Permission.ManageBranches);
        if (status == BranchStatus.Inactive && _data.Queue.Any(q => q.BranchId == branch.Id && q.Status == QueueStatus.InService))
            throw new BusinessRuleException("This branch has customers currently in service. Complete them first.");
        branch.Status = status;
        _log.Log(session.User, status == BranchStatus.Active ? "Branch Activated" : "Branch Deactivated", $"{branch.Id} {branch.Name}.", branch.Id);
        _data.Save();
    }

    /// <summary>A branch may only be deleted when nothing refers to it, so no history is lost.</summary>
    public string? GetDeleteBlocker(Branch branch)
    {
        if (_data.Employees.Any(e => e.BranchId == branch.Id)) return "employees are still assigned to it";
        if (_data.Queue.Any(q => q.BranchId == branch.Id)) return "it has queue records";
        if (_data.Transactions.Any(t => t.BranchId == branch.Id)) return "it has transactions";
        return null;
    }

    public void Delete(Session session, Branch branch)
    {
        AccessControl.Require(session, Permission.ManageBranches);
        var blocker = GetDeleteBlocker(branch);
        if (blocker != null) throw new BusinessRuleException($"Cannot delete {branch.Name}: {blocker}. Deactivate it instead.");

        _data.Branches.Remove(branch);
        _data.BranchServices.RemoveAll(bs => bs.BranchId == branch.Id);
        foreach (var customer in _data.Customers.Where(c => c.HomeBranchId == branch.Id)) customer.HomeBranchId = null;
        _log.Log(session.User, "Branch Deleted", $"{branch.Id} {branch.Name} deleted.");
        _data.Save();
    }

    public void UpdateBranchSettings(Session session, Branch branch, TimeOnly opening, TimeOnly closing, int maxDailyQueue)
    {
        AccessControl.RequireBranch(session, Permission.ManageBranchSettings, branch.Id);
        if (closing <= opening) throw new BusinessRuleException("Closing time must be after opening time.");
        if (maxDailyQueue is < 0 or > 1000) throw new BusinessRuleException("Daily queue limit must be between 0 and 1000 (0 = system default).");

        branch.OpeningTime = opening;
        branch.ClosingTime = closing;
        branch.MaxDailyQueue = maxDailyQueue;
        _log.Log(session.User, "Branch Settings Changed", $"{branch.Id}: hours {opening:h:mm tt}-{closing:h:mm tt}, daily queue limit {maxDailyQueue}.", branch.Id);
        _data.Save();
    }

    public BranchSnapshot GetSnapshot(Branch branch)
    {
        var today = DateTime.Today;
        var activeUserIds = _data.Users.Where(u => u.IsActive).Select(u => u.Id).ToHashSet();
        int staff = _data.Employees.Count(e => e.BranchId == branch.Id && activeUserIds.Contains(e.UserId));
        int services = _catalog.GetOffered(branch.Id).Count;
        int inQueue = _data.Queue.Count(q => q.BranchId == branch.Id && q.Status.IsOpen());
        var paidToday = _data.Transactions.Where(t => t.BranchId == branch.Id && t.Status == PaymentStatus.Paid && t.PaidAt?.Date == today).ToList();
        int served = _data.Queue.Count(q => q.BranchId == branch.Id && q.CompletedAt?.Date == today);
        return new BranchSnapshot(staff, services, inQueue, paidToday.Sum(t => t.Total), served);
    }

    private void ValidateBranch(string name, string location, string? existingId)
    {
        Validation.Ensure(Validation.CheckText(name, 60, "Branch name"));
        Validation.Ensure(Validation.CheckText(location, 100, "Location"));
        if (_data.Branches.Any(b => b.Id != existingId && b.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new BusinessRuleException($"A branch named '{name.Trim()}' already exists.");
    }
}
