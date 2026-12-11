using Spectre.Console;

namespace Barbershop.UI;

/// <summary>"My Account" for every role: profile, username, password and (for employees) attendance.</summary>
public class AccountScreen : ScreenBase
{
    public AccountScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › My Account") { }

    public void Run()
    {
        var options = new List<(string, Action)>
        {
            ("View Profile", ViewProfile),
            ("Edit Profile", EditProfile),
            ("Change Username", ChangeUsername),
            ("Change Password", ChangePassword)
        };
        if (Session.Employee != null) options.Add(("Attendance (Clock In / Out)", ClockInOut));
        Ui.MenuLoop(() => Header("My Account"), "Back", options.ToArray());
    }

    public void ViewProfile()
    {
        Header("My Profile");
        var user = Session.User;
        var rows = new List<(string, string)>
        {
            ("User ID", user.Id),
            ("Full Name", $"[bold]{Esc(user.FullName)}[/]"),
            ("Username", Esc(user.Username)),
            ("Role", user.Role.Label()),
            ("Status", Fmt.Status(user.Status)),
            ("Member Since", Fmt.Date(user.DateCreated)),
            ("Last Login", Fmt.DateAndTime(user.LastLogin))
        };
        if (Session.Employee is { } employee)
        {
            rows.Add(("Employee ID", employee.Id));
            rows.Add(("Branch", Esc(BranchName(employee.BranchId))));
            rows.Add(("Position", employee.Position.Label()));
            rows.Add(("Duties", Esc(employee.Duties)));
            rows.Add(("Hire Date", Fmt.Date(employee.HireDate)));
            if (employee is Barber barber)
            {
                rows.Add(("Specialty", Esc(barber.Specialty)));
                rows.Add(("Availability", Fmt.Status(barber.Availability)));
            }
        }
        if (Session.Customer is { } customer)
        {
            var summary = Sys.Customers.GetSummary(Session, customer);
            rows.Add(("Customer ID", customer.Id));
            rows.Add(("Visits", summary.Visits.ToString()));
            rows.Add(("Total Spending", Fmt.Money(summary.TotalSpending)));
            rows.Add(("Favorite Service", Esc(summary.FavoriteService)));
        }
        AnsiConsole.Write(Ui.InfoPanel("Account Information", rows));
        Ui.Pause();
    }

    public void EditProfile()
    {
        Header("Edit Profile");
        Ui.FormHint();
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets.[/]\n");
        var user = Session.User;
        var name = Ui.AskEdit("Full name", user.FullName, Validation.CheckName);
        Sys.Auth.UpdateProfile(Session, name);
        Ui.Success("Profile updated.");
        Ui.Pause();
    }

    public void ChangeUsername()
    {
        Header("Change Username");
        Ui.FormHint();
        var username = Ui.AskRequired("New username", v =>
            Validation.CheckUsername(v) ?? (Sys.Auth.IsUsernameTaken(v, Session.User.Id) ? "That username is already taken." : null));
        var password = Ui.AskPassword("Current password");
        Sys.Auth.ChangeUsername(Session, username, password);
        Ui.Success($"Your username is now '{username}'.");
        Ui.Pause();
    }

    public void ChangePassword()
    {
        Header("Change Password");
        Ui.FormHint();
        var current = Ui.AskPassword("Current password");
        AnsiConsole.MarkupLine($"[grey]At least {Data.Settings.MinPasswordLength} characters with letters and numbers.[/]");
        var newPassword = Ui.AskNewPassword(Sys.Auth.CheckNewPassword, "New password");
        Sys.Auth.ChangePassword(Session, current, newPassword);
        Ui.Success("Password changed successfully.");
        Ui.Pause();
    }

    public void ClockInOut()
    {
        var employee = Session.Employee ?? throw new BusinessRuleException("Only employees track attendance.");
        Header("Attendance");
        var open = Sys.Attendance.GetOpenRecord(employee.Id);
        AnsiConsole.Write(Ui.InfoPanel("Today", new[]
        {
            ("Status", open == null ? "[red]Clocked out[/]" : $"[green]Clocked in since {Fmt.DateAndTime(open.ClockIn)}[/]"),
            ("Branch", Esc(BranchName(employee.BranchId)))
        }));
        AnsiConsole.WriteLine();
        ShowRecentAttendance(employee);

        if (open == null)
        {
            if (Ui.Confirm("Clock in now?", true))
            {
                var record = Sys.Attendance.ClockIn(Session);
                Ui.Success($"Clocked in at {Fmt.Time(record.ClockIn)}.{(employee is Barber ? " You are now Available for customers." : "")}");
                Ui.Pause();
            }
        }
        else if (Ui.Confirm("Clock out now?"))
        {
            var record = Sys.Attendance.ClockOut(Session);
            Ui.Success($"Clocked out at {Fmt.Time(record.ClockOut)}. Worked {record.Worked:hh\\:mm} hours.");
            Ui.Pause();
        }
    }

    private void ShowRecentAttendance(Employee employee)
    {
        var records = Sys.Attendance.GetRecords(Session, employee, DateTime.Today.AddDays(-13), DateTime.Today);
        if (records.Count == 0) return;
        var table = Ui.NewTable("Date", "Clock In", "Clock Out", ">Hours");
        foreach (var r in records.Take(10))
            table.AddRow(Fmt.Date(r.Date), Fmt.Time(r.ClockIn), r.ClockOut.HasValue ? Fmt.Time(r.ClockOut) : "[yellow]On duty[/]", r.Worked.HasValue ? $"{r.Worked.Value.TotalHours:0.0}" : "-");
        table.Title = new TableTitle("[bold]Recent attendance[/]");
        AnsiConsole.Write(table);
    }
}
