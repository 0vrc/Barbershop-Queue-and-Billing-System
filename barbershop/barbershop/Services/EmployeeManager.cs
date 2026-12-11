namespace Barbershop.Services;

public class EmployeeManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;
    private readonly AuthenticationService _auth;

    public EmployeeManager(DataManager data, ActivityLogger log, AuthenticationService auth)
    {
        _data = data;
        _log = log;
        _auth = auth;
    }

    public Employee? Find(string? employeeId) => _data.Employees.FirstOrDefault(e => e.Id == employeeId);

    public User UserOf(Employee employee) =>
        _data.Users.FirstOrDefault(u => u.Id == employee.UserId) ?? throw new BusinessRuleException($"Account for {employee.Id} is missing.");

    public string NameOf(string? employeeId)
    {
        var employee = Find(employeeId);
        return employee == null ? "Unassigned" : UserOf(employee).FullName;
    }

    public bool IsActive(Employee employee) => UserOf(employee).IsActive;

    /// <summary>All employees for the owner; only the manager's branch for a branch manager.</summary>
    public IReadOnlyList<Employee> GetEmployees(Session session)
    {
        AccessControl.Require(session, Permission.ManageStaff);
        var query = _data.Employees.AsEnumerable();
        if (!session.IsOwner) query = query.Where(e => e.BranchId == session.BranchId);
        return query.OrderBy(e => e.BranchId).ThenBy(e => e.Position).ThenBy(e => e.Id).ToList();
    }

    /// <summary>Employees a manager may change: everyone for the owner, staff (not managers) of their branch otherwise.</summary>
    public IReadOnlyList<Employee> GetManageable(Session session) =>
        GetEmployees(session).Where(e => session.IsOwner || e.Position != EmployeePosition.BranchManager).ToList();

    public IReadOnlyList<Barber> GetBarbers(Session session, string branchId)
    {
        if (session.Employee?.Id is { } ownId && session.Role == UserRole.Barber)
            return _data.Employees.OfType<Barber>().Where(b => b.Id == ownId).ToList();
        AccessControl.RequireBranch(session, Permission.ViewBranchStaff, branchId);
        return _data.Employees.OfType<Barber>().Where(b => b.BranchId == branchId).OrderBy(b => b.Id).ToList();
    }

    /// <summary>Barbers that may receive a new assignment: active account and marked Available.</summary>
    public IReadOnlyList<Barber> GetAssignableBarbers(string branchId) =>
        _data.Employees.OfType<Barber>()
            .Where(b => b.BranchId == branchId && b.Availability == BarberAvailability.Available && UserOf(b).IsActive)
            .OrderBy(b => b.Id)
            .ToList();

    public BranchManager? GetBranchManager(string branchId) =>
        _data.Employees.OfType<BranchManager>().FirstOrDefault(m => m.BranchId == branchId && UserOf(m).IsActive);

    public Employee Create(Session session, EmployeePosition position, string branchId, string fullName, string username,
        string password, string? specialty = null)
    {
        RequireCanManage(session, position, branchId);
        var branch = _data.Branches.FirstOrDefault(b => b.Id == branchId) ?? throw new BusinessRuleException("Branch not found.");
        if (position == EmployeePosition.BranchManager && GetBranchManager(branchId) != null)
            throw new BusinessRuleException($"{branch.Name} already has an active branch manager.");

        var user = _auth.BuildUser(fullName, username, password, RoleFor(position));
        var employee = Employee.Create(position);
        employee.Id = DataManager.NextId(_data.Employees.Select(e => e.Id), "EMP-", 4);
        employee.UserId = user.Id;
        employee.BranchId = branchId;
        employee.HireDate = DateTime.Now;
        if (employee is Barber barber && !string.IsNullOrWhiteSpace(specialty)) barber.Specialty = specialty.Trim();

        _data.Users.Add(user);
        _data.Employees.Add(employee);
        _log.Log(session.User, "Employee Created", $"{position.Label()} {user.FullName} ({employee.Id}, '{user.Username}') added to {branch.Name}.", branchId);
        _data.Save();
        return employee;
    }

    public void UpdateInfo(Session session, Employee employee, string fullName, string? specialty)
    {
        RequireCanManage(session, employee.Position, employee.BranchId);
        Validation.Ensure(Validation.CheckName(fullName));

        var user = UserOf(employee);
        user.FullName = fullName.Trim();
        if (employee is Barber barber && !string.IsNullOrWhiteSpace(specialty)) barber.Specialty = specialty.Trim();
        _log.Log(session.User, "Employee Edited", $"{employee.Id} {user.FullName} details updated.", employee.BranchId);
        _data.Save();
    }

    /// <summary>Assigns an unassigned employee to a branch, or transfers one to another branch. Owner only.</summary>
    public void AssignToBranch(Session session, Employee employee, string branchId)
    {
        AccessControl.Require(session, Permission.ManageManagers);
        var branch = _data.Branches.FirstOrDefault(b => b.Id == branchId) ?? throw new BusinessRuleException("Branch not found.");
        if (employee.BranchId == branchId) throw new BusinessRuleException($"The employee is already assigned to {branch.Name}.");
        EnsureNoActiveWork(employee);
        if (employee.Position == EmployeePosition.BranchManager && IsActive(employee) && GetBranchManager(branchId) != null)
            throw new BusinessRuleException($"{branch.Name} already has an active branch manager.");

        var from = employee.BranchId;
        employee.BranchId = branchId;
        if (employee is Barber barber) barber.Availability = BarberAvailability.OffDuty;
        _log.Log(session.User, from == null ? "Employee Assigned" : "Employee Transferred",
            $"{employee.Id} {UserOf(employee).FullName} {(from == null ? "assigned" : $"transferred from {from}")} to {branch.Name}.", branchId);
        _data.Save();
    }

    public void ChangeRole(Session session, Employee employee, EmployeePosition newPosition)
    {
        RequireCanManage(session, employee.Position, employee.BranchId);
        RequireCanManage(session, newPosition, employee.BranchId);
        if (employee.Position == newPosition) throw new BusinessRuleException("The employee already has this role.");
        if (employee.UserId == session.User.Id) throw new BusinessRuleException("You cannot change your own role.");
        EnsureNoActiveWork(employee);
        if (newPosition == EmployeePosition.BranchManager && employee.BranchId != null && GetBranchManager(employee.BranchId) != null)
            throw new BusinessRuleException("This branch already has an active branch manager.");

        var converted = employee.ConvertTo(newPosition);
        int index = _data.Employees.IndexOf(employee);
        _data.Employees[index] = converted;
        var user = UserOf(converted);
        user.Role = RoleFor(newPosition);
        _log.Log(session.User, "Employee Role Changed", $"{employee.Id} {user.FullName}: {employee.Position.Label()} -> {newPosition.Label()}.", employee.BranchId);
        _data.Save();
    }

    public void SetActive(Session session, Employee employee, bool active)
    {
        RequireCanManage(session, employee.Position, employee.BranchId);
        var user = UserOf(employee);
        if (user.Id == session.User.Id) throw new BusinessRuleException("You cannot change the status of your own account.");
        if (!active) EnsureNoActiveWork(employee);
        if (active && employee.Position == EmployeePosition.BranchManager && employee.BranchId != null && GetBranchManager(employee.BranchId) != null)
            throw new BusinessRuleException("This branch already has an active branch manager.");

        user.Status = active ? AccountStatus.Active : AccountStatus.Inactive;
        if (employee is Barber barber && !active) barber.Availability = BarberAvailability.OffDuty;
        _log.Log(session.User, active ? "Account Activated" : "Account Deactivated", $"{employee.Id} {user.FullName} ({employee.Position.Label()}).", employee.BranchId);
        _data.Save();
    }

    public void ResetPassword(Session session, Employee employee, string newPassword)
    {
        RequireCanManage(session, employee.Position, employee.BranchId);
        var user = UserOf(employee);
        _auth.SetPassword(user, newPassword);
        _log.Log(session.User, "Password Reset", $"Password reset for {employee.Id} '{user.Username}'.", employee.BranchId);
        _data.Save();
    }

    public void UpdateSchedule(Session session, Employee employee, List<WorkShift> schedule)
    {
        RequireCanManage(session, employee.Position, employee.BranchId);
        foreach (var shift in schedule)
            if (shift.End <= shift.Start) throw new BusinessRuleException($"{shift.Day}: end time must be after start time.");
        employee.Schedule = schedule.OrderBy(s => ((int)s.Day + 6) % 7).ToList();
        _log.Log(session.User, "Schedule Updated", $"Schedule updated for {employee.Id} {UserOf(employee).FullName}.", employee.BranchId);
        _data.Save();
    }

    /// <summary>A barber sets their own availability. "Busy" is set automatically when a service starts.</summary>
    public void SetAvailability(Session session, Barber barber, BarberAvailability availability)
    {
        bool isSelf = session.Employee?.Id == barber.Id;
        if (!isSelf) AccessControl.RequireBranch(session, Permission.ManageStaff, barber.BranchId);
        if (availability == BarberAvailability.Busy) throw new BusinessRuleException("Busy is set automatically while a service is in progress.");
        if (HasServiceInProgress(barber)) throw new BusinessRuleException("Finish the service in progress first.");
        if (!UserOf(barber).IsActive) throw new BusinessRuleException("Inactive barbers cannot change availability.");

        barber.Availability = availability;
        _log.Log(session.User, "Barber Availability", $"{barber.Id} {UserOf(barber).FullName} is now {availability.Label()}.", barber.BranchId);
        _data.Save();
    }

    public bool HasServiceInProgress(Employee employee) =>
        _data.Queue.Any(q => q.BarberId == employee.Id && q.Status == QueueStatus.InService);

    private void EnsureNoActiveWork(Employee employee)
    {
        if (employee is Barber && _data.Queue.Any(q => q.BarberId == employee.Id && q.Status.IsOpen()))
            throw new BusinessRuleException("This barber still has customers assigned. Reassign or complete them first.");
    }

    private static UserRole RoleFor(EmployeePosition position) => Employee.Create(position).Role;

    private static void RequireCanManage(Session session, EmployeePosition position, string? branchId)
    {
        if (session.IsOwner)
        {
            AccessControl.Require(session, Permission.ManageManagers);
            return;
        }
        AccessControl.RequireBranch(session, Permission.ManageStaff, branchId);
        if (position == EmployeePosition.BranchManager)
            throw new UnauthorizedAccessException("Only the business owner can manage branch managers.");
    }
}
