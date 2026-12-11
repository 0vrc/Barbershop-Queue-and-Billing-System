using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Barber performance: owner (any branch), branch manager (own branch) and barbers (themselves).</summary>
public class PerformanceScreen : ScreenBase
{
    public PerformanceScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Performance") { }

    public void Run() => Ui.MenuLoop(() => Header("Barber Performance"), "Back",
        ("View a Barber's Performance", ViewOne),
        ("Compare All Barbers", Compare));

    private IReadOnlyList<Barber> BarbersInScope(string? branchId) =>
        Data.Employees.OfType<Barber>()
            .Where(b => branchId == null || b.BranchId == branchId)
            .Where(b => Session.IsOwner || b.BranchId == Session.BranchId)
            .OrderBy(b => b.BranchId).ThenBy(b => b.Id)
            .ToList();

    private void ViewOne()
    {
        Header("Barber Performance");
        var barber = Ui.Select("Select a barber", BarbersInScope(null),
            b => $"{Esc(EmployeeName(b.Id))} [grey]· {Esc(BranchName(b.BranchId))}[/]", "No barbers found.");
        if (barber == null) return;
        var period = AskPeriod();
        if (period == null) return;
        ShowBarber(barber, period.Value.From, period.Value.To, period.Value.Label);
    }

    private void Compare()
    {
        Header("Compare Barbers");
        string? branchId = Session.IsOwner ? PickBranch("Which branch?")?.Id : RequireOwnBranch();
        if (branchId == null) return;
        var period = AskPeriod();
        if (period == null) return;

        var results = BarbersInScope(branchId)
            .Select(b => Sys.Reports.GetBarberPerformance(Session, b, period.Value.From, period.Value.To))
            .OrderByDescending(p => p.Revenue)
            .ToList();

        Header("Compare Barbers", $"{BranchName(branchId)} · {period.Value.Label}");
        if (results.Count == 0)
        {
            Ui.Empty("This branch has no barbers.");
            Ui.Pause();
            return;
        }

        var table = Ui.NewTable("Barber", "Status", ">Customers", ">Services", ">Revenue", ">Avg. Service", ">Est. Commission");
        foreach (var p in results)
            table.AddRow(Esc(EmployeeName(p.Barber.Id)), Fmt.Status(p.Barber.Availability), p.CustomersServed.ToString(), p.ServicesCompleted.ToString(),
                Fmt.Money(p.Revenue), p.AverageMinutes > 0 ? Fmt.Minutes(p.AverageMinutes) : "-", CommissionText(p.EstimatedCommission));
        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();
        AnsiConsole.Write(Ui.MoneyBarChart("Revenue by barber", results.Select(p => (EmployeeName(p.Barber.Id), p.Revenue))));
        AnsiConsole.MarkupLine("\n[grey]Revenue = confirmed paid transactions handled by each barber. It is not the barber's earnings.[/]");
        Ui.Pause();
    }

    public void ShowBarber(Barber barber, DateTime from, DateTime to, string periodLabel)
    {
        var p = Sys.Reports.GetBarberPerformance(Session, barber, from, to);
        Header("Barber Performance", $"{EmployeeName(barber.Id)} · {periodLabel}");

        AnsiConsole.Write(Ui.InfoPanel(EmployeeName(barber.Id), new[]
        {
            ("Branch", Esc(BranchName(barber.BranchId))),
            ("Specialty", Esc(barber.Specialty)),
            ("Availability", Fmt.Status(barber.Availability)),
            ("Period", $"{Fmt.Date(from)} - {Fmt.Date(to)}")
        }));
        Ui.Cards(
            Ui.StatCard("Customers Served", p.CustomersServed.ToString()),
            Ui.StatCard("Services Completed", p.ServicesCompleted.ToString(), Theme.Accent),
            Ui.StatCard("Revenue Generated", Fmt.Money(p.Revenue), Theme.Success),
            Ui.StatCard("Avg. Service Time", p.AverageMinutes > 0 ? Fmt.Minutes(p.AverageMinutes) : "-", Theme.Warning),
            Ui.StatCard("Waiting for Me", p.PendingInQueue.ToString(), Theme.Warning));

        if (Data.Settings.CommissionType != CommissionType.None)
            AnsiConsole.MarkupLine($"\n[bold]Estimated commission:[/] {Fmt.Money(p.EstimatedCommission)} [grey]({Data.Settings.CommissionType.Label()}, set by the owner)[/]");

        var days = (to.Date - from.Date).Days + 1;
        if (days is > 1 and <= 31)
        {
            var daily = Enumerable.Range(0, days).Select(i => from.Date.AddDays(i))
                .Select(d => (d.ToString("ddd MM/dd"), Data.Transactions
                    .Where(t => t.BarberId == barber.Id && t.Status == PaymentStatus.Paid && t.PaidAt?.Date == d).Sum(t => t.Total)));
            AnsiConsole.WriteLine();
            AnsiConsole.Write(Ui.MoneyBarChart("Daily revenue handled", daily));
        }
        Ui.Pause();
    }

    private string CommissionText(decimal amount) =>
        Data.Settings.CommissionType == CommissionType.None ? "[grey]n/a[/]" : Fmt.Money(amount);

    public static (DateTime From, DateTime To, string Label)? AskPeriod()
    {
        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var choice = Ui.Choose("Period", new[] { "Today", "This Week", "This Month", "Last 30 Days", "This Year", "Custom Range", Ui.BackLabel });
        return choice switch
        {
            "Today" => (today, today, "Today"),
            "This Week" => (monday, today, "This Week"),
            "This Month" => (new DateTime(today.Year, today.Month, 1), today, "This Month"),
            "Last 30 Days" => (today.AddDays(-29), today, "Last 30 Days"),
            "This Year" => (new DateTime(today.Year, 1, 1), today, "This Year"),
            "Custom Range" => AskCustomRange(),
            _ => null
        };
    }

    private static (DateTime, DateTime, string) AskCustomRange()
    {
        var from = Ui.AskDate("From", DateTime.Today.AddDays(-6));
        var to = Ui.AskDate("To", DateTime.Today);
        if (to < from) throw new BusinessRuleException("'To' date must not be before 'From' date.");
        return (from, to, $"{from:MM/dd/yyyy} - {to:MM/dd/yyyy}");
    }
}
