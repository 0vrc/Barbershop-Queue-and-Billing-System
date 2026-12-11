using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Owner: branch list, details dashboard, create, edit, activate/deactivate and safe delete.</summary>
public class BranchScreen : ScreenBase
{
    public BranchScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Branch Management") { }

    public void Run() => Ui.MenuLoop(() => Header("Branch Management"), "Back",
        ("View All Branches", ViewAll),
        ("View Branch Details", ViewDetails),
        ("Create New Branch", Create),
        ("Edit Branch", Edit),
        ("Activate Branch", () => ChangeStatus(BranchStatus.Active)),
        ("Deactivate Branch", () => ChangeStatus(BranchStatus.Inactive)),
        ("Delete Branch", Delete));

    private void ViewAll()
    {
        Header("All Branches");
        var branches = Sys.Branches.GetAll(Session);
        if (branches.Count == 0)
        {
            Ui.Empty("No branches yet. Choose 'Create New Branch' to add one.");
            Ui.Pause();
            return;
        }
        AnsiConsole.Write(BuildBranchTable(Sys, branches));
        AnsiConsole.WriteLine();
        var branch = Ui.Select("Open a branch dashboard", branches, b => Esc(b.Name));
        if (branch != null) ShowDashboard(Sys, Session, branch, Crumb);
    }

    private void ViewDetails()
    {
        Header("Branch Details");
        var branch = PickBranch("Select a branch");
        if (branch != null) ShowDashboard(Sys, Session, branch, Crumb);
    }

    public static Table BuildBranchTable(BarbershopSystem sys, IEnumerable<Branch> branches)
    {
        var table = Ui.NewTable("Branch ID", "Branch Name", "Location", "Status", ">Active Staff", ">Available Services", ">Customers in Queue", ">Sales Today", "Date Created");
        foreach (var b in branches)
        {
            var s = sys.Branches.GetSnapshot(b);
            table.AddRow(b.Id, $"[bold]{Ui.Esc(b.Name)}[/]", Ui.Esc(b.Location), Fmt.Status(b.Status), s.ActiveStaff.ToString(),
                s.AvailableServices.ToString(), s.CustomersInQueue.ToString(), Fmt.Money(s.SalesToday), Fmt.Date(b.DateCreated));
        }
        return table;
    }

    /// <summary>A branch at a glance: details, today's numbers, staff and the live queue.</summary>
    public static void ShowDashboard(BarbershopSystem sys, Session session, Branch branch, string crumb)
    {
        sys.Branches.GetAccessible(session, branch.Id);
        Ui.Screen("Branch Dashboard", $"{crumb} › {branch.Name}");
        var snapshot = sys.Branches.GetSnapshot(branch);
        var manager = sys.Employees.GetBranchManager(branch.Id);

        AnsiConsole.Write(Ui.InfoPanel(branch.Name, new[]
        {
            ("Branch ID", branch.Id),
            ("Location", Ui.Esc(branch.Location)),
            ("Manager", Ui.Esc(manager == null ? "(none)" : sys.Employees.UserOf(manager).FullName)),
            ("Hours", $"{branch.OpeningTime:h:mm tt} - {branch.ClosingTime:h:mm tt}"),
            ("Status", Fmt.Status(branch.Status)),
            ("Created", Fmt.Date(branch.DateCreated))
        }));
        Ui.Cards(
            Ui.StatCard("Active Staff", snapshot.ActiveStaff.ToString()),
            Ui.StatCard("Available Services", snapshot.AvailableServices.ToString()),
            Ui.StatCard("Customers in Queue", snapshot.CustomersInQueue.ToString(), Theme.Warning),
            Ui.StatCard("Served Today", snapshot.ServedToday.ToString(), Theme.Accent),
            Ui.StatCard("Sales Today", Fmt.Money(snapshot.SalesToday), Theme.Success));

        var staff = sys.Data.Employees.Where(e => e.BranchId == branch.Id).ToList();
        var staffTable = Ui.NewTable("Employee", "Position", "Account", "Availability");
        foreach (var e in staff)
        {
            var user = sys.Employees.UserOf(e);
            staffTable.AddRow(Ui.Esc(user.FullName), e.Position.Label(), Fmt.Status(user.Status), e is Barber b ? Fmt.Status(b.Availability) : "-");
        }
        staffTable.Title = new TableTitle("[bold]Staff[/]");

        var queue = sys.Data.Queue.Where(q => q.BranchId == branch.Id && (q.Status.IsOpen() || q.Status == QueueStatus.Completed))
            .OrderBy(q => q.SortOrder).Take(8).ToList();
        var queueTable = Ui.NewTable("Queue", "Customer", "Barber", "Status");
        foreach (var q in queue)
            queueTable.AddRow(q.QueueNumber, Ui.Esc(q.CustomerName), Ui.Esc(sys.Employees.NameOf(q.BarberId)), Fmt.Status(q.Status));
        queueTable.Title = new TableTitle("[bold]Live queue (first 8)[/]");

        AnsiConsole.Write(new Columns(staff.Count > 0 ? staffTable : new Markup("[grey]No staff assigned.[/]"),
            queue.Count > 0 ? queueTable : new Markup("[grey]Queue is empty.[/]")) { Expand = false });
        Ui.Pause();
    }

    private void Create()
    {
        Header("Create New Branch");
        Ui.FormHint();
        var name = Ui.AskRequired("Branch name", v => Validation.CheckText(v, 60, "Branch name")
            ?? (Data.Branches.Any(b => b.Name.Equals(v, StringComparison.OrdinalIgnoreCase)) ? "A branch with that name already exists." : null));
        var location = Ui.AskRequired("Location", v => Validation.CheckText(v, 100, "Location"));

        if (!Ui.Confirm($"Create branch '{name}' in {location}?", true)) throw new InputCancelledException();
        var branch = Sys.Branches.Create(Session, name, location);
        Ui.Success($"Branch {branch.Id} '{branch.Name}' created. All active services are available there by default.");
        Ui.Info("Next: add a Branch Manager in Employee Management.");
        Ui.Pause();
    }

    private void Edit()
    {
        Header("Edit Branch");
        var branch = PickBranch("Select a branch to edit");
        if (branch == null) return;
        Ui.FormHint();
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets.[/]\n");
        var name = Ui.AskEdit("Branch name", branch.Name, v => Validation.CheckText(v, 60, "Branch name"));
        var location = Ui.AskEdit("Location", branch.Location, v => Validation.CheckText(v, 100, "Location"));
        Sys.Branches.Update(Session, branch, name, location);
        Ui.Success("Branch updated.");
        Ui.Pause();
    }

    private void ChangeStatus(BranchStatus status)
    {
        var verb = status == BranchStatus.Active ? "Activate" : "Deactivate";
        Header($"{verb} Branch");
        var candidates = Sys.Branches.GetAll(Session).Where(b => b.Status != status).ToList();
        var branch = Ui.Select($"Select a branch to {verb.ToLowerInvariant()}", candidates, b => Esc(b.Name),
            $"There are no branches to {verb.ToLowerInvariant()}.");
        if (branch == null) return;
        if (status == BranchStatus.Inactive)
            Ui.Warning("Customers will not be able to join this branch's queue while it is inactive.");
        if (!Ui.Confirm($"{verb} {branch.Name}?")) throw new InputCancelledException();
        Sys.Branches.SetStatus(Session, branch, status);
        Ui.Success($"{branch.Name} is now {status}.");
        Ui.Pause();
    }

    private void Delete()
    {
        Header("Delete Branch");
        var branch = PickBranch("Select a branch to delete");
        if (branch == null) return;
        var blocker = Sys.Branches.GetDeleteBlocker(branch);
        if (blocker != null)
        {
            Ui.Error($"{branch.Name} cannot be deleted because {blocker}. Deactivate it instead to keep its history.");
            Ui.Pause();
            return;
        }
        Ui.Warning("This permanently removes the branch. This cannot be undone.");
        if (!Ui.Confirm($"Delete {branch.Name}?")) throw new InputCancelledException();
        Sys.Branches.Delete(Session, branch);
        Ui.Success($"{branch.Name} deleted.");
        Ui.Pause();
    }
}
