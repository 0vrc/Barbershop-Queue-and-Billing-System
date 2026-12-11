using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Employee management for the owner (all branches) and branch managers (own branch staff only).</summary>
public class EmployeeScreen : ScreenBase
{
    public EmployeeScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Employee Management") { }

    public void Run()
    {
        var options = new List<(string, Action)> { ("View All Employees", ViewAll) };
        if (Session.IsOwner) options.Add(("Add Branch Manager", () => Add(EmployeePosition.BranchManager)));
        options.Add(("Add Barber", () => Add(EmployeePosition.Barber)));
        options.Add(("Add Receptionist", () => Add(EmployeePosition.Receptionist)));
        options.Add(("Add Cashier", () => Add(EmployeePosition.Cashier)));
        options.Add(("Edit Employee", Edit));
        if (Session.IsOwner)
        {
            options.Add(("Assign Employee to Branch", Assign));
            options.Add(("Transfer Employee to Another Branch", Transfer));
        }
        options.Add(("Change Employee Role", ChangeRole));
        options.Add(("Activate / Deactivate Employee", ToggleActive));
        options.Add(("Reset Employee Password", ResetPassword));
        options.Add(("Manage Schedules", ManageSchedule));
        options.Add(("Attendance Records", AttendanceRecords));
        options.Add(("View Employee Performance", () => new PerformanceScreen(Sys, Session, Crumb).Run()));
        Ui.MenuLoop(() => Header("Employee Management"), "Back", options.ToArray());
    }

    private void ViewAll()
    {
        var employees = Sys.Employees.GetEmployees(Session);
        var rows = employees.Select(e =>
        {
            var user = Sys.Employees.UserOf(e);
            return new[]
            {
                e.Id, $"[bold]{Esc(user.FullName)}[/]", Esc(user.Username), e.Position.Label(), Esc(BranchName(e.BranchId)),
                Fmt.Status(user.Status), e is Barber b ? Fmt.Status(b.Availability) : "[grey]-[/]", Fmt.Date(e.HireDate)
            };
        }).ToList();
        Ui.ShowPaged(() => Header("All Employees"),
            new[] { "ID", "Name", "Username", "Position", "Branch", "Account", "Availability", "Hired" },
            rows, "No employees yet. Use the Add options to create staff accounts.");
    }

    private void Add(EmployeePosition position)
    {
        Header($"Add {position.Label()}");
        Ui.FormHint();

        string branchId;
        if (Session.IsOwner)
        {
            var branch = PickBranch($"Branch for the new {position.Label().ToLowerInvariant()}", activeOnly: true);
            if (branch == null) return;
            if (position == EmployeePosition.BranchManager && Sys.Employees.GetBranchManager(branch.Id) is { } existing)
                throw new BusinessRuleException($"{branch.Name} already has a manager: {Sys.Employees.UserOf(existing).FullName}.");
            branchId = branch.Id;
            AnsiConsole.MarkupLine($"Branch: [bold]{Esc(branch.Name)}[/]\n");
        }
        else
        {
            branchId = RequireOwnBranch();
        }

        var name = Ui.AskRequired("Full name", Validation.CheckName);
        var username = Ui.AskRequired("Username", v =>
            Validation.CheckUsername(v) ?? (Sys.Auth.IsUsernameTaken(v) ? "That username is already taken." : null));
        var specialty = position == EmployeePosition.Barber ? Ui.AskOptional("Specialty (e.g. Fades, Hair Color)", v => Validation.CheckText(v, 40, "Specialty")) : null;
        AnsiConsole.MarkupLine($"[grey]Temporary password: at least {Data.Settings.MinPasswordLength} characters with letters and numbers. The employee can change it later.[/]");
        var password = Ui.AskNewPassword(Sys.Auth.CheckNewPassword, "Temporary password");

        AnsiConsole.WriteLine();
        AnsiConsole.Write(Ui.InfoPanel("New Employee", new[]
        {
            ("Name", Esc(name)), ("Username", Esc(username)), ("Position", position.Label()),
            ("Branch", Esc(BranchName(branchId)))
        }));
        if (!Ui.Confirm("Create this employee account?", true)) throw new InputCancelledException();

        var employee = Sys.Employees.Create(Session, position, branchId, name, username, password, specialty);
        Ui.Success($"{position.Label()} {name} created ({employee.Id}). They can now log in as '{username}'.");
        Ui.Pause();
    }

    private void Edit()
    {
        Header("Edit Employee");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetManageable(Session));
        if (employee == null) return;
        var user = Sys.Employees.UserOf(employee);
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets.[/]\n");
        var name = Ui.AskEdit("Full name", user.FullName, Validation.CheckName);
        string? specialty = employee is Barber barber ? Ui.AskEdit("Specialty", barber.Specialty, v => Validation.CheckText(v, 40, "Specialty")) : null;
        Sys.Employees.UpdateInfo(Session, employee, name, specialty);
        Ui.Success("Employee details updated.");
        Ui.Pause();
    }

    private void Assign()
    {
        Header("Assign Employee to Branch");
        var unassigned = Sys.Employees.GetEmployees(Session).Where(e => e.BranchId == null || Sys.Branches.Find(e.BranchId) == null).ToList();
        var employee = PickEmployee("Select an unassigned employee", unassigned);
        if (employee == null) return;
        var branch = PickBranch("Assign to which branch?", activeOnly: true);
        if (branch == null) return;
        Sys.Employees.AssignToBranch(Session, employee, branch.Id);
        Ui.Success($"{EmployeeName(employee.Id)} is now assigned to {branch.Name}.");
        Ui.Pause();
    }

    private void Transfer()
    {
        Header("Transfer Employee");
        var assigned = Sys.Employees.GetEmployees(Session).Where(e => e.BranchId != null).ToList();
        var employee = PickEmployee("Select an employee to transfer", assigned);
        if (employee == null) return;
        var targets = Sys.Branches.GetActive().Where(b => b.Id != employee.BranchId).ToList();
        var branch = Ui.Select("Transfer to which branch?", targets, b => Esc(b.Name), "There is no other active branch.");
        if (branch == null) return;
        if (!Ui.Confirm($"Transfer {EmployeeName(employee.Id)} from {BranchName(employee.BranchId)} to {branch.Name}?")) throw new InputCancelledException();
        Sys.Employees.AssignToBranch(Session, employee, branch.Id);
        Ui.Success("Transfer complete.");
        Ui.Pause();
    }

    private void ChangeRole()
    {
        Header("Change Employee Role");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetManageable(Session));
        if (employee == null) return;
        var positions = Enum.GetValues<EmployeePosition>()
            .Where(p => p != employee.Position && (Session.IsOwner || p != EmployeePosition.BranchManager));
        var newPosition = Ui.SelectEnum($"New role for {EmployeeName(employee.Id)} (currently {employee.Position.Label()})", positions, p => p.Label());
        if (newPosition == null) return;
        if (!Ui.Confirm($"Change role to {newPosition.Value.Label()}? Their permissions change immediately.")) throw new InputCancelledException();
        Sys.Employees.ChangeRole(Session, employee, newPosition.Value);
        Ui.Success($"{EmployeeName(employee.Id)} is now a {newPosition.Value.Label()}.");
        Ui.Pause();
    }

    private void ToggleActive()
    {
        Header("Activate / Deactivate Employee");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetManageable(Session));
        if (employee == null) return;
        var user = Sys.Employees.UserOf(employee);
        bool activate = !user.IsActive;
        if (!activate) Ui.Warning("A deactivated employee can no longer log in.");
        if (!Ui.Confirm($"{(activate ? "Activate" : "Deactivate")} {user.FullName}?")) throw new InputCancelledException();
        Sys.Employees.SetActive(Session, employee, activate);
        Ui.Success($"{user.FullName} is now {(activate ? "active" : "inactive")}.");
        Ui.Pause();
    }

    private void ResetPassword()
    {
        Header("Reset Employee Password");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetManageable(Session));
        if (employee == null) return;
        Ui.FormHint();
        var password = Ui.AskNewPassword(Sys.Auth.CheckNewPassword, "New temporary password");
        Sys.Employees.ResetPassword(Session, employee, password);
        Ui.Success($"Password reset for {EmployeeName(employee.Id)}. Ask them to change it after logging in.");
        Ui.Pause();
    }

    private void ManageSchedule()
    {
        Header("Manage Schedules");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetManageable(Session));
        if (employee == null) return;

        Header("Manage Schedules", EmployeeName(employee.Id));
        AnsiConsole.Write(ScheduleTable(employee));
        AnsiConsole.WriteLine();

        var days = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        var current = employee.Schedule.Select(s => Array.IndexOf(days, s.Day)).ToList();
        var picked = Ui.MultiSelect("Working days", days.Select(d => d.ToString()).ToList(), preselected: current, required: false);
        var first = employee.Schedule.FirstOrDefault();
        var start = Ui.AskTime("Shift start", first?.Start ?? new TimeOnly(9, 0));
        var end = Ui.AskTime("Shift end", first?.End ?? new TimeOnly(18, 0));

        var schedule = picked.Select(i => new WorkShift { Day = days[i], Start = start, End = end }).ToList();
        Sys.Employees.UpdateSchedule(Session, employee, schedule);
        Ui.Success($"Schedule saved: {schedule.Count} working day(s), {start:h:mm tt} - {end:h:mm tt}.");
        Ui.Pause();
    }

    public static Table ScheduleTable(Employee employee)
    {
        var table = Ui.NewTable("Day", "Shift");
        foreach (var day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday })
        {
            var shift = employee.Schedule.FirstOrDefault(s => s.Day == day);
            table.AddRow(day.ToString(), shift == null ? "[grey]Day off[/]" : $"[green]{shift}[/]");
        }
        table.Title = new TableTitle("[bold]Weekly schedule[/]");
        return table;
    }

    private void AttendanceRecords()
    {
        Header("Attendance Records");
        var employee = PickEmployee("Select an employee", Sys.Employees.GetEmployees(Session));
        if (employee == null) return;
        var from = Ui.AskDate("From", DateTime.Today.AddDays(-29));
        var to = Ui.AskDate("To", DateTime.Today);
        if (to < from) throw new BusinessRuleException("'To' date must not be before 'From' date.");

        var records = Sys.Attendance.GetRecords(Session, employee, from, to);
        var totalHours = records.Where(r => r.Worked.HasValue).Sum(r => r.Worked!.Value.TotalHours);
        var rows = records.Select(r => new[]
        {
            Fmt.Date(r.Date), r.Date.DayOfWeek.ToString(), Fmt.Time(r.ClockIn),
            r.ClockOut.HasValue ? Fmt.Time(r.ClockOut) : "[yellow]On duty[/]", r.Worked.HasValue ? $"{r.Worked.Value.TotalHours:0.0}" : "-"
        }).ToList();
        Ui.ShowPaged(() => Header("Attendance Records", EmployeeName(employee.Id)),
            new[] { "Date", "Day", "Clock In", "Clock Out", ">Hours" }, rows,
            "No attendance records in this period.", footer: $"[bold]Days present:[/] {records.Select(r => r.Date).Distinct().Count()}   [bold]Total hours:[/] {totalHours:0.0}");
    }
}
