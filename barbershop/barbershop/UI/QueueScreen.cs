using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Queue management for one branch (branch manager, receptionist, owner).</summary>
public class QueueScreen : ScreenBase
{
    private readonly string _branchId;

    public QueueScreen(BarbershopSystem sys, Session session, string crumb, string branchId) : base(sys, session, crumb + " › Queue")
    {
        _branchId = branchId;
    }

    private string Title => $"Queue Management — {BranchName(_branchId)}";

    public void Run() => Ui.MenuLoop(() => { Header(Title); RenderSummaryCards(); }, "Back",
        ("View Current Queue", ShowCurrentQueue),
        ("Add Customer to Queue", AddCustomer),
        ("Assign / Reassign Barber", AssignBarber),
        ("Auto-Assign Barber", AutoAssign),
        ("Change Queue Position", ChangePosition),
        ("Edit Queue Services", EditServices),
        ("Skip Customer", Skip),
        ("Cancel Queue Entry", Cancel),
        ("View Completed Queue", ShowCompleted),
        ("View Skipped & Cancelled", ShowSkippedAndCancelled),
        ("Search Queue Number", SearchNumber),
        ("Queue History", ShowHistory),
        ("View Available Barbers", ShowBarbers));

    private void RenderSummaryCards()
    {
        var queue = Sys.Queue.GetCurrentQueue(Session, _branchId);
        int available = Sys.Employees.GetAssignableBarbers(_branchId).Count;
        Ui.Cards(
            Ui.StatCard("Waiting", queue.Count(q => q.Status.IsWaitingForService()).ToString(), Theme.Warning),
            Ui.StatCard("In Service", queue.Count(q => q.Status == QueueStatus.InService).ToString(), "orange1"),
            Ui.StatCard("Awaiting Payment", queue.Count(q => q.Status == QueueStatus.Completed).ToString(), Theme.Success),
            Ui.StatCard("Barbers Available", available.ToString(), available > 0 ? Theme.Accent : Theme.Error));
    }

    public void ShowCurrentQueue()
    {
        var queue = Sys.Queue.GetCurrentQueue(Session, _branchId);
        var rows = queue.Select(q =>
        {
            var position = Sys.Queue.GetPosition(q);
            var wait = q.Status.IsWaitingForService() ? Fmt.Minutes(Sys.Queue.EstimateWaitMinutes(q)) : "-";
            return new[]
            {
                $"[bold]{q.QueueNumber}[/]", Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)),
                q.BarberId == null ? "[grey]Unassigned[/]" : Esc(EmployeeName(q.BarberId)), Fmt.Status(q.Status),
                position?.ToString() ?? "-", wait
            };
        }).ToList();
        Ui.ShowPaged(() => { Header(Title); RenderSummaryCards(); },
            new[] { "Queue", "Customer", "Service", "Barber", "Status", ">Pos.", ">Est. Wait" }, rows,
            "The queue is empty. Use 'Add Customer to Queue' to start.");
    }

    /// <summary>Grouped multi-select of the services offered at a branch. Returns the chosen service IDs.</summary>
    public static List<string> PickServices(BarbershopSystem sys, string branchId, IEnumerable<string>? preselectedIds = null)
    {
        var offered = sys.Catalog.GetOffered(branchId);
        if (offered.Count == 0) throw new BusinessRuleException("This branch has no services available right now.");
        var categories = offered.Select(o => o.Service.Category).Distinct().ToList();
        var labels = offered.Select(o => $"{Ui.Esc(o.Service.Name)} [grey]{Fmt.Money(o.Price)} · {o.Service.DurationMinutes} min[/]").ToList();
        var groupOf = offered.Select(o => categories.IndexOf(o.Service.Category)).ToList();
        var preselected = preselectedIds == null ? null
            : offered.Select((o, i) => (o, i)).Where(x => preselectedIds.Contains(x.o.Service.Id)).Select(x => x.i);

        var picked = Ui.MultiSelect("Select one or more services", labels, categories, groupOf, preselected, required: true);
        return picked.Select(i => offered[i].Service.Id).ToList();
    }

    /// <summary>Shows chosen services with prices and the automatic total.</summary>
    public static void RenderServiceSummary(BarbershopSystem sys, string branchId, IReadOnlyCollection<string> serviceIds)
    {
        var offered = sys.Catalog.GetOffered(branchId).Where(o => serviceIds.Contains(o.Service.Id)).ToList();
        var table = Ui.NewTable("Service", "Category", ">Time", ">Price");
        foreach (var o in offered) table.AddRow(Ui.Esc(o.Service.Name), Ui.Esc(o.Service.Category), $"{o.Service.DurationMinutes} min", Fmt.Money(o.Price));
        table.AddEmptyRow();
        table.AddRow("[bold]Estimated total[/]", "", $"[bold]{offered.Sum(o => o.Service.DurationMinutes)} min[/]", $"[bold green]{Fmt.Money(offered.Sum(o => o.Price))}[/]");
        AnsiConsole.Write(table);
    }

    public void AddCustomer()
    {
        Header("Add Customer to Queue", BranchName(_branchId));
        var branch = Sys.Branches.GetAccessible(Session, _branchId);
        if (!branch.IsActive) throw new BusinessRuleException($"{branch.Name} is inactive and not accepting customers.");

        var customers = new CustomerScreen(Sys, Session, Crumb);
        var how = Ui.Choose("Customer", new[] { "Search existing customer", "Register new customer", Ui.BackLabel });
        if (how == Ui.BackLabel) return;
        var customer = how == "Register new customer" ? customers.Register() : customers.PickCustomer();
        if (customer == null) return;
        if (Sys.Queue.GetOpenEntryForCustomer(customer.Id) is { } open)
            throw new BusinessRuleException($"{customer.FullName} is already in the queue as {open.QueueNumber} at {BranchName(open.BranchId)}.");

        Header("Add Customer to Queue", BranchName(_branchId));
        AnsiConsole.MarkupLine($"Customer: [bold]{Esc(customer.FullName)}[/] [grey]({customer.Id})[/]\n");
        var serviceIds = PickServices(Sys, _branchId);
        RenderServiceSummary(Sys, _branchId, serviceIds);

        string? barberId = null;
        bool auto = false;
        var assignment = Ui.Choose("Barber assignment", new[] { "Auto-assign an available barber", "Choose a barber", "Leave unassigned for now" });
        if (assignment.StartsWith("Auto")) auto = true;
        else if (assignment.StartsWith("Choose"))
        {
            var barber = PickAvailableBarber();
            if (barber == null) Ui.Warning("No barber chosen. The customer will wait unassigned.");
            barberId = barber?.Id;
        }

        if (!Ui.Confirm($"Add {customer.FullName} to the queue?", true)) throw new InputCancelledException();
        var entry = Sys.Queue.AddToQueue(Session, _branchId, customer.Id, serviceIds, barberId, auto);
        ShowTicket(entry);
    }

    private void ShowTicket(QueueEntry entry)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(Ui.InfoPanel($"Queue Number {entry.QueueNumber}", new[]
        {
            ("Customer", $"[bold]{Esc(entry.CustomerName)}[/]"),
            ("Services", Esc(Sys.Queue.ServiceNames(entry))),
            ("Barber", entry.BarberId == null ? "[yellow]Unassigned (no barber available yet)[/]" : Esc(EmployeeName(entry.BarberId))),
            ("Status", Fmt.Status(entry.Status)),
            ("Position", Sys.Queue.GetPosition(entry)?.ToString() ?? "-"),
            ("Est. Wait", Fmt.Minutes(Sys.Queue.EstimateWaitMinutes(entry))),
            ("Est. Total", Fmt.Money(Sys.Queue.EstimatedTotal(entry)))
        }, Theme.Success));
        Ui.Success($"{entry.CustomerName} is now in the queue as {entry.QueueNumber}.");
        Ui.Pause();
    }

    private Barber? PickAvailableBarber()
    {
        var barbers = Sys.Employees.GetAssignableBarbers(_branchId);
        return Ui.Select("Available barbers", barbers, b =>
        {
            int waiting = Sys.Queue.GetBarberEntries(b.Id, QueueStatus.Assigned, QueueStatus.Accepted).Count;
            return $"{Esc(EmployeeName(b.Id))} [grey]· {Esc(b.Specialty)} · {waiting} waiting[/]";
        }, "No barbers are available right now (they may be busy, on break or off duty).");
    }

    private QueueEntry? PickEntry(string title, IReadOnlyList<QueueEntry> entries, string empty = "No customers are waiting.") =>
        Ui.Select(title, entries, q =>
            $"[bold]{q.QueueNumber}[/]  {Esc(q.CustomerName)} [grey]· {Esc(Sys.Queue.ServiceNames(q))} · {Esc(EmployeeName(q.BarberId))}[/]  {Fmt.Status(q.Status)}",
            empty);

    public void AssignBarber()
    {
        Header("Assign / Reassign Barber", BranchName(_branchId));
        var entry = PickEntry("Select a customer", Sys.Queue.GetWaitingLine(_branchId));
        if (entry == null) return;
        var barber = PickAvailableBarber();
        if (barber == null) return;
        Sys.Queue.AssignBarber(Session, entry, barber.Id);
        Ui.Success($"{entry.QueueNumber} {entry.CustomerName} assigned to {EmployeeName(barber.Id)}.");
        Ui.Pause();
    }

    private void AutoAssign()
    {
        Header("Auto-Assign Barber", BranchName(_branchId));
        var unassigned = Sys.Queue.GetWaitingLine(_branchId).Where(q => q.BarberId == null).ToList();
        var entry = PickEntry("Select a customer without a barber", unassigned, "Every waiting customer already has a barber.");
        if (entry == null) return;
        var barber = Sys.Queue.AutoAssign(Session, entry);
        Ui.Success($"{entry.QueueNumber} {entry.CustomerName} assigned to {EmployeeName(barber.Id)} (fewest customers waiting).");
        Ui.Pause();
    }

    private void ChangePosition()
    {
        Header("Change Queue Position", BranchName(_branchId));
        var line = Sys.Queue.GetWaitingLine(_branchId);
        var entry = Ui.Select("Select a customer to move", line,
            q => $"#{line.IndexOf(q) + 1}  [bold]{q.QueueNumber}[/] {Esc(q.CustomerName)}", "No customers are waiting.");
        if (entry == null) return;
        var position = Ui.AskInt($"New position (1-{line.Count})", 1, line.Count);
        Sys.Queue.MoveTo(Session, entry, position);
        Ui.Success($"{entry.QueueNumber} moved to position {position}.");
        Ui.Pause();
    }

    private void EditServices()
    {
        Header("Edit Queue Services", BranchName(_branchId));
        var entry = PickEntry("Select a customer", Sys.Queue.GetWaitingLine(_branchId));
        if (entry == null) return;
        var serviceIds = PickServices(Sys, _branchId, entry.ServiceIds);
        RenderServiceSummary(Sys, _branchId, serviceIds);
        if (!Ui.Confirm("Save these services?", true)) throw new InputCancelledException();
        Sys.Queue.UpdateServices(Session, entry, serviceIds);
        Ui.Success("Services updated.");
        Ui.Pause();
    }

    private void Skip()
    {
        Header("Skip Customer", BranchName(_branchId));
        var entry = PickEntry("Select a customer to skip", Sys.Queue.GetWaitingLine(_branchId));
        if (entry == null) return;
        Ui.FormHint();
        var reason = Ui.AskRequired("Reason", v => Validation.CheckText(v, 120, "Reason"));
        if (!Ui.Confirm($"Skip {entry.QueueNumber} {entry.CustomerName}?")) throw new InputCancelledException();
        Sys.Queue.Skip(Session, entry, reason);
        Ui.Success($"{entry.QueueNumber} skipped. The record is kept for reporting.");
        Ui.Pause();
    }

    private void Cancel()
    {
        Header("Cancel Queue Entry", BranchName(_branchId));
        var entry = PickEntry("Select an entry to cancel", Sys.Queue.GetWaitingLine(_branchId));
        if (entry == null) return;
        Ui.FormHint();
        var reason = Ui.AskRequired("Reason", v => Validation.CheckText(v, 120, "Reason"));
        if (!Ui.Confirm($"Cancel {entry.QueueNumber} {entry.CustomerName}?")) throw new InputCancelledException();
        Sys.Queue.Cancel(Session, entry, reason);
        Ui.Success($"{entry.QueueNumber} cancelled. The record is kept for reporting.");
        Ui.Pause();
    }

    private void ShowCompleted()
    {
        var entries = Sys.Queue.GetEntries(Session, _branchId, q => q.Status is QueueStatus.Completed or QueueStatus.Paid && q.CompletedAt?.Date == DateTime.Today);
        var rows = entries.Select(q => new[]
        {
            q.QueueNumber, Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)), Fmt.Time(q.StartedAt), Fmt.Time(q.CompletedAt), Fmt.Status(q.Status)
        }).ToList();
        Ui.ShowPaged(() => Header("Completed Today", BranchName(_branchId)),
            new[] { "Queue", "Customer", "Services", "Barber", "Started", "Completed", "Status" }, rows, "No services completed today yet.");
    }

    private void ShowSkippedAndCancelled()
    {
        var entries = Sys.Queue.GetEntries(Session, _branchId, q => q.Status is QueueStatus.Skipped or QueueStatus.Cancelled);
        var rows = entries.Select(q => new[]
        {
            Fmt.Date(q.BusinessDate), q.QueueNumber, Esc(q.CustomerName), Fmt.Status(q.Status), Fmt.Time(q.ClosedAt), Esc(q.CloseReason ?? "-")
        }).ToList();
        Ui.ShowPaged(() => Header("Skipped & Cancelled", BranchName(_branchId)),
            new[] { "Date", "Queue", "Customer", "Status", "Time", "Reason" }, rows, "No skipped or cancelled entries.");
    }

    private void SearchNumber()
    {
        Header("Search Queue Number", BranchName(_branchId));
        Ui.FormHint();
        var number = Ui.AskRequired("Queue number (e.g. Q005 or 5)");
        var date = Ui.AskDate("Business date", DateTime.Today);
        var entry = Sys.Queue.FindByNumber(Session, _branchId, number, date)
                    ?? throw new BusinessRuleException($"No queue entry {number.ToUpperInvariant()} on {Fmt.Date(date)}.");
        ShowEntryDetails(entry);
    }

    private void ShowEntryDetails(QueueEntry entry)
    {
        Header($"Queue {entry.QueueNumber}", BranchName(_branchId));
        AnsiConsole.Write(Ui.InfoPanel($"{entry.QueueNumber} · {Fmt.Date(entry.BusinessDate)}", new[]
        {
            ("Customer", $"[bold]{Esc(entry.CustomerName)}[/] [grey]({entry.CustomerId})[/]"),
            ("Services", Esc(Sys.Queue.ServiceNames(entry))),
            ("Barber", Esc(EmployeeName(entry.BarberId))),
            ("Status", Fmt.Status(entry.Status)),
            ("Joined", Fmt.DateAndTime(entry.CreatedAt)),
            ("Assigned", Fmt.Time(entry.AssignedAt)),
            ("Accepted", Fmt.Time(entry.AcceptedAt)),
            ("Started", Fmt.Time(entry.StartedAt)),
            ("Completed", Fmt.Time(entry.CompletedAt)),
            ("Closed", entry.ClosedAt.HasValue ? $"{Fmt.Time(entry.ClosedAt)} — {Esc(entry.CloseReason)}" : "-"),
            ("Transaction", entry.TransactionId ?? "-"),
            ("Est. Wait", entry.Status.IsWaitingForService() ? Fmt.Minutes(Sys.Queue.EstimateWaitMinutes(entry)) : "-")
        }));
        Ui.Pause();
    }

    private void ShowHistory()
    {
        Header("Queue History", BranchName(_branchId));
        var date = Ui.AskDate("Show queue for date", DateTime.Today);
        var entries = Sys.Queue.GetEntries(Session, _branchId, q => q.BusinessDate == date).OrderBy(q => q.QueueNumber).ToList();
        var rows = entries.Select(q => new[]
        {
            q.QueueNumber, Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)), Fmt.Time(q.CreatedAt), Fmt.Status(q.Status)
        }).ToList();
        Ui.ShowPaged(() => Header($"Queue History — {Fmt.Date(date)}", BranchName(_branchId)),
            new[] { "Queue", "Customer", "Services", "Barber", "Joined", "Status" }, rows, "No queue entries on that date.");
    }

    public void ShowBarbers()
    {
        Header("Barbers", BranchName(_branchId));
        var barbers = Sys.Employees.GetBarbers(Session, _branchId);
        if (barbers.Count == 0)
        {
            Ui.Empty("This branch has no barbers yet.");
            Ui.Pause();
            return;
        }
        var table = Ui.NewTable("Barber", "Specialty", "Availability", "Current Customer", ">Waiting", "Clocked In");
        foreach (var b in barbers)
        {
            var user = Sys.Employees.UserOf(b);
            var current = Sys.Queue.GetBarberEntries(b.Id, QueueStatus.InService).FirstOrDefault();
            int waiting = Sys.Queue.GetBarberEntries(b.Id, QueueStatus.Assigned, QueueStatus.Accepted).Count;
            var clock = Sys.Attendance.GetOpenRecord(b.Id);
            table.AddRow($"{Esc(user.FullName)}{(user.IsActive ? "" : " [red](inactive)[/]")}", Esc(b.Specialty), Fmt.Status(b.Availability),
                current == null ? "[grey]-[/]" : $"{current.QueueNumber} {Esc(current.CustomerName)}", waiting.ToString(),
                clock == null ? "[grey]No[/]" : $"[green]{Fmt.Time(clock.ClockIn)}[/]");
        }
        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine("\n[grey]Only Available barbers can receive new customers.[/]");
        Ui.Pause();
    }
}
