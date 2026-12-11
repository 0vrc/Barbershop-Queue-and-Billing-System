namespace Barbershop.Services;

public class AttendanceManager
{
    private readonly DataManager _data;
    private readonly ActivityLogger _log;
    private readonly EmployeeManager _employees;

    public AttendanceManager(DataManager data, ActivityLogger log, EmployeeManager employees)
    {
        _data = data;
        _log = log;
        _employees = employees;
    }

    public Attendance? GetOpenRecord(string employeeId) =>
        _data.Attendance.Where(a => a.EmployeeId == employeeId && a.ClockOut == null).OrderByDescending(a => a.ClockIn).FirstOrDefault();

    public Attendance ClockIn(Session session)
    {
        AccessControl.Require(session, Permission.TrackAttendance);
        var employee = session.Employee ?? throw new BusinessRuleException("Only employees can clock in.");
        if (employee.BranchId == null) throw new BusinessRuleException("You are not assigned to a branch yet.");
        var open = GetOpenRecord(employee.Id);
        if (open != null) throw new BusinessRuleException($"You are already clocked in since {open.ClockIn:MMM dd, h:mm tt}.");

        var record = new Attendance
        {
            Id = DataManager.NextId(_data.Attendance.Select(a => a.Id), "ATT-", 6),
            EmployeeId = employee.Id,
            BranchId = employee.BranchId,
            Date = DateTime.Today,
            ClockIn = DateTime.Now
        };
        _data.Attendance.Add(record);
        if (employee is Barber barber) barber.Availability = BarberAvailability.Available;
        _log.Log(session.User, "Clock In", $"{employee.Id} clocked in.", employee.BranchId);
        _data.Save();
        return record;
    }

    public Attendance ClockOut(Session session)
    {
        AccessControl.Require(session, Permission.TrackAttendance);
        var employee = session.Employee ?? throw new BusinessRuleException("Only employees can clock out.");
        var open = GetOpenRecord(employee.Id) ?? throw new BusinessRuleException("You are not clocked in.");
        if (employee is Barber barber)
        {
            if (_employees.HasServiceInProgress(barber)) throw new BusinessRuleException("Complete your service in progress before clocking out.");
            barber.Availability = BarberAvailability.OffDuty;
        }

        open.ClockOut = DateTime.Now;
        _log.Log(session.User, "Clock Out", $"{employee.Id} clocked out after {open.Worked:hh\\:mm}.", employee.BranchId);
        _data.Save();
        return open;
    }

    /// <summary>Attendance history: own records, branch staff for managers, everyone for the owner.</summary>
    public IReadOnlyList<Attendance> GetRecords(Session session, Employee employee, DateTime from, DateTime to)
    {
        if (session.Employee?.Id != employee.Id)
        {
            if (session.IsOwner) AccessControl.Require(session, Permission.ManageManagers);
            else AccessControl.RequireBranch(session, Permission.ManageStaff, employee.BranchId);
        }
        return _data.Attendance
            .Where(a => a.EmployeeId == employee.Id && a.Date >= from.Date && a.Date <= to.Date)
            .OrderByDescending(a => a.ClockIn)
            .ToList();
    }
}
