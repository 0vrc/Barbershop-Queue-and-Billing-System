using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Owner-only global settings, backup/restore and activity logs; plus the manager's branch settings.</summary>
public class SettingsScreen : ScreenBase
{
    public SettingsScreen(BarbershopSystem sys, Session session, string crumb) : base(sys, session, crumb + " › Settings") { }

    private AppSettings S => Sys.Settings.Current;

    public void RunOwner()
    {
        var options = new List<(string, Action)>
        {
            ("Business Information", BusinessInfo),
            ("Business Name", BusinessName),
            ("Currency Settings", Currency),
            ("Queue Settings", QueueSettings),
            ("Receipt Settings", ReceiptSettings),
            ("Account Security", Security),
            ("Billing & Commission", BillingSettings),
            ("Backup Data", Backup),
            ("Restore Data", Restore),
            ("Activity Logs", ActivityLogs)
        };
        if (SeedData.CanLoadDemo(Data)) options.Add(("Load Demo Data", () => App.LoadDemo(Sys, Session.User)));
        Ui.MenuLoop(() => Header("System Settings"), "Back", options.ToArray());
    }

    private void BusinessInfo()
    {
        Header("Business Information");
        AnsiConsole.Write(Ui.InfoPanel("Current", new[]
        {
            ("Business Name", Esc(S.BusinessName)), ("Address", Esc(S.BusinessAddress)),
            ("Email", Esc(S.BusinessEmail.Length == 0 ? "-" : S.BusinessEmail)),
            ("Branches", Data.Branches.Count.ToString())
        }));
        if (!Ui.Confirm("Edit business information?")) return;
        AnsiConsole.MarkupLine("[grey]Press Enter to keep the current value shown in brackets.[/]");
        var address = Ui.AskEdit("Address", S.BusinessAddress, v => Validation.CheckText(v, 120, "Address"));
        var email = Ui.AskEdit("Email", S.BusinessEmail.Length == 0 ? "-" : S.BusinessEmail, v => v == "-" ? null : Validation.CheckEmail(v));
        Sys.Settings.Update(Session, "Business information updated.", s =>
        {
            s.BusinessAddress = address;
            s.BusinessEmail = email == "-" ? "" : email;
        });
        Ui.Success("Business information saved.");
        Ui.Pause();
    }

    private void BusinessName()
    {
        Header("Business Name");
        var name = Ui.AskEdit("Business name", S.BusinessName, v => Validation.CheckText(v, 60, "Business name"));
        Sys.Settings.Update(Session, $"Business name changed to '{name}'.", s => s.BusinessName = name);
        Ui.BusinessName = name;
        Ui.Success("Business name saved. It appears on every screen and receipt.");
        Ui.Pause();
    }

    private void Currency()
    {
        Header("Currency Settings");
        AnsiConsole.MarkupLine($"Currency: [bold]Philippine Peso ({Esc(S.CurrencyCode)})[/]   Example: [bold]{Fmt.Money(1234.5m)}[/]\n");
        var choice = Ui.Choose("How should amounts be shown?", new[] { "₱ symbol (₱1,234.50)", "PHP code (PHP 1,234.50)", Ui.BackLabel });
        if (choice == Ui.BackLabel) return;
        var symbol = choice.StartsWith('₱') ? "₱" : "PHP ";
        Sys.Settings.Update(Session, $"Currency display set to '{symbol.Trim()}'.", s => s.CurrencySymbol = symbol);
        Fmt.CurrencySymbol = symbol;
        Ui.Success($"Amounts now look like {Fmt.Money(1234.5m)}. Use the PHP option if your terminal cannot show ₱.");
        Ui.Pause();
    }

    private void QueueSettings()
    {
        Header("Queue Settings");
        Ui.FormHint();
        var max = Ui.AskInt("Daily queue limit per branch", 1, 1000, S.MaxDailyQueuePerBranch);
        var auto = Ui.Confirm("Auto-assign an available barber when customers join online?", S.AutoAssignBarber);
        var self = Ui.Confirm("Allow customers to join the queue from their own account?", S.AllowCustomerSelfQueue);
        Sys.Settings.Update(Session, $"Queue settings: limit {max}, auto-assign {auto}, self-queue {self}.", s =>
        {
            s.MaxDailyQueuePerBranch = max;
            s.AutoAssignBarber = auto;
            s.AllowCustomerSelfQueue = self;
        });
        Ui.Success("Queue settings saved.");
        Ui.Pause();
    }

    private void ReceiptSettings()
    {
        Header("Receipt Settings");
        var header = Ui.AskEdit("Header note (type - for none)", S.ReceiptHeaderNote.Length == 0 ? "-" : S.ReceiptHeaderNote, v => v == "-" ? null : Validation.CheckText(v, 60, "Header note"));
        var footer = Ui.AskEdit("Footer message", S.ReceiptFooter, v => Validation.CheckText(v, 60, "Footer"));
        var showBarber = Ui.Confirm("Show the barber's name on receipts?", S.ReceiptShowBarber);
        Sys.Settings.Update(Session, "Receipt settings updated.", s =>
        {
            s.ReceiptHeaderNote = header == "-" ? "" : header;
            s.ReceiptFooter = footer;
            s.ReceiptShowBarber = showBarber;
        });
        Ui.Success("Receipt settings saved.");
        Ui.Pause();
    }

    private void Security()
    {
        Header("Account Security");
        AnsiConsole.MarkupLine("[grey]Passwords are stored as salted PBKDF2-SHA256 hashes. Plain-text passwords are never saved.[/]\n");
        var minLength = Ui.AskInt("Minimum password length", 6, 32, S.MinPasswordLength);
        var attempts = Ui.AskInt("Failed logins before temporary lock", 3, 20, S.MaxFailedLogins);
        var minutes = Ui.AskInt("Lock duration (minutes)", 1, 120, S.LockoutMinutes);
        Sys.Settings.Update(Session, $"Security: min length {minLength}, {attempts} attempts, {minutes} min lock.", s =>
        {
            s.MinPasswordLength = minLength;
            s.MaxFailedLogins = attempts;
            s.LockoutMinutes = minutes;
        });
        Ui.Success("Security settings saved. New password rules apply to new and changed passwords.");
        Ui.Pause();
    }

    private void BillingSettings()
    {
        Header("Billing & Commission");
        var seniorPwd = Ui.AskDecimal("Senior Citizen / PWD discount %", 0, 100, S.SeniorPwdDiscountPercent);
        var cashierMax = Ui.AskDecimal("Max discount % a cashier may give without approval", 0, 100, S.CashierMaxDiscountPercent);
        var managerPricing = Ui.Confirm("Allow branch managers to set branch-specific prices?", S.AllowManagerPriceOverride);
        var commission = Ui.SelectEnum("Barber commission", Enum.GetValues<CommissionType>(), c => c.Label()) ?? S.CommissionType;
        decimal value = commission switch
        {
            CommissionType.Percentage => Ui.AskDecimal("Commission % of paid revenue", 0, 100, S.CommissionType == CommissionType.Percentage ? S.CommissionValue : null),
            CommissionType.FixedPerService => Ui.AskDecimal("Commission amount per paid service", 0, 10_000, S.CommissionType == CommissionType.FixedPerService ? S.CommissionValue : null),
            _ => 0
        };
        Sys.Settings.Update(Session, $"Billing settings: SC/PWD {seniorPwd}%, cashier max {cashierMax}%, commission {commission} {value}.", s =>
        {
            s.SeniorPwdDiscountPercent = seniorPwd;
            s.CashierMaxDiscountPercent = cashierMax;
            s.AllowManagerPriceOverride = managerPricing;
            s.CommissionType = commission;
            s.CommissionValue = value;
        });
        Ui.Success("Billing settings saved. Commission is shown as an estimate in performance reports only.");
        Ui.Pause();
    }

    private void Backup()
    {
        Header("Backup Data");
        string path = "";
        AnsiConsole.Progress()
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
            .Start(ctx =>
            {
                var task = ctx.AddTask("Copying data files", maxValue: DataManager.DataFiles.Length);
                path = Sys.Settings.Backup(Session, _ => task.Increment(1));
            });
        Ui.Success($"Backup created: {path}");
        Ui.Pause();
    }

    private void Restore()
    {
        Header("Restore Data");
        var backups = Sys.Settings.ListBackups();
        var backup = Ui.Select("Select a backup to restore", backups, b => $"{Esc(b.Name)} [grey]· {Fmt.DateAndTime(b.Created)} · {b.FileCount} files[/]",
            "No backups found. Create one with 'Backup Data' first.");
        if (backup == null) return;
        Ui.Warning("All current data will be replaced with this backup. A safety copy of the current data is made first.");
        if (!Ui.Confirm($"Restore {backup.Name}?")) throw new InputCancelledException();

        string safety = "";
        AnsiConsole.Progress()
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
            .Start(ctx =>
            {
                var task = ctx.AddTask("Restoring data files", maxValue: DataManager.DataFiles.Length);
                safety = Sys.Settings.Restore(Session, backup, _ => task.Increment(1));
            });
        Ui.Success($"Data restored. Previous data was saved to {Path.GetFileName(safety)}.");
        Ui.Warning("You will now be logged out so the restored accounts take effect.");
        Ui.LogoutRequested = true;
        Ui.Pause();
    }

    private void ActivityLogs()
    {
        Header("Activity Logs");
        var logs = Sys.Settings.GetLogs(Session);
        var actions = logs.Select(l => l.Action).Distinct().OrderBy(a => a).ToList();
        var choice = Ui.Choose("Show", new[] { "All activity", "Filter by action", "Filter by branch", "Search text", Ui.BackLabel });
        IEnumerable<ActivityLog> filtered = logs;
        string title = "All activity";
        switch (choice)
        {
            case "Filter by action":
                var action = Ui.Choose("Action", actions.Append(Ui.BackLabel));
                if (action == Ui.BackLabel) return;
                filtered = logs.Where(l => l.Action == action);
                title = action;
                break;
            case "Filter by branch":
                var branch = PickBranch("Branch");
                if (branch == null) return;
                filtered = logs.Where(l => l.BranchId == branch.Id);
                title = branch.Name;
                break;
            case "Search text":
                var term = Ui.AskRequired("Search for");
                filtered = logs.Where(l => l.Description.Contains(term, StringComparison.OrdinalIgnoreCase) || l.Username.Contains(term, StringComparison.OrdinalIgnoreCase));
                title = $"'{term}'";
                break;
            case "All activity":
                break;
            default:
                return;
        }

        var rows = filtered.Select(l => new[]
        {
            l.Id, Fmt.DateAndTime(l.Timestamp), Esc(l.Username), LogColor(l.Action), Esc(l.BranchId ?? "-"), Esc(l.Description)
        }).ToList();
        Ui.ShowPaged(() => Header("Activity Logs", title), new[] { "Log ID", "Date & Time", "User", "Action", "Branch", "Description" }, rows, "No matching activity.", pageSize: 15);
    }

    private static string LogColor(string action)
    {
        var color = action switch
        {
            "Failed Login" or "Refund" or "Void" or "Account Deactivated" or "Branch Deleted" or "Queue Cancelled" => "red",
            "Login" or "Logout" => "grey",
            "Payment" => "green",
            _ when action.Contains("Price") => "yellow",
            _ => "aqua"
        };
        return $"[{color}]{Ui.Esc(action)}[/]";
    }

    // ----- Branch manager -----

    public void RunBranchSettings()
    {
        var branch = Sys.Branches.GetAccessible(Session, RequireOwnBranch());
        Header("Branch Settings", branch.Name);
        AnsiConsole.Write(Ui.InfoPanel(branch.Name, new[]
        {
            ("Location", Esc(branch.Location)),
            ("Hours", $"{branch.OpeningTime:h:mm tt} - {branch.ClosingTime:h:mm tt}"),
            ("Daily Queue Limit", branch.MaxDailyQueue == 0 ? $"System default ({S.MaxDailyQueuePerBranch})" : branch.MaxDailyQueue.ToString()),
            ("Status", Fmt.Status(branch.Status))
        }));
        AnsiConsole.MarkupLine("[grey]Only the owner can rename the branch, move it, or change its status.[/]\n");
        if (!Ui.Confirm("Edit branch settings?")) return;

        var opening = Ui.AskTime("Opening time", branch.OpeningTime);
        var closing = Ui.AskTime("Closing time", branch.ClosingTime);
        var limit = Ui.AskInt("Daily queue limit (0 = system default)", 0, 1000, branch.MaxDailyQueue);
        Sys.Branches.UpdateBranchSettings(Session, branch, opening, closing, limit);
        Ui.Success("Branch settings saved.");
        Ui.Pause();
    }
}
