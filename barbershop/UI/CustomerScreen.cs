using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Customer records for staff. History is limited to the user's branch unless they are the owner.</summary>
public class CustomerScreen : ScreenBase
{
    public CustomerScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Customers") { }

    public void Run()
    {
        var options = new List<(string, Action)> { ("View All Customers", ViewAll) };
        if (AccessControl.Has(Session, Permission.RegisterCustomers)) options.Add(("Register New Customer", () => Register()));
        options.Add(("Search Customer", SearchAndShow));
        options.Add(("View Customer Profile", () => WithCustomer(ShowProfile)));
        options.Add(("Customer Service History", () => WithCustomer(ShowServiceHistory)));
        options.Add(("Customer Spending History", () => WithCustomer(ShowSpending)));
        if (AccessControl.Has(Session, Permission.EditCustomers))
        {
            options.Add(("Edit Customer Information", () => WithCustomer(Edit)));
            options.Add(("Activate / Deactivate Customer", () => WithCustomer(ToggleActive)));
        }
        Ui.MenuLoop(() => Header("Customer Records"), "Back", options.ToArray());
    }

    private void WithCustomer(Action<Customer> action)
    {
        Header("Find Customer");
        var customer = PickCustomer();
        if (customer != null) action(customer);
    }

    private void ViewAll()
    {
        var customers = Sys.Customers.GetAll(Session);
        var rows = customers.Select(c => new[]
        {
            c.Id, $"[bold]{Esc(c.FullName)}[/]", c.UserId != null ? "[green]Online[/]" : "[grey]Walk-in[/]",
            Fmt.Status(c.Status), Fmt.Date(c.DateRegistered)
        }).ToList();
        Ui.ShowPaged(() => Header(Session.IsOwner ? "All Customers" : $"Customers of {BranchName(Session.BranchId)}"),
            new[] { "ID", "Name", "Account", "Status", "Registered" }, rows, "No customers yet.");
    }

    /// <summary>Asks for a search term and lets the user pick a match. Returns null when nothing is chosen.</summary>
    public Customer? PickCustomer()
    {
        Ui.FormHint();
        var term = Ui.AskRequired("Search by name or customer ID");
        var results = Sys.Customers.Search(Session, term);
        return Ui.Select($"{results.Count} match(es)", results,
            c => $"{c.Id}  [bold]{Esc(c.FullName)}[/]{(c.IsActive ? "" : " [red](inactive)[/]")}",
            $"No customer matches '{term}'.");
    }

    public void SearchAndShow()
    {
        Header("Search Customer");
        var customer = PickCustomer();
        if (customer != null) ShowProfile(customer);
    }

    /// <summary>Counter registration. Returns the new customer, or null if cancelled.</summary>
    public Customer? Register()
    {
        Header("Register New Customer");
        Ui.FormHint();
        var name = Ui.AskRequired("Full name", Validation.CheckName);
        if (Sys.Customers.HasSimilarName(name))
        {
            Ui.Warning($"A customer named '{name}' is already registered. Make sure this is not the same person.");
            if (!Ui.Confirm("Register a new record anyway?")) throw new InputCancelledException();
        }

        var customer = Sys.Customers.Register(Session, name);
        Ui.Success($"Customer {customer.FullName} registered with ID {customer.Id}.");
        Ui.Pause();
        return customer;
    }

    public void ShowProfile(Customer customer)
    {
        Header("Customer Profile", customer.FullName);
        var summary = Sys.Customers.GetSummary(Session, customer);
        AnsiConsole.Write(Ui.InfoPanel(customer.FullName, new[]
        {
            ("Customer ID", customer.Id),
            ("Account", customer.UserId != null ? "Registered online" : "Walk-in (no login)"),
            ("Status", Fmt.Status(customer.Status)),
            ("Registered", Fmt.Date(customer.DateRegistered)),
            ("Home Branch", Esc(customer.HomeBranchId == null ? "-" : BranchName(customer.HomeBranchId))),
            ("Preferred Barber", Esc(customer.PreferredBarberId == null ? "-" : EmployeeName(customer.PreferredBarberId)))
        }));
        Ui.Cards(
            Ui.StatCard("Visits", summary.Visits.ToString()),
            Ui.StatCard("Total Spending", Fmt.Money(summary.TotalSpending), Theme.Success),
            Ui.StatCard("Last Visit", summary.LastVisit.HasValue ? Fmt.Date(summary.LastVisit.Value) : "-", Theme.Accent),
            Ui.StatCard("Favorite Service", summary.FavoriteService, Theme.Warning));
        if (!Session.IsOwner) AnsiConsole.MarkupLine($"[grey]Figures cover visits to {Esc(BranchName(Session.BranchId))} only.[/]");

        var recent = Sys.Customers.GetVisitHistory(Session, customer).Take(5).ToList();
        if (recent.Count > 0)
        {
            var table = Ui.NewTable("Date", "Queue", "Services", "Barber", "Status");
            foreach (var q in recent)
                table.AddRow(Fmt.Date(q.BusinessDate), q.QueueNumber, Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)), Fmt.Status(q.Status));
            table.Title = new TableTitle("[bold]Recent visits[/]");
            AnsiConsole.Write(table);
        }
        Ui.Pause();
    }

    public void ShowServiceHistory(Customer customer)
    {
        var rows = Sys.Customers.GetVisitHistory(Session, customer).Select(q => new[]
        {
            Fmt.Date(q.BusinessDate), Esc(BranchName(q.BranchId)), q.QueueNumber, Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)), Fmt.Status(q.Status)
        }).ToList();
        Ui.ShowPaged(() => Header("Service History", customer.FullName),
            new[] { "Date", "Branch", "Queue", "Services", "Barber", "Status" }, rows, "No visits recorded yet.");
    }

    public void ShowSpending(Customer customer)
    {
        var transactions = Sys.Customers.GetTransactions(Session, customer);
        var paid = transactions.Where(t => t.Status == PaymentStatus.Paid).ToList();
        var rows = transactions.Select(t => new[]
        {
            t.Id, Fmt.Date(t.CreatedAt), Esc(BranchName(t.BranchId)), Esc(string.Join(", ", t.Items.Select(i => i.ServiceName))), Fmt.Money(t.Total), Fmt.Status(t.Status)
        }).ToList();

        var months = Enumerable.Range(0, 6).Select(i => DateTime.Today.AddMonths(i - 5)).Select(m => new DateTime(m.Year, m.Month, 1)).ToList();
        void HeaderWithChart()
        {
            Header("Spending History", customer.FullName);
            Ui.Cards(
                Ui.StatCard("Total Paid", Fmt.Money(paid.Sum(t => t.Total)), Theme.Success),
                Ui.StatCard("Transactions", paid.Count.ToString()),
                Ui.StatCard("Average Bill", paid.Count == 0 ? "-" : Fmt.Money(Math.Round(paid.Average(t => t.Total), 2)), Theme.Accent));
            if (paid.Count > 0)
                AnsiConsole.Write(Ui.MoneyBarChart("Spending, last 6 months", months.Select(m => (m.ToString("MMM yyyy"),
                    paid.Where(t => t.PaidAt?.Year == m.Year && t.PaidAt?.Month == m.Month).Sum(t => t.Total)))));
            AnsiConsole.WriteLine();
        }
        Ui.ShowPaged(HeaderWithChart, new[] { "Transaction", "Date", "Branch", "Services", ">Total", "Status" }, rows, "No transactions yet.", pageSize: 8);
    }

    private void Edit(Customer customer)
    {
        Header("Edit Customer", customer.FullName);
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets.[/]\n");
        var name = Ui.AskEdit("Full name", customer.FullName, Validation.CheckName);
        Sys.Customers.Update(Session, customer, name);
        Ui.Success("Customer information updated.");
        Ui.Pause();
    }

    private void ToggleActive(Customer customer)
    {
        bool activate = !customer.IsActive;
        if (!Ui.Confirm($"{(activate ? "Activate" : "Deactivate")} {customer.FullName}?")) throw new InputCancelledException();
        Sys.Customers.SetStatus(Session, customer, activate);
        Ui.Success($"{customer.FullName} is now {(activate ? "active" : "inactive")}.");
        Ui.Pause();
    }
}
