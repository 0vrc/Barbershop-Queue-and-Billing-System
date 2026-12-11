using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Welcome screen, first-time owner setup, login and customer registration.</summary>
public static class App
{
    public static void Run(BarbershopSystem sys)
    {
        ApplySettings(sys);
        ShowLoadWarnings(sys);
        if (!sys.Auth.OwnerExists && !RunFirstTimeSetup(sys)) return;

        while (true)
        {
            ApplySettings(sys);
            Ui.LogoutRequested = false;
            ShowWelcome(sys);
            var choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title("[bold]Select an option:[/]")
                .HighlightStyle(Theme.Highlight)
                .AddChoices("Login", "Register as Customer", "Exit"));

            switch (choice)
            {
                case "Login":
                    Session? session = null;
                    Ui.Run(() => session = Login(sys));
                    if (session != null)
                    {
                        DashboardRouter.Open(sys, session);
                        if (!Ui.LogoutRequested) sys.Auth.Logout(session);
                    }
                    break;
                case "Register as Customer":
                    Ui.Run(() => RegisterCustomer(sys));
                    break;
                default:
                    if (Ui.Confirm("Exit the application?", true))
                    {
                        AnsiConsole.Clear();
                        AnsiConsole.MarkupLine("[aqua]Thank you for using the Barbershop Management System. All data has been saved.[/]");
                        return;
                    }
                    break;
            }
        }
    }

    private static void ApplySettings(BarbershopSystem sys)
    {
        Ui.BusinessName = sys.Data.Settings.BusinessName;
        Fmt.CurrencySymbol = sys.Data.Settings.CurrencySymbol;
    }

    private static void ShowLoadWarnings(BarbershopSystem sys)
    {
        if (sys.Data.Warnings.Count == 0) return;
        AnsiConsole.Clear();
        foreach (var warning in sys.Data.Warnings) Ui.Warning(warning);
        Ui.Info($"Data folder: {sys.Data.DataDirectory}");
        Ui.Pause();
    }

    private static void ShowLogo()
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new FigletText("BARBERSHOP").Centered().Color(Color.DeepSkyBlue1));
        AnsiConsole.Write(new Rule("[bold aqua]BARBERSHOP MANAGEMENT SYSTEM[/]") { Style = Theme.Border });
    }

    private static void ShowWelcome(BarbershopSystem sys)
    {
        ShowLogo();
        var welcome = new Markup(
            $"[bold white]Welcome![/]\n\n[bold aqua]QUEUE & BILLING MANAGEMENT SYSTEM[/]\n[grey]{Ui.Esc(sys.Data.Settings.BusinessName)} · {sys.Branches.GetActive().Count} branch(es) open[/]")
        { Justification = Justify.Center };
        AnsiConsole.Write(new Panel(welcome) { Border = BoxBorder.Double, BorderStyle = Theme.Border, Padding = new Padding(4, 1, 4, 1), Expand = true });
        AnsiConsole.MarkupLine($"[grey]{Ui.Esc(Fmt.DateAndTime(DateTime.Now))}   ·   Use ↑ ↓ and Enter to choose[/]\n");
    }

    private static Session Login(BarbershopSystem sys)
    {
        while (true)
        {
            ShowLogo();
            AnsiConsole.Write(new Rule("[bold]LOGIN[/]") { Style = Style.Parse("grey") });
            Ui.FormHint();
            var username = Ui.AskRequired("Username");
            var password = Ui.AskPassword("Password");
            try
            {
                Session? session = null;
                BusinessRuleException? loginError = null;
                // Catch inside the spinner callback so the exception never propagates through
                // Spectre.Console's code (the debugger flags that as "user-unhandled").
                AnsiConsole.Status().Spinner(Spinner.Known.Dots).SpinnerStyle(Style.Parse("aqua"))
                    .Start("Verifying credentials...", _ =>
                    {
                        try { session = sys.Auth.Login(username, password); }
                        catch (BusinessRuleException ex) { loginError = ex; }
                    });
                if (loginError != null) throw loginError;
                Ui.Success($"Welcome, {session!.User.FullName}! Logged in as {session.Role.Label()}.");
                Thread.Sleep(600);
                return session;
            }
            catch (BusinessRuleException ex)
            {
                Ui.Error(ex.Message);
                if (!Ui.Confirm("Try again?", true)) throw new InputCancelledException();
            }
        }
    }

    private static void RegisterCustomer(BarbershopSystem sys)
    {
        ShowLogo();
        AnsiConsole.Write(new Rule("[bold]REGISTER AS CUSTOMER[/]") { Style = Style.Parse("grey") });
        AnsiConsole.MarkupLine("[grey]Create a customer account to join queues and see your history. Staff accounts are created by management.[/]");
        Ui.FormHint();
        var name = Ui.AskRequired("Full name", Validation.CheckName);
        var username = Ui.AskRequired("Username", v => Validation.CheckUsername(v) ?? (sys.Auth.IsUsernameTaken(v) ? "That username is already taken." : null));
        AnsiConsole.MarkupLine($"[grey]Password: at least {sys.Data.Settings.MinPasswordLength} characters with letters and numbers.[/]");
        var password = Ui.AskNewPassword(sys.Auth.CheckNewPassword);

        var customer = sys.Auth.RegisterCustomer(name, username, password);
        Ui.Success($"Registration complete! Your customer ID is {customer.Id}. You can now log in as '{username}'.");
        Ui.Pause();
    }

    /// <summary>First launch: creates the Business Owner account, then optionally loads demo data.</summary>
    private static bool RunFirstTimeSetup(BarbershopSystem sys)
    {
        while (true)
        {
            ShowLogo();
            AnsiConsole.Write(new Panel(new Markup(
                "[bold]First-time setup[/]\n\nNo Business Owner account exists yet. Create it now.\n" +
                "The owner controls every branch, employee, service, report and setting.") { Justification = Justify.Center })
            { Border = BoxBorder.Rounded, BorderStyle = Style.Parse("yellow"), Expand = true, Padding = new Padding(2, 1, 2, 1) });
            Ui.FormHint();

            try
            {
                var name = Ui.AskRequired("Owner full name", Validation.CheckName);
                var username = Ui.AskRequired("Username", Validation.CheckUsername);
                AnsiConsole.MarkupLine($"[grey]Password: at least {sys.Data.Settings.MinPasswordLength} characters with letters and numbers.[/]");
                var password = Ui.AskNewPassword(sys.Auth.CheckNewPassword);

                var owner = sys.Auth.CreateInitialOwner(name, username, password);
                Ui.Success($"Business Owner account '{owner.Username}' created.");
                AnsiConsole.WriteLine();
                if (Ui.Confirm("Load demonstration data (3 sample branches, staff, customers and 20 past sales per branch)?", true))
                    LoadDemo(sys, owner);
                else
                    Ui.Pause();
                return true;
            }
            catch (InputCancelledException)
            {
                if (Ui.Confirm("Setup is required to use the system. Exit now?")) return false;
            }
            catch (BusinessRuleException ex)
            {
                Ui.Error(ex.Message);
                Ui.Pause();
            }
        }
    }

    public static void LoadDemo(BarbershopSystem sys, User owner)
    {
        if (!SeedData.CanLoadDemo(sys.Data)) throw new BusinessRuleException("Demo data can only be loaded when no branches exist.");
        List<DemoAccount> accounts = new();
        AnsiConsole.Progress()
            .Columns(new TaskDescriptionColumn(), new ProgressBarColumn(), new PercentageColumn(), new SpinnerColumn())
            .Start(ctx =>
            {
                var task = ctx.AddTask("Creating demo data", maxValue: 100);
                accounts = SeedData.LoadDemoData(sys.Data, sys.Catalog, owner, (message, percent) =>
                {
                    task.Description = Ui.Esc(message);
                    task.Value = percent;
                });
                task.Value = 100;
                task.Description = "Demo data ready";
            });
        sys.Logger.Log(owner, "Demo Data", "Demonstration branches, staff, customers and history were loaded.");
        sys.Data.Save();

        var table = Ui.NewTable("Role", "Branch", "Name", "Username");
        foreach (var a in accounts) table.AddRow(a.Role, Ui.Esc(a.Branch), Ui.Esc(a.FullName), $"[bold]{Ui.Esc(a.Username)}[/]");
        table.Title = new TableTitle("[bold green]Demo accounts[/]");
        table.Caption = new TableTitle($"[yellow]Every demo account uses the password[/] [bold]{SeedData.DemoPassword}[/]");
        AnsiConsole.Write(table);
        Ui.Pause();
    }
}
