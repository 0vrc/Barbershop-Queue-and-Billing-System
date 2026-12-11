using System.Globalization;
using Spectre.Console;

namespace Barbershop.UI;

/// <summary>
/// Sales and revenue reports with Spectre.Console charts. All figures are computed from confirmed paid transactions.
/// The owner sees every branch; a branch manager's reports are always limited to their branch.
/// </summary>
public class ReportScreen : ScreenBase
{
    private ReportFilter _filter = ReportFilter.LastDays(30);

    public ReportScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Reports") { }

    public void Run()
    {
        _filter = Sys.Reports.ApplyScope(Session, _filter);
        var options = new List<(string, Action)>
        {
            ("Today's Sales", () => Daily(DateTime.Today)),
            ("Daily Revenue", () => Daily(Ui.AskDate("Report date", DateTime.Today))),
            ("Weekly Revenue", Weekly),
            ("Monthly Revenue", Monthly),
            ("Yearly Revenue", Yearly)
        };
        if (Session.IsOwner) options.Add(("Revenue by Branch", ByBranch));
        options.Add(("Revenue by Barber", ByBarber));
        options.Add(("Most Popular Services", PopularServices));
        options.Add(("Payment Method Summary", PaymentMethods));
        options.Add(("Revenue Charts and Graphs", ChartsDashboard));
        options.Add(("Report Filters", EditFilters));
        Ui.MenuLoop(() => { Header("Sales & Revenue Reports"); ShowFilterLine(); }, "Back", options.ToArray());
    }

    private void ShowFilterLine(bool includeDates = true)
    {
        var parts = new List<string>();
        if (includeDates) parts.Add($"[bold]Period:[/] {Fmt.Date(_filter.From)} - {Fmt.Date(_filter.To)}");
        parts.Add($"[bold]Branch:[/] {Esc(_filter.BranchId == null ? "All branches" : BranchName(_filter.BranchId))}");
        parts.Add($"[bold]Barber:[/] {Esc(_filter.BarberId == null ? "All" : EmployeeName(_filter.BarberId))}");
        parts.Add($"[bold]Service:[/] {Esc(_filter.ServiceId == null ? "All" : Sys.Catalog.Find(_filter.ServiceId)?.Name ?? _filter.ServiceId)}");
        parts.Add($"[bold]Payment:[/] {(_filter.Method?.ToString() ?? "All")}");
        AnsiConsole.Write(new Panel(new Markup(string.Join("   ", parts))) { Header = new PanelHeader("[grey] Filters [/]"), Border = BoxBorder.Rounded, BorderStyle = Style.Parse("grey"), Expand = true });
        AnsiConsole.WriteLine();
    }

    private void Note() =>
        AnsiConsole.MarkupLine("\n[grey]Revenue counts confirmed paid transactions only, at the prices recorded on each transaction. Pending, voided and refunded transactions are excluded.[/]");

    // ----- Daily / weekly / monthly / yearly -----

    private void Daily(DateTime day)
    {
        var s = Sys.Reports.GetDailySummary(Session, day, _filter);
        Header(day == DateTime.Today ? "Today's Sales" : "Daily Revenue Report", Fmt.Date(day));
        ShowFilterLine(includeDates: false);
        Ui.Cards(
            Ui.StatCard("Total Sales", Fmt.Money(s.TotalSales), Theme.Success),
            Ui.StatCard("Transactions", s.Transactions.ToString()),
            Ui.StatCard("Customers Served", s.CustomersServed.ToString(), Theme.Accent),
            Ui.StatCard("Average Transaction", Fmt.Money(s.AverageTransaction), Theme.Warning));
        Ui.Cards(
            Ui.StatCard("Cash", Fmt.Money(s.ByMethod[PaymentMethod.Cash])),
            Ui.StatCard("GCash", Fmt.Money(s.ByMethod[PaymentMethod.GCash])),
            Ui.StatCard("Maya", Fmt.Money(s.ByMethod[PaymentMethod.Maya])),
            Ui.StatCard("Other", Fmt.Money(s.ByMethod[PaymentMethod.Other])),
            Ui.StatCard("Refunds / Voids", $"{s.RefundCount} ({Fmt.Money(s.RefundAmount)}) / {s.VoidCount}", Theme.Error));
        AnsiConsole.WriteLine();

        int first = Math.Min(8, Array.FindIndex(s.Hourly, v => v > 0) is var f && f >= 0 ? f : 8);
        int last = Math.Max(20, Array.FindLastIndex(s.Hourly, v => v > 0));
        var hours = Enumerable.Range(first, last - first + 1).Select(h => (DateTime.Today.AddHours(h).ToString("h tt"), s.Hourly[h]));
        AnsiConsole.Write(Ui.MoneyBarChart($"Revenue by hour — {Fmt.Date(day)}", hours));
        Note();
        Ui.Pause();
    }

    private void Weekly()
    {
        var choice = Ui.Choose("Which week?", new[] { "This week", "Last week", "Week containing a date", Ui.BackLabel });
        if (choice == Ui.BackLabel) return;
        var anchor = choice switch
        {
            "Last week" => DateTime.Today.AddDays(-7),
            "Week containing a date" => Ui.AskDate("Any date in the week", DateTime.Today),
            _ => DateTime.Today
        };
        var monday = anchor.Date.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
        var days = Sys.Reports.RevenueByDay(Session, _filter.ForRange(monday, monday.AddDays(6)));

        Header("Weekly Revenue Report", $"{Fmt.Date(monday)} - {Fmt.Date(monday.AddDays(6))}");
        ShowFilterLine(includeDates: false);
        AnsiConsole.Write(Ui.MoneyBarChart("Revenue per day", days.Select(d => (d.Day.ToString("dddd"), d.Amount))));
        AnsiConsole.WriteLine();
        var elapsed = days.Where(d => d.Day <= DateTime.Today).DefaultIfEmpty(days[0]).ToList();
        var best = days.MaxBy(d => d.Amount);
        var worst = elapsed.MinBy(d => d.Amount);
        Ui.Cards(
            Ui.StatCard("Weekly Total", Fmt.Money(days.Sum(d => d.Amount)), Theme.Success),
            Ui.StatCard("Highest Day", $"{best.Day:dddd} · {Fmt.Money(best.Amount)}", Theme.Accent),
            Ui.StatCard("Lowest Day", $"{worst.Day:dddd} · {Fmt.Money(worst.Amount)}", Theme.Warning),
            Ui.StatCard("Daily Average", Fmt.Money(Math.Round(elapsed.Average(d => d.Amount), 2))));
        if (monday.AddDays(6) > DateTime.Today) AnsiConsole.MarkupLine("[grey]Lowest day and average only include days up to today.[/]");
        Note();
        Ui.Pause();
    }

    private void Monthly()
    {
        var choice = Ui.Choose("Which month?", new[] { "This month", "Last month", "Choose month", Ui.BackLabel });
        if (choice == Ui.BackLabel) return;
        var today = DateTime.Today;
        var month = choice switch
        {
            "Last month" => new DateTime(today.Year, today.Month, 1).AddMonths(-1),
            "Choose month" => new DateTime(Ui.AskInt("Year", 2000, 2100, today.Year), Ui.AskInt("Month (1-12)", 1, 12, today.Month), 1),
            _ => new DateTime(today.Year, today.Month, 1)
        };
        var end = month.AddMonths(1).AddDays(-1);
        var days = Sys.Reports.RevenueByDay(Session, _filter.ForRange(month, end));
        var elapsed = days.Where(d => d.Day <= today).ToList();

        Header("Monthly Revenue Report", month.ToString("MMMM yyyy", CultureInfo.InvariantCulture));
        ShowFilterLine(includeDates: false);
        AnsiConsole.Write(Ui.MoneyBarChart($"Daily revenue — {month:MMMM yyyy}", days.Select(d => (d.Day.ToString("ddd dd"), d.Amount)), 80));
        AnsiConsole.WriteLine();

        var calendar = new Spectre.Console.Calendar(month.Year, month.Month)
        {
            HighlightStyle = Style.Parse("bold green"),
            HeaderStyle = Style.Parse("bold aqua"),
            Border = TableBorder.Rounded,
            BorderStyle = Theme.Border
        };
        foreach (var d in days.Where(d => d.Amount > 0)) calendar.AddCalendarEvent(d.Day.Year, d.Day.Month, d.Day.Day);
        var best = days.MaxBy(d => d.Amount);
        var summary = Ui.InfoPanel("Summary", new[]
        {
            ("Total Revenue", $"[bold green]{Fmt.Money(days.Sum(d => d.Amount))}[/]"),
            ("Average Daily", Fmt.Money(elapsed.Count == 0 ? 0 : Math.Round(elapsed.Average(d => d.Amount), 2))),
            ("Best Day", best.Amount > 0 ? $"{Fmt.Date(best.Day)} · {Fmt.Money(best.Amount)}" : "-"),
            ("Days with Sales", $"{days.Count(d => d.Amount > 0)} of {days.Count}"),
            ("", "[grey]Green days on the calendar had sales.[/]")
        }, Theme.Success);
        AnsiConsole.Write(new Columns(calendar, summary) { Expand = false });
        Note();
        Ui.Pause();
    }

    private void Yearly()
    {
        int year = Ui.AskInt("Year", 2000, 2100, DateTime.Today.Year);
        var months = Sys.Reports.RevenueByMonth(Session, year, _filter);
        var names = CultureInfo.InvariantCulture.DateTimeFormat.AbbreviatedMonthNames;

        Header("Yearly Revenue Report", year.ToString());
        ShowFilterLine(includeDates: false);
        AnsiConsole.Write(Ui.MoneyBarChart($"Monthly revenue — {year}", months.Select((m, i) => (names[i], m))));
        AnsiConsole.WriteLine();

        int lastMonth = year == DateTime.Today.Year ? DateTime.Today.Month : 12;
        var counted = months.Take(lastMonth).Select((m, i) => (Month: i, Amount: m)).ToList();
        var best = counted.MaxBy(m => m.Amount);
        var worst = counted.MinBy(m => m.Amount);
        Ui.Cards(
            Ui.StatCard("Annual Revenue", Fmt.Money(months.Sum()), Theme.Success),
            Ui.StatCard("Best Month", $"{names[best.Month]} · {Fmt.Money(best.Amount)}", Theme.Accent),
            Ui.StatCard("Lowest Month", $"{names[worst.Month]} · {Fmt.Money(worst.Amount)}", Theme.Warning),
            Ui.StatCard("Monthly Average", Fmt.Money(Math.Round(counted.Average(m => m.Amount), 2))));
        if (year == DateTime.Today.Year) AnsiConsole.MarkupLine("[grey]Lowest month and average only include months that have started.[/]");
        Note();
        Ui.Pause();
    }

    // ----- Group reports -----

    private void ByBranch()
    {
        var totals = Sys.Reports.RevenueByBranch(Session, _filter);
        Header("Revenue by Branch");
        ShowFilterLine();
        if (totals.Count == 0) { Ui.Empty("No branches yet."); Ui.Pause(); return; }
        AnsiConsole.Write(Ui.MoneyBarChart("Revenue by branch", totals.Select(t => (t.Label, t.Amount))));
        AnsiConsole.WriteLine();
        AnsiConsole.Write(GroupTable("Branch", totals));
        Note();
        Ui.Pause();
    }

    private void ByBarber()
    {
        var totals = Sys.Reports.RevenueByBarber(Session, _filter);
        Header("Revenue by Barber");
        ShowFilterLine();
        if (totals.Count == 0) { Ui.Empty("No paid transactions match these filters."); Ui.Pause(); return; }
        AnsiConsole.Write(Ui.MoneyBarChart("Completed service revenue by barber", totals.Take(15).Select(t => (t.Label, t.Amount))));
        AnsiConsole.WriteLine();
        AnsiConsole.Write(GroupTable("Barber", totals));
        AnsiConsole.MarkupLine("[grey]This is revenue handled by each barber, not their earnings.[/]");
        Note();
        Ui.Pause();
    }

    private void PopularServices()
    {
        var services = Sys.Reports.ServicePopularity(Session, _filter);
        var categories = Sys.Reports.ServicePopularity(Session, _filter, byCategory: true);
        Header("Most Popular Services");
        ShowFilterLine();
        if (services.Count == 0) { Ui.Empty("No paid services match these filters."); Ui.Pause(); return; }

        var chart = new BarChart().Width(Math.Min(80, Math.Max(40, AnsiConsole.Profile.Width - 4)))
            .Label("[bold aqua]Times purchased (top 10)[/]").CenterLabel();
        int i = 0;
        foreach (var s in services.Take(10)) chart.AddItem(Esc(s.Label), s.Count, Theme.ChartColors[i++ % Theme.ChartColors.Length]);
        AnsiConsole.Write(chart);
        AnsiConsole.WriteLine();
        AnsiConsole.MarkupLine("[bold]Share of services sold by category[/]");
        AnsiConsole.Write(Ui.Breakdown(categories.Select(c => (c.Label, (double)c.Count)), money: false));
        AnsiConsole.WriteLine();

        var table = Ui.NewTable("#", "Service", ">Times Sold", ">Gross Sales");
        int rank = 1;
        foreach (var s in services.Take(15)) table.AddRow(rank++.ToString(), Esc(s.Label), s.Count.ToString(), Fmt.Money(s.Amount));
        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine("[grey]Gross sales use each transaction's recorded price before discounts.[/]");
        Ui.Pause();
    }

    private void PaymentMethods()
    {
        var methods = Sys.Reports.PaymentMethodSummary(Session, _filter);
        var refunds = Sys.Reports.RefundsAndVoids(Session, _filter);
        Header("Payment Method Summary");
        ShowFilterLine();
        decimal total = methods.Sum(m => m.Amount);
        if (total == 0) { Ui.Empty("No paid transactions match these filters."); Ui.Pause(); return; }

        AnsiConsole.Write(Ui.Breakdown(methods.Select(m => (m.Label, (double)m.Amount)), money: true));
        AnsiConsole.WriteLine();
        var table = Ui.NewTable("Method", ">Transactions", ">Amount", ">Share");
        foreach (var m in methods)
            table.AddRow(m.Label, m.Count.ToString(), Fmt.Money(m.Amount), $"{(total == 0 ? 0 : m.Amount / total * 100):0.0}%");
        table.AddRow("[bold]Total[/]", $"[bold]{methods.Sum(m => m.Count)}[/]", $"[bold green]{Fmt.Money(total)}[/]", "[bold]100%[/]");
        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine($"\n[bold]Refunded:[/] {refunds.Count} ({Fmt.Money(refunds.Amount)})   [bold]Voided bills:[/] {refunds.Voided}");
        Note();
        Ui.Pause();
    }

    private void ChartsDashboard()
    {
        var today = DateTime.Today;
        var last7 = Sys.Reports.RevenueByDay(Session, _filter.ForRange(today.AddDays(-6), today));
        var monthStarts = Enumerable.Range(0, 6).Select(i => new DateTime(today.Year, today.Month, 1).AddMonths(i - 5)).ToList();
        var last6Months = monthStarts.Select(m => (m.ToString("MMM yyyy"),
            Sys.Reports.GetRevenue(Session, _filter.ForRange(m, m.AddMonths(1).AddDays(-1))).Sum(r => r.Amount))).ToList();
        var methods = Sys.Reports.PaymentMethodSummary(Session, _filter);
        var categories = Sys.Reports.ServicePopularity(Session, _filter, byCategory: true);

        Header("Revenue Charts and Graphs");
        ShowFilterLine();
        AnsiConsole.Write(Ui.MoneyBarChart("Last 7 days", last7.Select(d => (d.Day.ToString("ddd MM/dd"), d.Amount))));
        AnsiConsole.WriteLine();
        AnsiConsole.Write(Ui.MoneyBarChart("Last 6 months", last6Months));
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[bold aqua]Payment methods (selected period)[/]") { Style = Theme.Border });
        AnsiConsole.Write(Ui.Breakdown(methods.Select(m => (m.Label, (double)m.Amount)), money: true));
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule("[bold aqua]Sales by category (selected period, gross)[/]") { Style = Theme.Border });
        AnsiConsole.Write(Ui.Breakdown(categories.Select(c => (c.Label, (double)c.Amount)), money: true));
        Note();
        Ui.Pause();
    }

    private static Table GroupTable(string label, IReadOnlyList<GroupTotal> totals)
    {
        decimal sum = totals.Sum(t => t.Amount);
        var table = Ui.NewTable(label, ">Transactions", ">Revenue", ">Share");
        foreach (var t in totals)
            table.AddRow(Ui.Esc(t.Label), t.Count.ToString(), Fmt.Money(t.Amount), $"{(sum == 0 ? 0 : t.Amount / sum * 100):0.0}%");
        table.AddRow("[bold]Total[/]", $"[bold]{totals.Sum(t => t.Count)}[/]", $"[bold green]{Fmt.Money(sum)}[/]", "[bold]100%[/]");
        return table;
    }

    // ----- Filters -----

    private void EditFilters() => Ui.MenuLoop(() => { Header("Report Filters"); ShowFilterLine(); }, "Done",
        ("Date Range", () =>
        {
            var period = PerformanceScreen.AskPeriod();
            if (period != null) _filter = _filter.ForRange(period.Value.From, period.Value.To);
        }),
        ("Branch", () =>
        {
            if (!Session.IsOwner) throw new UnauthorizedAccessException("Branch managers can only report on their own branch.");
            var branch = Ui.Select("Branch filter", Sys.Branches.GetAll(Session), b => Esc(b.Name));
            _filter = _filter with { BranchId = branch?.Id, BarberId = null };
        }),
        ("Barber", () =>
        {
            var barbers = Data.Employees.OfType<Barber>().Where(b => _filter.BranchId == null || b.BranchId == _filter.BranchId).ToList();
            var barber = Ui.Select("Barber filter (Back = all barbers)", barbers, b => $"{Esc(EmployeeName(b.Id))} [grey]· {Esc(BranchName(b.BranchId))}[/]");
            _filter = _filter with { BarberId = barber?.Id };
        }),
        ("Service", () =>
        {
            var service = Ui.Select("Service filter (Back = all services)", Sys.Catalog.GetCatalog(), s => $"{Esc(s.Name)} [grey]({Esc(s.Category)})[/]");
            _filter = _filter with { ServiceId = service?.Id };
        }),
        ("Payment Method", () =>
        {
            _filter = _filter with { Method = Ui.SelectEnum("Payment method filter (Back = all)", Enum.GetValues<PaymentMethod>(), m => m.Label()) };
        }),
        ("Clear All Filters", () => _filter = Sys.Reports.ApplyScope(Session, ReportFilter.LastDays(30))));
}
