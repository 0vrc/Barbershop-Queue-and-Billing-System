using System.Globalization;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace Barbershop.UI;

/// <summary>Thrown when the user leaves a required field blank to cancel the current operation.</summary>
public class InputCancelledException : Exception
{
    public InputCancelledException() : base("Operation cancelled.") { }
}

public static class Theme
{
    public const string Primary = "deepskyblue1";
    public const string Accent = "aqua";
    public const string Success = "green";
    public const string Error = "red";
    public const string Warning = "yellow";
    public const string Muted = "grey";

    public static readonly Style Highlight = new(Color.Black, Color.DeepSkyBlue1, Decoration.Bold);
    public static readonly Style Border = new(Color.DeepSkyBlue4);
    public static readonly Color[] ChartColors =
    {
        Color.DeepSkyBlue1, Color.Green, Color.Gold1, Color.MediumPurple1, Color.Orange1, Color.Aqua, Color.HotPink, Color.SpringGreen2,
        Color.SkyBlue1, Color.Yellow, Color.Plum1, Color.LightSalmon1
    };
}

/// <summary>Formatting for money, dates and coloured status labels.</summary>
public static class Fmt
{
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    public static string CurrencySymbol { get; set; } = "₱";

    public static string Money(decimal amount) =>
        amount < 0 ? $"-{CurrencySymbol}{(-amount).ToString("N2", Culture)}" : $"{CurrencySymbol}{amount.ToString("N2", Culture)}";

    public static string MoneyShort(double amount) => $"{CurrencySymbol}{amount.ToString("N0", Culture)}";

    public static string Date(DateTime value) => value.ToString("MMM dd, yyyy", Culture);
    public static string DateAndTime(DateTime value) => value.ToString("MMM dd, yyyy h:mm tt", Culture);
    public static string DateAndTime(DateTime? value) => value.HasValue ? DateAndTime(value.Value) : "-";
    public static string Time(DateTime? value) => value?.ToString("h:mm tt", Culture) ?? "-";
    public static string Minutes(double minutes) => minutes < 60 ? $"{minutes:0} min" : $"{(int)(minutes / 60)} hr {minutes % 60:0} min";

    public static string Status(QueueStatus status) => status switch
    {
        QueueStatus.Waiting => "[yellow]Waiting[/]",
        QueueStatus.Assigned => "[aqua]Assigned[/]",
        QueueStatus.Accepted => "[deepskyblue1]Accepted[/]",
        QueueStatus.InService => "[orange1]In Service[/]",
        QueueStatus.Completed => "[green]Completed[/]",
        QueueStatus.Paid => "[bold green]Paid[/]",
        QueueStatus.Skipped => "[grey]Skipped[/]",
        _ => "[red]Cancelled[/]"
    };

    public static string Status(PaymentStatus status) => status switch
    {
        PaymentStatus.Pending => "[yellow]Pending[/]",
        PaymentStatus.Paid => "[green]Paid[/]",
        PaymentStatus.Voided => "[red]Voided[/]",
        _ => "[orange1]Refunded[/]"
    };

    public static string Status(AccountStatus status) => status == AccountStatus.Active ? "[green]Active[/]" : "[red]Inactive[/]";
    public static string Status(BranchStatus status) => status == BranchStatus.Active ? "[green]Active[/]" : "[red]Inactive[/]";

    public static string Status(BarberAvailability availability) => availability switch
    {
        BarberAvailability.Available => "[green]Available[/]",
        BarberAvailability.Busy => "[yellow]Busy[/]",
        BarberAvailability.OnBreak => "[orange1]On Break[/]",
        _ => "[red]Off Duty[/]"
    };
}

/// <summary>Shared Spectre.Console building blocks: screens, messages, prompts, menus and tables.</summary>
public static class Ui
{
    public const string BackLabel = "« Back";

    public static string BusinessName { get; set; } = "Barbershop Management System";

    /// <summary>Set after a data restore so every open menu closes and the user returns to the welcome screen.</summary>
    public static bool LogoutRequested { get; set; }

    public static string Esc(string? text) => Markup.Escape(text ?? "");

    // ----- Screens and messages -----

    public static void Screen(string title, string breadcrumb)
    {
        AnsiConsole.Clear();
        AnsiConsole.Write(new Rule($"[bold {Theme.Primary}]{Esc(BusinessName.ToUpperInvariant())}[/]")
        {
            Justification = Justify.Left,
            Style = Style.Parse(Theme.Muted)
        });
        AnsiConsole.MarkupLine($"[{Theme.Muted}]{Esc(breadcrumb.ToUpperInvariant())}[/]  [grey50]·  {Esc(Fmt.DateAndTime(DateTime.Now))}[/]");
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[bold {Theme.Accent}]{Esc(title.ToUpperInvariant())}[/]") { Style = Theme.Border });
        AnsiConsole.WriteLine();
    }

    public static void Success(string message) => AnsiConsole.MarkupLine($"[{Theme.Success}]✔ {Esc(message)}[/]");
    public static void Error(string message) => AnsiConsole.MarkupLine($"[{Theme.Error}]✖ {Esc(message)}[/]");
    public static void Warning(string message) => AnsiConsole.MarkupLine($"[{Theme.Warning}]! {Esc(message)}[/]");
    public static void Info(string message) => AnsiConsole.MarkupLine($"[{Theme.Accent}]›[/] {Esc(message)}");
    public static void Empty(string message) => AnsiConsole.Write(new Panel(new Markup($"[{Theme.Muted}]{Esc(message)}[/]")) { Border = BoxBorder.Rounded, BorderStyle = Style.Parse(Theme.Muted) });

    public static void FormHint() =>
        AnsiConsole.MarkupLine($"[{Theme.Muted}]Tip: leave a required field blank and press Enter to cancel.[/]\n");

    public static void Pause()
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Markup($"[{Theme.Muted}]Press any key to continue...[/]");
        AnsiConsole.Console.Input.ReadKey(true);
        AnsiConsole.WriteLine();
    }

    /// <summary>Runs one menu action and turns every expected failure into a friendly message instead of a crash.</summary>
    public static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (InputCancelledException)
        {
            AnsiConsole.WriteLine();
            Warning("Operation cancelled. Nothing was changed.");
            Pause();
        }
        catch (UnauthorizedAccessException ex)
        {
            AnsiConsole.WriteLine();
            Error("Access denied: " + ex.Message);
            Pause();
        }
        catch (BusinessRuleException ex)
        {
            AnsiConsole.WriteLine();
            Error(ex.Message);
            Pause();
        }
        catch (IOException ex)
        {
            AnsiConsole.WriteLine();
            Error("A file could not be read or written: " + ex.Message);
            Pause();
        }
    }

    // ----- Menus -----

    public static void MenuLoop(Action header, string exitLabel, params (string Label, Action Action)[] options)
    {
        while (!LogoutRequested)
        {
            header();
            var labels = options.Select(o => o.Label).Append(exitLabel).ToList();
            var choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
                .Title($"[bold]Select an option:[/]")
                .PageSize(15)
                .HighlightStyle(Theme.Highlight)
                .WrapAround()
                .UseConverter(label => label == exitLabel ? $"[{Theme.Muted}]{Esc(label)}[/]" : Esc(label))
                .AddChoices(labels));

            if (choice == exitLabel)
            {
                if (exitLabel == "Logout" && !Confirm("Are you sure you want to log out?", true)) continue;
                return;
            }
            Run(options.First(o => o.Label == choice).Action);
        }
    }

    public static string Choose(string title, IEnumerable<string> options)
    {
        return AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title($"[bold]{Esc(title)}[/]")
            .PageSize(12)
            .HighlightStyle(Theme.Highlight)
            .UseConverter(Esc)
            .AddChoices(options));
    }

    /// <summary>Lets the user pick one item (type to search). Returns null when "Back" is chosen.</summary>
    public static T? Select<T>(string title, IReadOnlyList<T> items, Func<T, string> display, string? emptyMessage = null) where T : class
    {
        if (items.Count == 0)
        {
            Warning(emptyMessage ?? "There is nothing to choose from.");
            Pause();
            return null;
        }
        var prompt = new SelectionPrompt<int>()
            .Title($"[bold]{Esc(title)}[/] [{Theme.Muted}](type to search)[/]")
            .PageSize(12)
            .HighlightStyle(Theme.Highlight)
            .MoreChoicesText($"[{Theme.Muted}](Move up and down to see more)[/]")
            .EnableSearch()
            .UseConverter(i => i < 0 ? $"[{Theme.Muted}]{BackLabel}[/]" : display(items[i]));
        prompt.AddChoices(Enumerable.Range(0, items.Count));
        prompt.AddChoice(-1);
        int index = AnsiConsole.Prompt(prompt);
        return index < 0 ? null : items[index];
    }

    public static T? SelectEnum<T>(string title, IEnumerable<T> values, Func<T, string> display) where T : struct, Enum
    {
        var list = values.ToList();
        var prompt = new SelectionPrompt<int>()
            .Title($"[bold]{Esc(title)}[/]")
            .HighlightStyle(Theme.Highlight)
            .UseConverter(i => i < 0 ? $"[{Theme.Muted}]{BackLabel}[/]" : Esc(display(list[i])));
        prompt.AddChoices(Enumerable.Range(0, list.Count));
        prompt.AddChoice(-1);
        int index = AnsiConsole.Prompt(prompt);
        return index < 0 ? null : list[index];
    }

    /// <summary>Multi-select with optional groups (e.g. service categories). Returns the selected item indices.</summary>
    public static List<int> MultiSelect(string title, IReadOnlyList<string> labels, IReadOnlyList<string>? groups = null,
        IReadOnlyList<int>? groupOfItem = null, IEnumerable<int>? preselected = null, bool required = true)
    {
        var prompt = new MultiSelectionPrompt<int>()
            .Title($"[bold]{Esc(title)}[/]")
            .PageSize(15)
            .HighlightStyle(Theme.Highlight)
            .Required(required)
            .MoreChoicesText($"[{Theme.Muted}](Move up and down to see more)[/]")
            .InstructionsText($"[{Theme.Muted}](Press [/][{Theme.Accent}]<space>[/][{Theme.Muted}] to select, [/][{Theme.Success}]<enter>[/][{Theme.Muted}] to confirm)[/]")
            .UseConverter(i => i < 0 ? $"[bold {Theme.Accent}]{Esc(groups![-i - 1])}[/]" : labels[i]);

        if (groups != null && groupOfItem != null)
        {
            for (int g = 0; g < groups.Count; g++)
            {
                var children = Enumerable.Range(0, labels.Count).Where(i => groupOfItem[i] == g).ToList();
                if (children.Count > 0) prompt.AddChoiceGroup(-g - 1, children);
            }
        }
        else
        {
            prompt.AddChoices(Enumerable.Range(0, labels.Count));
        }

        foreach (var i in preselected ?? Enumerable.Empty<int>()) prompt.Select(i);
        return AnsiConsole.Prompt(prompt).Where(i => i >= 0).ToList();
    }

    public static bool Confirm(string message, bool defaultValue = false) =>
        AnsiConsole.Prompt(new ConfirmationPrompt($"[{Theme.Warning}]{Esc(message)}[/]") { DefaultValue = defaultValue });

    // ----- Text input -----

    /// <summary>Asks for a required value. A blank answer cancels the operation.</summary>
    public static string AskRequired(string label, Func<string, string?>? validate = null)
    {
        while (true)
        {
            var value = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}:[/]").AllowEmpty()).Trim();
            if (value.Length == 0) throw new InputCancelledException();
            var error = validate?.Invoke(value);
            if (error == null) return value;
            Error(error);
        }
    }

    /// <summary>Asks for an optional value. Returns null when left blank.</summary>
    public static string? AskOptional(string label, Func<string, string?>? validate = null)
    {
        while (true)
        {
            var value = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/] [{Theme.Muted}](optional)[/]:").AllowEmpty()).Trim();
            if (value.Length == 0) return null;
            var error = validate?.Invoke(value);
            if (error == null) return value;
            Error(error);
        }
    }

    /// <summary>Edit prompt: shows the current value and keeps it when left blank.</summary>
    public static string AskEdit(string label, string current, Func<string, string?>? validate = null)
    {
        while (true)
        {
            var value = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/] [{Theme.Muted}]({Esc(current)})[/]:").AllowEmpty()).Trim();
            if (value.Length == 0) return current;
            var error = validate?.Invoke(value);
            if (error == null) return value;
            Error(error);
        }
    }

    /// <summary>Masked password input: every character shows as '*'. Backspace and Enter work as usual.</summary>
    public static string AskPassword(string label)
    {
        var value = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}:[/]").Secret('*').AllowEmpty());
        if (value.Length == 0) throw new InputCancelledException();
        return value;
    }

    /// <summary>Asks for a new password twice and validates strength.</summary>
    public static string AskNewPassword(Func<string, string?> validate, string label = "Password")
    {
        while (true)
        {
            var password = AskPassword(label);
            var error = validate(password);
            if (error != null) { Error(error); continue; }
            if (AskPassword($"Confirm {label.ToLowerInvariant()}") == password) return password;
            Error("Passwords do not match. Please try again.");
        }
    }

    public static decimal AskDecimal(string label, decimal min, decimal max, decimal? current = null)
    {
        while (true)
        {
            var hint = current.HasValue ? $" [{Theme.Muted}]({Esc(Fmt.Money(current.Value))})[/]" : "";
            var text = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/]{hint}:").AllowEmpty()).Trim();
            if (text.Length == 0)
            {
                if (current.HasValue) return current.Value;
                throw new InputCancelledException();
            }
            var cleaned = text.Replace(Fmt.CurrencySymbol, "").Replace("₱", "").Replace("PHP", "", StringComparison.OrdinalIgnoreCase).Replace(",", "").Trim();
            if (!decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                Error("Please enter a valid number (e.g. 150 or 150.50).");
            else if (decimal.Round(value, 2) != value)
                Error("Use at most two decimal places.");
            else if (value < min || value > max)
                Error($"Enter a value from {min:N2} to {max:N2}.");
            else
                return value;
        }
    }

    public static int AskInt(string label, int min, int max, int? current = null)
    {
        while (true)
        {
            var hint = current.HasValue ? $" [{Theme.Muted}]({current})[/]" : "";
            var text = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/]{hint}:").AllowEmpty()).Trim();
            if (text.Length == 0)
            {
                if (current.HasValue) return current.Value;
                throw new InputCancelledException();
            }
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) Error("Please enter a whole number.");
            else if (value < min || value > max) Error($"Enter a number from {min} to {max}.");
            else return value;
        }
    }

    public static DateTime AskDate(string label, DateTime defaultValue)
    {
        string[] formats = { "yyyy-MM-dd", "MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy" };
        while (true)
        {
            var text = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/] [{Theme.Muted}](MM/DD/YYYY, blank = {defaultValue:MM/dd/yyyy})[/]:").AllowEmpty()).Trim();
            if (text.Length == 0) return defaultValue.Date;
            if (System.DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date.Date;
            Error("Enter a date like 12/10/2026.");
        }
    }

    public static TimeOnly AskTime(string label, TimeOnly current)
    {
        string[] formats = { "H:mm", "HH:mm", "h:mm tt", "h:mmtt", "h tt", "htt" };
        while (true)
        {
            var text = AnsiConsole.Prompt(new TextPrompt<string>($"[{Theme.Accent}]{Esc(label)}[/] [{Theme.Muted}]({current:h:mm tt})[/]:").AllowEmpty()).Trim();
            if (text.Length == 0) return current;
            if (TimeOnly.TryParseExact(text.ToUpperInvariant(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return time;
            Error("Enter a time like 9:00 AM or 18:30.");
        }
    }

    // ----- Tables and layout -----

    public static Table NewTable(params string[] columns)
    {
        var table = new Table { Border = TableBorder.Rounded, BorderStyle = Theme.Border, Expand = false };
        foreach (var column in columns)
        {
            bool right = column.StartsWith('>');
            var tableColumn = new TableColumn($"[bold {Theme.Accent}]{Esc(right ? column[1..] : column)}[/]");
            if (right) tableColumn.RightAligned();
            table.AddColumn(tableColumn);
        }
        return table;
    }

    /// <summary>Shows rows page by page. Column names starting with '>' are right-aligned. Cells are markup.</summary>
    public static void ShowPaged(Action header, string[] columns, IReadOnlyList<string[]> rows, string emptyMessage = "No records found.", int pageSize = 12, string? footer = null, Action? afterTable = null)
    {
        int pages = Math.Max(1, (rows.Count + pageSize - 1) / pageSize);
        int page = 0;
        while (true)
        {
            header();
            if (rows.Count == 0)
            {
                Empty(emptyMessage);
                Pause();
                return;
            }

            var table = NewTable(columns);
            foreach (var row in rows.Skip(page * pageSize).Take(pageSize)) table.AddRow(row);
            table.Caption = new TableTitle($"[{Theme.Muted}]Page {page + 1} of {pages} · {rows.Count} record(s)[/]");
            AnsiConsole.Write(table);
            if (footer != null) AnsiConsole.MarkupLine(footer);
            afterTable?.Invoke();

            if (pages == 1)
            {
                Pause();
                return;
            }

            var options = new List<string>();
            if (page < pages - 1) options.Add("Next page »");
            if (page > 0) options.Add("« Previous page");
            options.Add("Done");
            var choice = Choose("Navigate", options);
            if (choice == "Done") return;
            page += choice.StartsWith("Next") ? 1 : -1;
        }
    }

    public static Panel StatCard(string label, string value, string color = Theme.Primary) =>
        new(new Markup($"[{Theme.Muted}]{Esc(label)}[/]\n[bold {color}]{Esc(value)}[/]"))
        {
            Border = BoxBorder.Rounded,
            BorderStyle = Style.Parse(color),
            Padding = new Padding(2, 0, 2, 0)
        };

    public static void Cards(params IRenderable[] cards) => AnsiConsole.Write(new Columns(cards) { Expand = false });

    /// <summary>A two-column label/value grid inside a titled panel.</summary>
    public static Panel InfoPanel(string title, IEnumerable<(string Label, string Value)> rows, string color = Theme.Primary)
    {
        var grid = new Grid().AddColumn(new GridColumn().NoWrap().PadRight(3)).AddColumn();
        foreach (var (label, value) in rows) grid.AddRow($"[{Theme.Muted}]{Esc(label)}[/]", value);
        return new Panel(grid)
        {
            Header = new PanelHeader($"[bold {color}] {Esc(title)} [/]"),
            Border = BoxBorder.Rounded,
            BorderStyle = Style.Parse(color),
            Padding = new Padding(2, 1, 2, 1)
        };
    }

    public static BarChart MoneyBarChart(string label, IEnumerable<(string Label, decimal Value)> items, int width = 70)
    {
        var chart = new BarChart()
            .Width(Math.Min(width, Math.Max(40, AnsiConsole.Profile.Width - 4)))
            .Label($"[bold {Theme.Accent}]{Esc(label)}[/]")
            .CenterLabel()
            .UseValueFormatter(v => Fmt.MoneyShort(v));
        int i = 0;
        foreach (var (itemLabel, value) in items)
            chart.AddItem(Esc(itemLabel), (double)value, Theme.ChartColors[i++ % Theme.ChartColors.Length]);
        return chart;
    }

    public static BreakdownChart Breakdown(IEnumerable<(string Label, double Value)> items, bool money)
    {
        var chart = new BreakdownChart()
            .Width(Math.Min(90, Math.Max(40, AnsiConsole.Profile.Width - 4)))
            .ShowPercentage();
        if (money) chart.UseValueFormatter(v => Fmt.MoneyShort(v));
        int i = 0;
        foreach (var (label, value) in items)
            if (value > 0) chart.AddItem(Esc(label), value, Theme.ChartColors[i++ % Theme.ChartColors.Length]);
        return chart;
    }
}
