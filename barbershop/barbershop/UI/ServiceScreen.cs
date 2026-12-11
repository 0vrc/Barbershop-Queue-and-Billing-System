using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Service catalog (owner) and branch service availability / pricing (owner and branch managers).</summary>
public class ServiceScreen : ScreenBase
{
    public ServiceScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Services") { }

    public void RunOwner() => Ui.MenuLoop(() => Header("Services Management"), "Back",
        ("View All Services", () => ShowCatalog(null)),
        ("Add Service", Add),
        ("Edit Service", Edit),
        ("Change Service Price", ChangePrice),
        ("Activate / Deactivate Service", ToggleActive),
        ("Assign Services to Branch", () => { var b = PickBranch("Select a branch"); if (b != null) AssignToBranch(b.Id); }),
        ("Set Branch-Specific Price", () => { var b = PickBranch("Select a branch"); if (b != null) SetBranchPrice(b.Id); }));

    public void RunBranch()
    {
        var branchId = RequireOwnBranch();
        Ui.MenuLoop(() => Header("Services Management", BranchName(branchId)), "Back",
            ("View Branch Services", () => ShowCatalog(branchId)),
            ("Set Service Availability", () => AssignToBranch(branchId)),
            ("Set Branch Price", () => SetBranchPrice(branchId)));
    }

    /// <summary>Public price list used by customers and staff.</summary>
    public static void ShowPriceList(BarbershopSystem sys, string branchId, string crumb)
    {
        Ui.Screen("Services and Prices", $"{crumb} › {sys.Branches.NameOf(branchId)}");
        var offered = sys.Catalog.GetOffered(branchId);
        if (offered.Count == 0)
        {
            Ui.Empty("This branch has no services available right now.");
            Ui.Pause();
            return;
        }
        var tables = offered.GroupBy(o => o.Service.Category).Select(group =>
        {
            var table = Ui.NewTable("Service", ">Price", ">Time");
            table.Title = new TableTitle($"[bold {Theme.Accent}]{Ui.Esc(group.Key.ToUpperInvariant())}[/]");
            foreach (var o in group) table.AddRow(Ui.Esc(o.Service.Name), Fmt.Money(o.Price), $"{o.Service.DurationMinutes} min");
            return table;
        }).ToList();
        AnsiConsole.Write(new Columns(tables) { Expand = false });
        AnsiConsole.MarkupLine("\n[grey]Select several services when joining the queue; the total is computed automatically.[/]");
        Ui.Pause();
    }

    private void ShowCatalog(string? branchId)
    {
        var categories = Sys.Catalog.GetCategories().Prepend("All categories").Append(Ui.BackLabel).ToList();
        var category = Ui.Choose("Which category?", categories);
        if (category == Ui.BackLabel) return;

        var services = Sys.Catalog.GetCatalog().Where(s => category == "All categories" || s.Category == category).ToList();
        string[] columns = branchId == null
            ? new[] { "ID", "Service", "Category", ">Price", ">Duration", "Status" }
            : new[] { "ID", "Service", "Category", ">Catalog Price", ">Branch Price", ">Duration", "At This Branch" };

        var rows = services.Select(s =>
        {
            if (branchId == null)
                return new[] { s.Id, Esc(s.Name), Esc(s.Category), Fmt.Money(s.Price), $"{s.DurationMinutes} min", s.IsActive ? "[green]Active[/]" : "[red]Inactive[/]" };
            var link = Sys.Catalog.GetBranchService(branchId, s.Id);
            var offered = s.IsActive && (link?.IsAvailable ?? false);
            var branchPrice = link?.PriceOverride is { } p ? $"[yellow]{Fmt.Money(p)}[/]" : "[grey]same[/]";
            var state = !s.IsActive ? "[red]Inactive (catalog)[/]" : offered ? "[green]Available[/]" : "[grey]Not offered[/]";
            return new[] { s.Id, Esc(s.Name), Esc(s.Category), Fmt.Money(s.Price), branchPrice, $"{s.DurationMinutes} min", state };
        }).ToList();

        Ui.ShowPaged(() => Header(branchId == null ? "Service Catalog" : "Branch Services", category), columns, rows, "No services in this category.", pageSize: 20);
    }

    private Service? PickService(string title, Func<Service, bool>? filter = null) =>
        Ui.Select(title, Sys.Catalog.GetCatalog().Where(filter ?? (_ => true)).ToList(),
            s => $"{s.Id}  {Esc(s.Name)} [grey]({Esc(s.Category)})[/]  {Fmt.Money(s.Price)}{(s.IsActive ? "" : " [red](inactive)[/]")}",
            "No services found.");

    private string AskCategory(string? current)
    {
        const string newCategory = "+ New category";
        var options = Sys.Catalog.GetCategories().Append(newCategory).ToList();
        var choice = Ui.Choose(current == null ? "Category" : $"Category (currently {current})", options);
        return choice == newCategory ? Ui.AskRequired("New category name", v => Validation.CheckText(v, 40, "Category")) : choice;
    }

    private void Add()
    {
        Header("Add Service");
        Ui.FormHint();
        var category = AskCategory(null);
        var name = Ui.AskRequired("Service name", v => Validation.CheckText(v, 50, "Service name"));
        var price = Ui.AskDecimal("Price", 1, 100_000);
        var duration = Ui.AskInt("Estimated duration (minutes)", 5, 480);
        if (!Ui.Confirm($"Add '{name}' ({category}) at {Fmt.Money(price)}?", true)) throw new InputCancelledException();
        var service = Sys.Catalog.Add(Session, category, name, price, duration);
        Ui.Success($"{service.Id} {service.Name} added and made available at every branch.");
        Ui.Pause();
    }

    private void Edit()
    {
        Header("Edit Service");
        var service = PickService("Select a service to edit");
        if (service == null) return;
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets. Use 'Change Service Price' for prices.[/]\n");
        var category = AskCategory(service.Category);
        var name = Ui.AskEdit("Service name", service.Name, v => Validation.CheckText(v, 50, "Service name"));
        var duration = Ui.AskInt("Estimated duration (minutes)", 5, 480, service.DurationMinutes);
        Sys.Catalog.Edit(Session, service, category, name, duration);
        Ui.Success("Service updated.");
        Ui.Pause();
    }

    private void ChangePrice()
    {
        Header("Change Service Price");
        var service = PickService("Select a service");
        if (service == null) return;
        Ui.FormHint();
        var price = Ui.AskDecimal($"New price for {service.Name}", 1, 100_000);
        Ui.Info("Completed transactions keep the price that was charged at the time.");
        if (!Ui.Confirm($"Change {service.Name} from {Fmt.Money(service.Price)} to {Fmt.Money(price)}?")) throw new InputCancelledException();
        Sys.Catalog.ChangePrice(Session, service, price);
        Ui.Success("Price updated.");
        Ui.Pause();
    }

    private void ToggleActive()
    {
        Header("Activate / Deactivate Service");
        var service = PickService("Select a service");
        if (service == null) return;
        bool activate = !service.IsActive;
        if (!Ui.Confirm($"{(activate ? "Activate" : "Deactivate")} {service.Name} ({service.Category}) in all branches?")) throw new InputCancelledException();
        Sys.Catalog.SetActive(Session, service, activate);
        Ui.Success($"{service.Name} is now {(activate ? "active" : "inactive")}.");
        Ui.Pause();
    }

    private void AssignToBranch(string branchId)
    {
        Header("Service Availability", BranchName(branchId));
        var services = Sys.Catalog.GetCatalog().Where(s => s.IsActive).ToList();
        var categories = services.Select(s => s.Category).Distinct().ToList();
        var labels = services.Select(s => $"{Esc(s.Name)} [grey]{Fmt.Money(Sys.Catalog.PriceAt(branchId, s))}[/]").ToList();
        var groupOf = services.Select(s => categories.IndexOf(s.Category)).ToList();
        var preselected = services.Select((s, i) => (s, i)).Where(x => Sys.Catalog.GetBranchService(branchId, x.s.Id)?.IsAvailable ?? false).Select(x => x.i);

        var picked = Ui.MultiSelect("Services offered at this branch", labels, categories, groupOf, preselected, required: false);
        if (picked.Count == 0 && !Ui.Confirm("No services selected. Customers will not be able to queue here. Continue?")) throw new InputCancelledException();
        Sys.Catalog.SetBranchAvailability(Session, branchId, picked.Select(i => services[i].Id).ToList());
        Ui.Success($"{picked.Count} service(s) are now offered at {BranchName(branchId)}.");
        Ui.Pause();
    }

    private void SetBranchPrice(string branchId)
    {
        Header("Branch Price", BranchName(branchId));
        if (!Session.IsOwner && !Data.Settings.AllowManagerPriceOverride)
            throw new UnauthorizedAccessException("The owner has not allowed branch managers to set branch prices.");
        var service = PickService("Select a service", s => s.IsActive);
        if (service == null) return;
        var current = Sys.Catalog.PriceAt(branchId, service);
        AnsiConsole.MarkupLine($"Catalog price: [bold]{Fmt.Money(service.Price)}[/]   Branch price: [bold]{Fmt.Money(current)}[/]\n");
        var choice = Ui.Choose("What would you like to do?", new[] { "Set a branch price", "Use the catalog price", Ui.BackLabel });
        if (choice == Ui.BackLabel) return;
        decimal? price = choice == "Set a branch price" ? Ui.AskDecimal("Branch price", 1, 100_000) : null;
        Sys.Catalog.SetBranchPrice(Session, branchId, service, price);
        Ui.Success($"{service.Name} now costs {Fmt.Money(price ?? service.Price)} at {BranchName(branchId)}.");
        Ui.Pause();
    }
}
