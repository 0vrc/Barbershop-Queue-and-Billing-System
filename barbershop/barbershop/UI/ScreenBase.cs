namespace Barbershop.UI;

/// <summary>Common state for every screen: the system, the logged-in session and the breadcrumb trail.</summary>
public abstract class ScreenBase
{
    protected readonly BarbershopSystem Sys;
    protected readonly Session Session;
    protected readonly string Crumb;

    protected ScreenBase(BarbershopSystem sys, Session session, string crumb)
    {
        Sys = sys;
        Session = session;
        Crumb = crumb;
    }

    protected DataManager Data => Sys.Data;

    protected void Header(string title, string? section = null) =>
        Ui.Screen(title, section == null ? Crumb : $"{Crumb} › {section}");

    protected string BranchName(string? branchId) => Sys.Branches.NameOf(branchId);

    protected string EmployeeName(string? employeeId) => Sys.Employees.NameOf(employeeId);

    protected static string Esc(string? text) => Ui.Esc(text);

    /// <summary>The branch the user works in, or an error if they have none.</summary>
    protected string RequireOwnBranch() =>
        Session.BranchId ?? throw new BusinessRuleException("You are not assigned to a branch. Please contact the business owner.");

    /// <summary>Owner picks any branch; everyone else always gets their own.</summary>
    protected Branch? PickBranch(string title, bool activeOnly = false)
    {
        if (!Session.IsOwner) return Sys.Branches.GetAccessible(Session, RequireOwnBranch());
        var branches = activeOnly ? Sys.Branches.GetActive() : Sys.Branches.GetAll(Session);
        return Ui.Select(title, branches, b => $"{Esc(b.Name)} [grey]· {Esc(b.Location)}[/] {(b.IsActive ? "" : "[red](inactive)[/]")}",
            "No branches yet. Create one in Branch Management first.");
    }

    protected Employee? PickEmployee(string title, IReadOnlyList<Employee> employees) =>
        Ui.Select(title, employees, e =>
        {
            var user = Sys.Employees.UserOf(e);
            var status = user.IsActive ? "" : " [red](inactive)[/]";
            return $"{e.Id}  {Esc(user.FullName)} [grey]· {e.Position.Label()} · {Esc(BranchName(e.BranchId))}[/]{status}";
        }, "No employees found.");
}
