using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Opens the dashboard that matches the logged-in user's role.</summary>
public static class DashboardRouter
{
    public static void Open(BarbershopSystem sys, Session session)
    {
        bool needsBranch = session.Role is not (UserRole.BusinessOwner or UserRole.Customer);
        if (needsBranch && sys.Branches.Find(session.BranchId) == null)
        {
            new UnassignedDashboard(sys, session).Run();
            return;
        }

        switch (session.Role)
        {
            case UserRole.BusinessOwner: new OwnerDashboard(sys, session).Run(); break;
            case UserRole.BranchManager: new ManagerDashboard(sys, session).Run(); break;
            case UserRole.Receptionist: new ReceptionistDashboard(sys, session).Run(); break;
            case UserRole.Cashier: new CashierDashboard(sys, session).Run(); break;
            case UserRole.Barber: new BarberDashboard(sys, session).Run(); break;
            case UserRole.Customer: new CustomerDashboard(sys, session).Run(); break;
        }
    }
}

public class OwnerDashboard : ScreenBase
{
    public OwnerDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Owner") { }

    public void Run() => Ui.MenuLoop(RenderHeader, "Logout",
        ("Branch Management", () => new BranchScreen(Sys, Session, Crumb).Run()),
        ("Employee Management", () => new EmployeeScreen(Sys, Session, Crumb).Run()),
        ("Services Management", () => new ServiceScreen(Sys, Session, Crumb).RunOwner()),
        ("Sales & Revenue Reports", () => new ReportScreen(Sys, Session, Crumb).Run()),
        ("Customer Records", () => new CustomerScreen(Sys, Session, Crumb).Run()),
        ("Transaction History", () => new BillingScreen(Sys, Session, Crumb, null).RunOwnerHistory()),
        ("System Settings", () => new SettingsScreen(Sys, Session, Crumb).RunOwner()),
        ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));

    private void RenderHeader()
    {
        Header("Owner Dashboard");
        AnsiConsole.MarkupLine($"Welcome, [bold aqua]{Esc(Session.User.FullName)}[/]! [grey](Business Owner)[/]\n");
        var o = Sys.Reports.GetOverview(Session);
        Ui.Cards(
            Ui.StatCard("Total Branches", $"{o.Branches} ({o.ActiveBranches} active)"),
            Ui.StatCard("Active Employees", o.ActiveEmployees.ToString(), Theme.Accent),
            Ui.StatCard("Customers Today", o.CustomersToday.ToString(), Theme.Warning),
            Ui.StatCard("Waiting Now", o.WaitingNow.ToString(), Theme.Warning),
            Ui.StatCard("Total Revenue Today", Fmt.Money(o.RevenueToday), Theme.Success));
        if (Data.Branches.Count == 0)
            Ui.Info("Start by creating a branch in Branch Management, or load demo data from System Settings.");
        AnsiConsole.WriteLine();
    }
}

public class ManagerDashboard : ScreenBase
{
    private readonly string _branchId;

    public ManagerDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Branch Manager")
    {
        _branchId = session.BranchId!;
    }

    public void Run() => Ui.MenuLoop(RenderHeader, "Logout",
        ("Branch Overview", () => BranchScreen.ShowDashboard(Sys, Session, Sys.Branches.GetAccessible(Session, _branchId), Crumb)),
        ("Queue Management", () => new QueueScreen(Sys, Session, Crumb, _branchId).Run()),
        ("Employee Management", () => new EmployeeScreen(Sys, Session, Crumb).Run()),
        ("Services Management", () => new ServiceScreen(Sys, Session, Crumb).RunBranch()),
        ("Customer Management", () => new CustomerScreen(Sys, Session, Crumb).Run()),
        ("Billing & Transactions", () => new BillingScreen(Sys, Session, Crumb, _branchId).RunManagerMenu()),
        ("Sales & Revenue Reports", () => new ReportScreen(Sys, Session, Crumb).Run()),
        ("Barber Performance", () => new PerformanceScreen(Sys, Session, Crumb).Run()),
        ("Branch Settings", () => new SettingsScreen(Sys, Session, Crumb).RunBranchSettings()),
        ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));

    private void RenderHeader()
    {
        Header("Branch Manager Dashboard");
        var branch = Sys.Branches.Find(_branchId)!;
        AnsiConsole.MarkupLine($"Branch: [bold aqua]{Esc(branch.Name)}[/] {(branch.IsActive ? "" : "[red](inactive)[/]")}");
        AnsiConsole.MarkupLine($"Manager: [bold]{Esc(Session.User.FullName)}[/]\n");
        var s = Sys.Branches.GetSnapshot(branch);
        Ui.Cards(
            Ui.StatCard("Customers in Queue", s.CustomersInQueue.ToString(), Theme.Warning),
            Ui.StatCard("Served Today", s.ServedToday.ToString(), Theme.Accent),
            Ui.StatCard("Sales Today", Fmt.Money(s.SalesToday), Theme.Success),
            Ui.StatCard("Active Staff", s.ActiveStaff.ToString()),
            Ui.StatCard("Unpaid Bills", Sys.Billing.GetPending(Session, _branchId).Count.ToString(), Theme.Warning));
        AnsiConsole.WriteLine();
    }
}

public class ReceptionistDashboard : ScreenBase
{
    private readonly string _branchId;

    public ReceptionistDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Receptionist")
    {
        _branchId = session.BranchId!;
    }

    public void Run()
    {
        var queue = new QueueScreen(Sys, Session, Crumb, _branchId);
        var customers = new CustomerScreen(Sys, Session, Crumb);
        Ui.MenuLoop(RenderHeader, "Logout",
            ("Register New Customer", () => customers.Register()),
            ("Search Existing Customer", customers.SearchAndShow),
            ("Add Customer to Queue", queue.AddCustomer),
            ("View Queue", queue.Run),
            ("Assign Barber", queue.AssignBarber),
            ("View Available Barbers", queue.ShowBarbers),
            ("View Customer Information", ViewCustomerInfo),
            ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));
    }

    private void ViewCustomerInfo()
    {
        var customers = new CustomerScreen(Sys, Session, Crumb);
        Header("Customer Information");
        var customer = customers.PickCustomer();
        if (customer == null) return;
        var choice = Ui.Choose("Show", new[] { "Profile", "Service History", Ui.BackLabel });
        if (choice == "Profile") customers.ShowProfile(customer);
        else if (choice == "Service History") customers.ShowServiceHistory(customer);
    }

    private void RenderHeader()
    {
        Header("Receptionist Dashboard");
        AnsiConsole.MarkupLine($"Branch: [bold aqua]{Esc(BranchName(_branchId))}[/]   Welcome, [bold]{Esc(Session.User.FullName)}[/]!\n");
        var queue = Sys.Queue.GetCurrentQueue(Session, _branchId);
        Ui.Cards(
            Ui.StatCard("Waiting", queue.Count(q => q.Status.IsWaitingForService()).ToString(), Theme.Warning),
            Ui.StatCard("Unassigned", queue.Count(q => q.Status == QueueStatus.Waiting).ToString(), Theme.Error),
            Ui.StatCard("In Service", queue.Count(q => q.Status == QueueStatus.InService).ToString(), "orange1"),
            Ui.StatCard("Barbers Available", Sys.Employees.GetAssignableBarbers(_branchId).Count.ToString(), Theme.Success));
        AnsiConsole.WriteLine();
    }
}

public class CashierDashboard : ScreenBase
{
    private readonly string _branchId;

    public CashierDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Cashier")
    {
        _branchId = session.BranchId!;
    }

    public void Run()
    {
        var billing = new BillingScreen(Sys, Session, Crumb, _branchId);
        Ui.MenuLoop(RenderHeader, "Logout",
            ("View Completed Services", billing.ShowCompletedServices),
            ("Create Customer Bill", billing.CreateBill),
            ("View Pending Payments", billing.ShowPending),
            ("Process Payment", billing.ProcessPayment),
            ("View Transaction History", () => billing.ShowTransactions(Sys.Billing.GetTransactions(Session), "Transaction History")),
            ("Search Transaction", billing.SearchTransaction),
            ("Print Receipt", billing.PrintReceipt),
            ("Void / Refund Transaction", billing.VoidOrRefund),
            ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));
    }

    private void RenderHeader()
    {
        Header("Cashier Dashboard");
        AnsiConsole.MarkupLine($"Branch: [bold aqua]{Esc(BranchName(_branchId))}[/]   Welcome, [bold]{Esc(Session.User.FullName)}[/]!\n");
        var paidToday = Sys.Billing.GetTransactions(Session).Where(t => t.Status == PaymentStatus.Paid && t.PaidAt?.Date == DateTime.Today).ToList();
        Ui.Cards(
            Ui.StatCard("Awaiting a Bill", Sys.Billing.GetBillableEntries(Session, _branchId).Count.ToString(), Theme.Warning),
            Ui.StatCard("Unpaid Bills", Sys.Billing.GetPending(Session, _branchId).Count.ToString(), Theme.Warning),
            Ui.StatCard("Paid Today", paidToday.Count.ToString(), Theme.Accent),
            Ui.StatCard("Collected Today", Fmt.Money(paidToday.Sum(t => t.Total)), Theme.Success));
        AnsiConsole.WriteLine();
    }
}

public class BarberDashboard : ScreenBase
{
    private readonly Barber _barber;

    public BarberDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Barber")
    {
        _barber = session.Employee as Barber ?? throw new BusinessRuleException("This account has no barber profile.");
    }

    public void Run() => Ui.MenuLoop(RenderHeader, "Logout",
        ("My Current Customer", CurrentCustomer),
        ("View Assigned Queue", AssignedQueue),
        ("Accept Customer", Accept),
        ("Start Service", Start),
        ("Complete Service", Complete),
        ("View Service History", History),
        ("My Daily Performance", () => new PerformanceScreen(Sys, Session, Crumb).ShowBarber(_barber, DateTime.Today, DateTime.Today, "Today")),
        ("My Schedule", Schedule),
        ("Set Availability", SetAvailability),
        ("Clock In / Clock Out", () => new AccountScreen(Sys, Session, Crumb).ClockInOut()),
        ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));

    private void RenderHeader()
    {
        Header("Barber Dashboard");
        AnsiConsole.MarkupLine($"Welcome, [bold aqua]{Esc(Session.User.FullName)}[/]!   Branch: [bold]{Esc(BranchName(_barber.BranchId))}[/]");
        var clock = Sys.Attendance.GetOpenRecord(_barber.Id);
        AnsiConsole.MarkupLine($"Status: {Fmt.Status(_barber.Availability)}   {(clock == null ? "[grey]Not clocked in[/]" : $"[grey]Clocked in at {Fmt.Time(clock.ClockIn)}[/]")}\n");
        var current = Sys.Queue.GetBarberEntries(_barber.Id, QueueStatus.InService).FirstOrDefault();
        var p = Sys.Reports.GetBarberPerformance(Session, _barber, DateTime.Today, DateTime.Today);
        Ui.Cards(
            Ui.StatCard("Now Serving", current == null ? "-" : $"{current.QueueNumber} {current.CustomerName}", "orange1"),
            Ui.StatCard("Waiting for Me", Sys.Queue.GetBarberEntries(_barber.Id, QueueStatus.Assigned, QueueStatus.Accepted).Count.ToString(), Theme.Warning),
            Ui.StatCard("Done Today", p.CustomersServed.ToString(), Theme.Success),
            Ui.StatCard("Revenue Today", Fmt.Money(p.Revenue), Theme.Accent));
        if (clock == null || _barber.Availability == BarberAvailability.OffDuty)
            Ui.Info("Clock in (or set yourself Available) to receive customers.");
        AnsiConsole.WriteLine();
    }

    private QueueEntry? Pick(string title, params QueueStatus[] statuses) =>
        Ui.Select(title, Sys.Queue.GetBarberEntries(_barber.Id, statuses),
            q => $"[bold]{q.QueueNumber}[/]  {Esc(q.CustomerName)} [grey]· {Esc(Sys.Queue.ServiceNames(q))} · {Sys.Queue.TotalDuration(q)} min[/]  {Fmt.Status(q.Status)}",
            "No customers in that state right now.");

    private void CurrentCustomer()
    {
        Header("My Current Customer");
        var entry = Sys.Queue.GetBarberEntries(_barber.Id, QueueStatus.InService).FirstOrDefault()
                    ?? Sys.Queue.GetBarberEntries(_barber.Id, QueueStatus.Accepted).FirstOrDefault();
        if (entry == null)
        {
            Ui.Empty("You have no customer in progress. Accept an assigned customer first.");
            Ui.Pause();
            return;
        }
        var services = entry.ServiceIds.Select(id => Sys.Catalog.Find(id)).Where(s => s != null).ToList();
        var table = Ui.NewTable("Requested Service", "Category", ">Time");
        foreach (var s in services) table.AddRow(Esc(s!.Name), Esc(s.Category), $"{s.DurationMinutes} min");
        AnsiConsole.Write(Ui.InfoPanel($"{entry.QueueNumber} · {entry.CustomerName}", new[]
        {
            ("Status", Fmt.Status(entry.Status)),
            ("Started", Fmt.Time(entry.StartedAt)),
            ("Expected Time", $"{Sys.Queue.TotalDuration(entry)} min")
        }, "orange1"));
        AnsiConsole.Write(table);
        Ui.Pause();
    }

    private void AssignedQueue()
    {
        var entries = Sys.Queue.GetBarberEntries(_barber.Id, QueueStatus.InService, QueueStatus.Accepted, QueueStatus.Assigned);
        var rows = entries.Select(q => new[]
        {
            $"[bold]{q.QueueNumber}[/]", Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)), $"{Sys.Queue.TotalDuration(q)} min", Fmt.Status(q.Status),
            Fmt.Time(q.AssignedAt)
        }).ToList();
        Ui.ShowPaged(() => Header("My Assigned Queue"), new[] { "Queue", "Customer", "Services", ">Time", "Status", "Assigned" }, rows,
            "No customers are assigned to you right now.");
    }

    private void Accept()
    {
        Header("Accept Customer");
        var entry = Pick("Select an assigned customer", QueueStatus.Assigned);
        if (entry == null) return;
        Sys.Queue.Accept(Session, entry);
        Ui.Success($"You accepted {entry.QueueNumber} {entry.CustomerName}. Start the service when they are seated.");
        Ui.Pause();
    }

    private void Start()
    {
        Header("Start Service");
        var entry = Pick("Select an accepted customer", QueueStatus.Accepted);
        if (entry == null) return;
        Sys.Queue.StartService(Session, entry);
        Ui.Success($"Service started for {entry.CustomerName}: {Sys.Queue.ServiceNames(entry)}. You are now marked Busy.");
        Ui.Pause();
    }

    private void Complete()
    {
        Header("Complete Service");
        var entry = Pick("Select the service in progress", QueueStatus.InService);
        if (entry == null) return;
        if (!Ui.Confirm($"Mark {entry.QueueNumber} {entry.CustomerName} as completed?", true)) throw new InputCancelledException();
        Sys.Queue.CompleteService(Session, entry);
        Ui.Success("Service completed. The cashier can now bill the customer. You are Available again.");
        Ui.Pause();
    }

    private void History()
    {
        var entries = Data.Queue.Where(q => q.BarberId == _barber.Id && q.Status is QueueStatus.Completed or QueueStatus.Paid)
            .OrderByDescending(q => q.CompletedAt).ToList();
        var rows = entries.Select(q => new[]
        {
            Fmt.DateAndTime(q.CompletedAt), q.QueueNumber, Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)),
            q.StartedAt.HasValue && q.CompletedAt.HasValue ? Fmt.Minutes((q.CompletedAt.Value - q.StartedAt.Value).TotalMinutes) : "-", Fmt.Status(q.Status)
        }).ToList();
        Ui.ShowPaged(() => Header("My Service History"), new[] { "Completed", "Queue", "Customer", "Services", ">Duration", "Status" }, rows,
            "You have not completed any services yet.");
    }

    private void Schedule()
    {
        Header("My Schedule");
        var today = DateTime.Today;
        var calendar = new Calendar(today.Year, today.Month)
        {
            HighlightStyle = Style.Parse("bold green"),
            HeaderStyle = Style.Parse("bold aqua"),
            Border = TableBorder.Rounded,
            BorderStyle = Theme.Border
        };
        foreach (var day in Data.Attendance.Where(a => a.EmployeeId == _barber.Id && a.Date.Year == today.Year && a.Date.Month == today.Month).Select(a => a.Date).Distinct())
            calendar.AddCalendarEvent(day.Year, day.Month, day.Day);
        AnsiConsole.Write(new Columns(EmployeeScreen.ScheduleTable(_barber), calendar) { Expand = false });
        AnsiConsole.MarkupLine("[grey]Green calendar days are days you were present this month. Ask your branch manager to change your schedule.[/]");
        Ui.Pause();
    }

    private void SetAvailability()
    {
        Header("Set Availability");
        AnsiConsole.MarkupLine($"Current: {Fmt.Status(_barber.Availability)}\n");
        var choice = Ui.SelectEnum("New availability", new[] { BarberAvailability.Available, BarberAvailability.OnBreak, BarberAvailability.OffDuty }, a => a.Label());
        if (choice == null) return;
        Sys.Employees.SetAvailability(Session, _barber, choice.Value);
        Ui.Success($"You are now {choice.Value.Label()}.");
        Ui.Pause();
    }
}

public class CustomerDashboard : ScreenBase
{
    private readonly Customer _customer;

    public CustomerDashboard(BarbershopSystem sys, Session session) : base(sys, session, "Customer")
    {
        _customer = session.Customer ?? throw new BusinessRuleException("This account has no customer profile.");
    }

    public void Run() => Ui.MenuLoop(RenderHeader, "Logout",
        ("View Available Branches", ViewBranches),
        ("View Services and Prices", ViewServices),
        ("Join Queue", JoinQueue),
        ("View My Queue Status", QueueStatusScreen),
        ("Cancel Queue Entry", CancelEntry),
        ("View Queue History", History),
        ("View My Transactions", Transactions),
        ("My Profile", () => new AccountScreen(Sys, Session, Crumb).Run()));

    private void RenderHeader()
    {
        Header("Customer Dashboard");
        AnsiConsole.MarkupLine($"Welcome, [bold aqua]{Esc(_customer.FullName)}[/]!\n");
        var open = Sys.Queue.GetOpenEntryForCustomer(_customer.Id);
        if (open != null)
        {
            AnsiConsole.Write(Ui.StatCard("You are in the queue",
                $"{open.QueueNumber} at {BranchName(open.BranchId)} · {open.Status.Label()} · ~{Fmt.Minutes(Sys.Queue.EstimateWaitMinutes(open))} wait", Theme.Success));
        }
        AnsiConsole.WriteLine();
    }

    private void ViewBranches()
    {
        Header("Available Branches");
        var branches = Sys.Branches.GetActive();
        if (branches.Count == 0)
        {
            Ui.Empty("No branches are open right now.");
            Ui.Pause();
            return;
        }
        var table = Ui.NewTable("Branch", "Location", "Hours", ">Waiting", ">Services");
        foreach (var b in branches)
        {
            var s = Sys.Branches.GetSnapshot(b);
            table.AddRow($"[bold]{Esc(b.Name)}[/]", Esc(b.Location), $"{b.OpeningTime:h:mm tt} - {b.ClosingTime:h:mm tt}",
                s.CustomersInQueue.ToString(), s.AvailableServices.ToString());
        }
        AnsiConsole.Write(table);
        Ui.Pause();
    }

    private void ViewServices()
    {
        Header("Services and Prices");
        var branch = Ui.Select("Select a branch", Sys.Branches.GetActive(), b => $"{Esc(b.Name)} [grey]· {Esc(b.Location)}[/]", "No branches are open right now.");
        if (branch != null) ServiceScreen.ShowPriceList(Sys, branch.Id, Crumb);
    }

    private void JoinQueue()
    {
        Header("Join Queue");
        if (Sys.Queue.GetOpenEntryForCustomer(_customer.Id) is { } open)
            throw new BusinessRuleException($"You are already in the queue as {open.QueueNumber} at {BranchName(open.BranchId)}.");
        var branch = Ui.Select("Select a branch", Sys.Branches.GetActive(),
            b => $"{Esc(b.Name)} [grey]· {Esc(b.Location)} · {Sys.Branches.GetSnapshot(b).CustomersInQueue} waiting[/]", "No branches are open right now.");
        if (branch == null) return;

        Header("Join Queue", branch.Name);
        var serviceIds = QueueScreen.PickServices(Sys, branch.Id);
        QueueScreen.RenderServiceSummary(Sys, branch.Id, serviceIds);
        AnsiConsole.MarkupLine("[grey]Final prices are confirmed by the cashier after your service.[/]");
        if (!Ui.Confirm($"Join the queue at {branch.Name}?", true)) throw new InputCancelledException();

        var entry = Sys.Queue.AddToQueue(Session, branch.Id, _customer.Id, serviceIds, null, Data.Settings.AutoAssignBarber);
        Ui.Success($"You are in the queue! Your number is {entry.QueueNumber}.");
        ShowStatus(entry);
    }

    private void QueueStatusScreen()
    {
        Header("My Queue Status");
        var entry = Sys.Queue.GetOpenEntryForCustomer(_customer.Id)
                    ?? Data.Queue.Where(q => q.CustomerId == _customer.Id && q.BusinessDate == DateTime.Today).OrderByDescending(q => q.CreatedAt).FirstOrDefault();
        if (entry == null)
        {
            Ui.Empty("You are not in any queue today. Choose 'Join Queue' to get a number.");
            Ui.Pause();
            return;
        }
        ShowStatus(entry);
    }

    private void ShowStatus(QueueEntry entry)
    {
        var position = Sys.Queue.GetPosition(entry);
        AnsiConsole.Write(Ui.InfoPanel($"Queue Number {entry.QueueNumber}", new[]
        {
            ("Branch", Esc(BranchName(entry.BranchId))),
            ("Status", Fmt.Status(entry.Status)),
            ("Position in Line", position?.ToString() ?? "-"),
            ("Assigned Barber", entry.BarberId == null ? "[yellow]Waiting for assignment[/]" : Esc(EmployeeName(entry.BarberId))),
            ("Estimated Wait", entry.Status.IsWaitingForService() ? $"about {Fmt.Minutes(Sys.Queue.EstimateWaitMinutes(entry))}" : "-"),
            ("Services", Esc(Sys.Queue.ServiceNames(entry))),
            ("Estimated Total", Fmt.Money(Sys.Queue.EstimatedTotal(entry)))
        }, Theme.Success));
        Ui.Pause();
    }

    private void CancelEntry()
    {
        Header("Cancel Queue Entry");
        var entry = Sys.Queue.GetOpenEntryForCustomer(_customer.Id);
        if (entry == null)
        {
            Ui.Empty("You have no active queue entry.");
            Ui.Pause();
            return;
        }
        if (entry.Status is not (QueueStatus.Waiting or QueueStatus.Assigned))
            throw new BusinessRuleException("Your barber has already accepted you, so it can no longer be cancelled online. Please talk to the receptionist.");
        if (!Ui.Confirm($"Cancel {entry.QueueNumber} at {BranchName(entry.BranchId)}?")) throw new InputCancelledException();
        Sys.Queue.Cancel(Session, entry, "Cancelled by customer");
        Ui.Success("Your queue entry was cancelled.");
        Ui.Pause();
    }

    private void History()
    {
        var rows = Sys.Customers.GetVisitHistory(Session, _customer).Select(q => new[]
        {
            Fmt.Date(q.BusinessDate), Esc(BranchName(q.BranchId)), q.QueueNumber, Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)), Fmt.Status(q.Status)
        }).ToList();
        Ui.ShowPaged(() => Header("My Queue History"), new[] { "Date", "Branch", "Queue", "Services", "Barber", "Status" }, rows, "No queue history yet.");
    }

    private void Transactions()
    {
        var transactions = Sys.Billing.GetTransactions(Session);
        new BillingScreen(Sys, Session, Crumb, null).ShowTransactions(transactions, "My Transactions");
    }
}

/// <summary>Shown to an employee who has no (existing) branch: they can only manage their account.</summary>
public class UnassignedDashboard : ScreenBase
{
    public UnassignedDashboard(BarbershopSystem sys, Session session) : base(sys, session, session.Role.Label()) { }

    public void Run() => Ui.MenuLoop(() =>
        {
            Header($"{Session.Role.Label()} Dashboard");
            Ui.Warning("You are not assigned to a branch yet. Please ask the business owner to assign you.");
            AnsiConsole.WriteLine();
        }, "Logout",
        ("My Account", () => new AccountScreen(Sys, Session, Crumb).Run()));
}
