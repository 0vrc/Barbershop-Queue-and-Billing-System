using System.Text;
using Spectre.Console;

namespace Barbershop.UI;

/// <summary>Billing, payments, receipts, transaction history, voids and refunds.</summary>
public class BillingScreen : ScreenBase
{
    private readonly string? _branchId;

    /// <param name="branchId">The branch to bill for; null for the owner viewing every branch.</param>
    public BillingScreen(BarbershopSystem sys, Session session, string crumb, string? branchId) : base(sys, session, crumb + " › Billing")
    {
        _branchId = branchId;
    }

    private string BillingBranch => _branchId ?? throw new BusinessRuleException("Choose a branch first.");

    /// <summary>Branch manager: billing and transactions in one menu.</summary>
    public void RunManagerMenu() => Ui.MenuLoop(() => Header("Billing & Transactions", BranchName(_branchId)), "Back",
        ("View Completed Services", ShowCompletedServices),
        ("Create Customer Bill", CreateBill),
        ("View Pending Payments", ShowPending),
        ("Process Payment", ProcessPayment),
        ("View Transaction History", () => ShowTransactions(Sys.Billing.GetTransactions(Session), "Transaction History")),
        ("Search Transaction", SearchTransaction),
        ("View Transaction Details", () => WithTransaction(ShowDetails)),
        ("Print Receipt", PrintReceipt),
        ("Void / Refund Transaction", VoidOrRefund));

    /// <summary>Owner: transaction history across all branches.</summary>
    public void RunOwnerHistory() => Ui.MenuLoop(() => Header("Transaction History"), "Back",
        ("View All Transactions", () => ShowTransactions(Sys.Billing.GetTransactions(Session), "All Transactions")),
        ("Search Transaction ID", SearchTransaction),
        ("Filter by Branch", FilterByBranch),
        ("Filter by Date", FilterByDate),
        ("Filter by Payment Method", FilterByMethod),
        ("View Transaction Details", () => WithTransaction(ShowDetails)),
        ("View Receipt", PrintReceipt),
        ("Void / Refund Transaction", VoidOrRefund));

    // ----- Billing -----

    public void ShowCompletedServices()
    {
        var entries = Sys.Billing.GetBillableEntries(Session, BillingBranch);
        var rows = entries.Select(q => new[]
        {
            $"[bold]{q.QueueNumber}[/]", Esc(q.CustomerName), Esc(Sys.Queue.ServiceNames(q)), Esc(EmployeeName(q.BarberId)),
            Fmt.DateAndTime(q.CompletedAt), Fmt.Money(Sys.Queue.EstimatedTotal(q))
        }).ToList();
        Ui.ShowPaged(() => Header("Completed Services Awaiting a Bill", BranchName(_branchId)),
            new[] { "Queue", "Customer", "Services", "Barber", "Completed", ">Amount" }, rows, "No completed services are waiting to be billed.");
    }

    public void CreateBill()
    {
        Header("Create Customer Bill", BranchName(_branchId));
        var entries = Sys.Billing.GetBillableEntries(Session, BillingBranch);
        var entry = Ui.Select("Select a completed service", entries,
            q => $"[bold]{q.QueueNumber}[/]  {Esc(q.CustomerName)} [grey]· {Esc(Sys.Queue.ServiceNames(q))}[/]  {Fmt.Money(Sys.Queue.EstimatedTotal(q))}",
            "No completed services are waiting to be billed.");
        if (entry == null) return;

        var transaction = Sys.Billing.CreateBill(Session, entry);
        Ui.Success($"Bill {transaction.Id} created.");
        PaymentFlow(transaction);
    }

    public void ShowPending()
    {
        var pending = Sys.Billing.GetPending(Session, BillingBranch);
        var rows = pending.Select(t => new[]
        {
            t.Id, t.QueueNumber, Esc(t.CustomerName), Esc(t.BarberName), Fmt.DateAndTime(t.CreatedAt), Fmt.Money(t.Total)
        }).ToList();
        Ui.ShowPaged(() => Header("Pending Payments", BranchName(_branchId)),
            new[] { "Transaction", "Queue", "Customer", "Barber", "Billed", ">Amount Due" }, rows, "There are no unpaid bills.",
            footer: pending.Count > 0 ? $"[bold]Total outstanding:[/] [yellow]{Fmt.Money(pending.Sum(t => t.Total))}[/] [grey](not counted as revenue until paid)[/]" : null);
    }

    public void ProcessPayment()
    {
        Header("Process Payment", BranchName(_branchId));
        var pending = Sys.Billing.GetPending(Session, BillingBranch);
        var transaction = Ui.Select("Select an unpaid bill", pending,
            t => $"{t.Id}  [bold]{Esc(t.CustomerName)}[/] [grey]· {t.QueueNumber}[/]  {Fmt.Money(t.Total)}",
            "There are no unpaid bills. Create a bill from a completed service first.");
        if (transaction != null) PaymentFlow(transaction);
    }

    private void PaymentFlow(Transaction transaction)
    {
        while (true)
        {
            Header("Customer Billing", BranchName(transaction.BranchId));
            AnsiConsole.Write(BuildBill(transaction));
            AnsiConsole.WriteLine();

            var next = Ui.Choose("Next step", new[] { "Proceed to Payment", "Apply Discount", "Leave Unpaid for Now" });
            if (next == "Leave Unpaid for Now")
            {
                Ui.Warning($"{transaction.Id} remains pending. You can finish it later under 'Process Payment'.");
                Ui.Pause();
                return;
            }
            if (next == "Apply Discount")
            {
                Ui.Run(() => ApplyDiscount(transaction));
                continue;
            }
            if (TryCollectPayment(transaction)) return;
        }
    }

    /// <summary>Collects and confirms payment. Returns true when the transaction was paid.</summary>
    private bool TryCollectPayment(Transaction transaction)
    {
        var method = Ui.SelectEnum("Payment method", Enum.GetValues<PaymentMethod>(), m => m.Label());
        if (method == null) return false;

        decimal received = transaction.Total;
        string? reference = null;
        bool confirmed = false;
        AnsiConsole.MarkupLine($"\nAmount due: [bold green]{Fmt.Money(transaction.Total)}[/]");
        if (method == PaymentMethod.Cash)
        {
            while (true)
            {
                received = Ui.AskDecimal("Amount received", 0, 1_000_000);
                if (received >= transaction.Total) break;
                Ui.Error($"Insufficient payment. The customer still owes {Fmt.Money(transaction.Total - received)}.");
            }
            AnsiConsole.MarkupLine($"Change: [bold yellow]{Fmt.Money(received - transaction.Total)}[/]");
        }
        else
        {
            reference = Ui.AskRequired($"{method} reference number", Validation.CheckReference);
            Ui.Warning($"This program cannot check {method} payments. Verify it yourself on the {method} merchant app or SMS before confirming.");
            confirmed = Ui.Confirm($"Have you verified a {method} payment of {Fmt.Money(transaction.Total)} with reference {reference}?");
            if (!confirmed)
            {
                Ui.Warning("Payment not confirmed. The bill stays unpaid.");
                Ui.Pause();
                return false;
            }
        }

        AnsiConsole.WriteLine();
        var decision = Ui.Choose("Finalize", new[] { "Confirm Payment", "Cancel" });
        if (decision == "Cancel") return false;

        var payment = Sys.Billing.ProcessPayment(Session, transaction, method.Value, received, reference, confirmed);
        Header("Payment Complete", BranchName(transaction.BranchId));
        Ui.Success($"Payment recorded for {transaction.Id} ({payment.Method}).");
        AnsiConsole.WriteLine();
        ShowReceipt(transaction);
        return true;
    }

    private void ApplyDiscount(Transaction transaction)
    {
        var type = Ui.SelectEnum("Discount type", Enum.GetValues<DiscountType>(), t => t switch
        {
            DiscountType.SeniorCitizen or DiscountType.PWD => $"{t.Label()} ({Data.Settings.SeniorPwdDiscountPercent:0.##}%)",
            DiscountType.None => "No discount (remove discount)",
            _ => t.Label()
        });
        if (type == null) return;

        Ui.FormHint();
        decimal value = 0;
        string? note = null;
        switch (type.Value)
        {
            case DiscountType.SeniorCitizen:
            case DiscountType.PWD:
                note = Ui.AskRequired($"{type.Value.Label()} ID number", v => Validation.CheckText(v, 30, "ID number"));
                break;
            case DiscountType.Percentage:
                value = Ui.AskDecimal("Discount percentage", 0.01m, 100);
                note = Ui.AskOptional("Reason", v => Validation.CheckText(v, 80, "Reason"));
                break;
            case DiscountType.FixedAmount:
                value = Ui.AskDecimal("Discount amount", 0.01m, transaction.Subtotal);
                note = Ui.AskOptional("Reason", v => Validation.CheckText(v, 80, "Reason"));
                break;
        }

        User? approver = null;
        if (Sys.Billing.NeedsApproval(Session, transaction, type.Value, value))
        {
            Ui.Warning($"Discounts above {Data.Settings.CashierMaxDiscountPercent:0.##}% need approval from the branch manager or owner.");
            var username = Ui.AskRequired("Approver username");
            var password = Ui.AskPassword("Approver password");
            approver = Sys.Auth.VerifyApprover(username, password, transaction.BranchId);
        }

        Sys.Billing.ApplyDiscount(Session, transaction, type.Value, value, note, approver);
        Ui.Success($"Discount applied: {Fmt.Money(transaction.DiscountAmount)}. New total: {Fmt.Money(transaction.Total)}.");
        Ui.Pause();
    }

    private Panel BuildBill(Transaction t)
    {
        var info = new Grid().AddColumn(new GridColumn().PadRight(3)).AddColumn();
        info.AddRow("[grey]Transaction ID[/]", $"[bold]{t.Id}[/]");
        info.AddRow("[grey]Customer[/]", Esc(t.CustomerName));
        info.AddRow("[grey]Queue Number[/]", t.QueueNumber);
        info.AddRow("[grey]Branch[/]", Esc(BranchName(t.BranchId)));
        info.AddRow("[grey]Barber[/]", Esc(t.BarberName));
        info.AddRow("[grey]Status[/]", Fmt.Status(t.Status));

        var items = AmountGrid();
        items.AddRow("[bold]SERVICE[/]", "[bold]PRICE[/]");
        AddSeparator(items);
        foreach (var item in t.Items) items.AddRow(Esc(item.ServiceName), Fmt.Money(item.Price));
        AddSeparator(items);
        items.AddRow("Subtotal", Fmt.Money(t.Subtotal));
        var discountLabel = t.DiscountType == DiscountType.None ? "Discount" : $"Discount ({t.DiscountType.Label()})";
        items.AddRow(discountLabel, t.DiscountAmount > 0 ? $"[yellow]-{Fmt.Money(t.DiscountAmount)}[/]" : Fmt.Money(0));
        AddSeparator(items);
        items.AddRow("[bold]TOTAL[/]", $"[bold green]{Fmt.Money(t.Total)}[/]");
        if (t.DiscountNote != null) info.AddRow("[grey]Discount Note[/]", Esc(t.DiscountNote));

        return new Panel(new Rows(info, new Text(""), items))
        {
            Header = new PanelHeader("[bold aqua] CUSTOMER BILLING [/]", Justify.Center),
            Border = BoxBorder.Double,
            BorderStyle = Theme.Border,
            Padding = new Padding(2, 1, 2, 1)
        };
    }

    private const int LabelWidth = 30;
    private const int AmountWidth = 14;

    /// <summary>A fixed-width two-column grid (label, right-aligned amount) so bills and receipts stay compact.</summary>
    private static Grid AmountGrid() => new Grid()
        .AddColumn(new GridColumn { Width = LabelWidth, Padding = new Padding(0, 0, 0, 0) })
        .AddColumn(new GridColumn { Width = AmountWidth, Padding = new Padding(0, 0, 0, 0), Alignment = Justify.Right });

    private static void AddSeparator(Grid grid) =>
        grid.AddRow($"[grey]{new string('─', LabelWidth)}[/]", $"[grey]{new string('─', AmountWidth)}[/]");

    private static Markup Separator() => new($"[grey]{new string('─', LabelWidth + AmountWidth)}[/]");

    // ----- Receipts -----

    private void ShowReceipt(Transaction transaction)
    {
        AnsiConsole.Write(Align.Center(BuildReceipt(transaction)));
        AnsiConsole.WriteLine();
        if (Ui.Confirm("Save a copy of this receipt as a text file?"))
        {
            var path = SaveReceiptFile(transaction);
            Ui.Success($"Receipt saved to {path}");
        }
        Ui.Pause();
    }

    private Panel BuildReceipt(Transaction t)
    {
        var settings = Data.Settings;
        var branch = Sys.Branches.Find(t.BranchId);
        var payment = Sys.Billing.GetPayment(t);

        var lines = new List<Spectre.Console.Rendering.IRenderable>
        {
            new Markup($"[bold]{Esc(settings.BusinessName.ToUpperInvariant())}[/]") { Justification = Justify.Center },
            new Markup($"[bold aqua]{Esc(branch?.Name.ToUpperInvariant() ?? "")}[/]") { Justification = Justify.Center },
            new Markup($"[grey]{Esc(branch?.Location)}[/]") { Justification = Justify.Center },
            new Markup("[bold]TRANSACTION RECEIPT[/]") { Justification = Justify.Center },
        };
        if (!string.IsNullOrWhiteSpace(settings.ReceiptHeaderNote))
            lines.Add(new Markup($"[grey]{Esc(settings.ReceiptHeaderNote)}[/]") { Justification = Justify.Center });
        lines.Add(Separator());

        var info = new Grid().AddColumn(new GridColumn().PadRight(2)).AddColumn();
        info.AddRow("Transaction:", t.Id);
        info.AddRow("Date:", Fmt.DateAndTime(t.PaidAt ?? t.CreatedAt));
        info.AddRow("Queue No.:", t.QueueNumber);
        info.AddRow("Customer:", Esc(t.CustomerName));
        if (settings.ReceiptShowBarber) info.AddRow("Barber:", Esc(t.BarberName));
        lines.Add(info);
        lines.Add(Separator());

        var items = AmountGrid();
        foreach (var item in t.Items) items.AddRow(Esc(item.ServiceName), Fmt.Money(item.Price));
        if (t.DiscountAmount > 0)
        {
            items.AddRow("Subtotal", Fmt.Money(t.Subtotal));
            items.AddRow($"Less: {t.DiscountType.Label()} discount", $"-{Fmt.Money(t.DiscountAmount)}");
        }
        AddSeparator(items);
        items.AddRow("[bold]TOTAL[/]", $"[bold]{Fmt.Money(t.Total)}[/]");
        lines.Add(items);
        lines.Add(new Text(""));

        var pay = AmountGrid();
        if (payment != null)
        {
            pay.AddRow("Payment:", payment.Method.ToString().ToUpperInvariant());
            if (payment.ReferenceNumber != null) pay.AddRow("Reference:", Esc(payment.ReferenceNumber));
            pay.AddRow("Received:", Fmt.Money(payment.AmountReceived));
            pay.AddRow("Change:", Fmt.Money(payment.Change));
        }
        pay.AddRow("Payment Status:", t.Status switch
        {
            PaymentStatus.Paid => "[bold green]PAID[/]",
            PaymentStatus.Refunded => "[bold orange1]REFUNDED[/]",
            PaymentStatus.Voided => "[bold red]VOID[/]",
            _ => "[bold yellow]UNPAID[/]"
        });
        lines.Add(pay);
        lines.Add(new Text(""));
        lines.Add(new Markup($"[italic]{Esc(settings.ReceiptFooter)}[/]") { Justification = Justify.Center });
        lines.Add(new Markup("[grey]Transaction receipt only — not a BIR\nofficial receipt or sales invoice.[/]") { Justification = Justify.Center });

        return new Panel(new Rows(lines)) { Border = BoxBorder.Double, BorderStyle = Style.Parse("white"), Padding = new Padding(2, 1, 2, 1) };
    }

    private string SaveReceiptFile(Transaction t)
    {
        var settings = Data.Settings;
        var branch = Sys.Branches.Find(t.BranchId);
        var payment = Sys.Billing.GetPayment(t);
        const int width = 44;
        string Center(string s) => s.Length >= width ? s : s.PadLeft((width + s.Length) / 2).PadRight(width);
        string Line(string left, string right) => left + right.PadLeft(Math.Max(1, width - left.Length));
        var rule = new string('-', width);

        var sb = new StringBuilder();
        sb.AppendLine(new string('=', width));
        sb.AppendLine(Center(settings.BusinessName.ToUpperInvariant()));
        sb.AppendLine(Center(branch?.Name.ToUpperInvariant() ?? ""));
        sb.AppendLine(Center(branch?.Location ?? ""));
        sb.AppendLine(Center("TRANSACTION RECEIPT"));
        sb.AppendLine(new string('=', width));
        sb.AppendLine($"Transaction: {t.Id}");
        sb.AppendLine($"Date: {Fmt.DateAndTime(t.PaidAt ?? t.CreatedAt)}");
        sb.AppendLine($"Customer: {t.CustomerName}");
        if (settings.ReceiptShowBarber) sb.AppendLine($"Barber: {t.BarberName}");
        sb.AppendLine(rule);
        foreach (var item in t.Items) sb.AppendLine(Line(item.ServiceName, Fmt.Money(item.Price)));
        if (t.DiscountAmount > 0) sb.AppendLine(Line($"Less: {t.DiscountType.Label()} discount", "-" + Fmt.Money(t.DiscountAmount)));
        sb.AppendLine(rule);
        sb.AppendLine(Line("TOTAL", Fmt.Money(t.Total)));
        if (payment != null)
        {
            sb.AppendLine();
            sb.AppendLine($"Payment: {payment.Method.ToString().ToUpperInvariant()}");
            if (payment.ReferenceNumber != null) sb.AppendLine($"Reference: {payment.ReferenceNumber}");
            sb.AppendLine(Line("Received:", Fmt.Money(payment.AmountReceived)));
            sb.AppendLine(Line("Change:", Fmt.Money(payment.Change)));
        }
        sb.AppendLine();
        sb.AppendLine($"Payment Status: {(t.Status == PaymentStatus.Paid ? "PAID" : t.Status.ToString().ToUpperInvariant())}");
        sb.AppendLine();
        sb.AppendLine(Center(settings.ReceiptFooter));
        sb.AppendLine(Center("Not a BIR official receipt/invoice."));
        sb.AppendLine(new string('=', width));

        var folder = Path.Combine(Directory.GetParent(Data.DataDirectory)?.FullName ?? Data.DataDirectory, "Receipts");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{t.Id}.txt");
        File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        return path;
    }

    public void PrintReceipt()
    {
        Header("Receipt");
        var transaction = PickTransaction(t => t.Status is PaymentStatus.Paid or PaymentStatus.Refunded);
        if (transaction == null) return;
        Header("Receipt", transaction.Id);
        ShowReceipt(transaction);
    }

    // ----- History -----

    private Transaction? PickTransaction(Func<Transaction, bool> filter)
    {
        var how = Ui.Choose("Find the transaction", new[] { "Enter transaction ID", "Choose from recent transactions", Ui.BackLabel });
        if (how == Ui.BackLabel) return null;
        if (how == "Enter transaction ID")
        {
            Ui.FormHint();
            var id = Ui.AskRequired("Transaction ID (e.g. TXN-00001 or 1)");
            var found = Sys.Billing.Find(Session, id) ?? throw new BusinessRuleException($"Transaction '{id}' was not found.");
            if (!filter(found)) throw new BusinessRuleException($"{found.Id} is {found.Status} and cannot be used for this action.");
            return found;
        }
        var recent = Sys.Billing.GetTransactions(Session, _branchId).Where(filter).Take(50).ToList();
        return Ui.Select("Recent transactions", recent,
            t => $"{t.Id}  {Fmt.Date(t.CreatedAt)}  [bold]{Esc(t.CustomerName)}[/]  {Fmt.Money(t.Total)}  {Fmt.Status(t.Status)}",
            "No matching transactions.");
    }

    private void WithTransaction(Action<Transaction> action)
    {
        Header("Transaction Details");
        var transaction = PickTransaction(_ => true);
        if (transaction != null) action(transaction);
    }

    public void ShowTransactions(IReadOnlyList<Transaction> transactions, string title)
    {
        var payments = Data.Payments.ToDictionary(p => p.Id);
        var rows = transactions.Select(t => new[]
        {
            t.Id, Fmt.DateAndTime(t.PaidAt ?? t.CreatedAt), Esc(BranchName(t.BranchId)), Esc(t.CustomerName), Esc(t.BarberName),
            Fmt.Money(t.Total), t.PaymentId != null && payments.TryGetValue(t.PaymentId, out var p) ? p.Method.ToString() : "-", Fmt.Status(t.Status)
        }).ToList();
        decimal paidTotal = transactions.Where(t => t.Status == PaymentStatus.Paid).Sum(t => t.Total);
        Ui.ShowPaged(() => Header(title), new[] { "Transaction", "Date", "Branch", "Customer", "Barber", ">Total", "Method", "Status" }, rows,
            "No transactions found.", footer: $"[bold]Paid total in this list:[/] [green]{Fmt.Money(paidTotal)}[/] [grey](pending, voided and refunded excluded)[/]",
            afterTable: () => ShowTransactionCharts(transactions, payments));
    }

    /// <summary>Graphs summarising a transaction list, drawn below its table.</summary>
    private void ShowTransactionCharts(IReadOnlyList<Transaction> transactions, IReadOnlyDictionary<string, Payment> payments)
    {
        var paid = transactions.Where(t => t.Status == PaymentStatus.Paid).ToList();
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[bold {Theme.Accent}]Charts & Insights[/]") { Style = Theme.Border });
        AnsiConsole.WriteLine();

        if (paid.Count > 0)
        {
            // Paid revenue for the 7 days ending on the most recent payment in this list.
            var lastDay = paid.Max(t => (t.PaidAt ?? t.CreatedAt).Date);
            var days = Enumerable.Range(0, 7).Select(i => lastDay.AddDays(i - 6)).ToList();
            AnsiConsole.Write(Ui.MoneyBarChart($"Paid revenue per day — {Fmt.Date(days[0])} to {Fmt.Date(lastDay)}",
                days.Select(d => (d.ToString("ddd MMM dd"), paid.Where(t => (t.PaidAt ?? t.CreatedAt).Date == d).Sum(t => t.Total)))));
            AnsiConsole.WriteLine();

            var byBranch = paid.GroupBy(t => t.BranchId).ToList();
            if (byBranch.Count > 1)
            {
                AnsiConsole.Write(Ui.MoneyBarChart("Paid revenue by branch",
                    byBranch.Select(g => (BranchName(g.Key), g.Sum(t => t.Total))).OrderByDescending(x => x.Item2)));
                AnsiConsole.WriteLine();
            }

            AnsiConsole.MarkupLine("[bold]Paid revenue by payment method[/]");
            AnsiConsole.Write(Ui.Breakdown(paid
                .GroupBy(t => t.PaymentId != null && payments.TryGetValue(t.PaymentId, out var p) ? p.Method.ToString() : "Unknown")
                .Select(g => (g.Key, (double)g.Sum(t => t.Total))), money: true));
            AnsiConsole.WriteLine();
        }
        else
        {
            Ui.Info("No paid transactions in this list, so there is no revenue to chart.");
        }

        AnsiConsole.MarkupLine("[bold]Transactions by status[/]");
        AnsiConsole.Write(Ui.Breakdown(transactions.GroupBy(t => t.Status)
            .Select(g => (g.Key.ToString(), (double)g.Count())), money: false));
        AnsiConsole.WriteLine();
    }

    public void SearchTransaction()
    {
        Header("Search Transaction");
        Ui.FormHint();
        var term = Ui.AskRequired("Transaction ID, customer name or queue number");
        var direct = Sys.Billing.Find(Session, term);
        if (direct != null)
        {
            ShowDetails(direct);
            return;
        }
        var matches = Sys.Billing.GetTransactions(Session, _branchId)
            .Where(t => t.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase) || t.QueueNumber.Equals(term, StringComparison.OrdinalIgnoreCase))
            .ToList();
        ShowTransactions(matches, $"Search results for '{term}'");
    }

    private void FilterByBranch()
    {
        Header("Filter by Branch");
        var branch = PickBranch("Select a branch");
        if (branch != null) ShowTransactions(Sys.Billing.GetTransactions(Session, branch.Id), $"Transactions — {branch.Name}");
    }

    private void FilterByDate()
    {
        Header("Filter by Date");
        var from = Ui.AskDate("From", DateTime.Today.AddDays(-6));
        var to = Ui.AskDate("To", DateTime.Today);
        if (to < from) throw new BusinessRuleException("'To' date must not be before 'From' date.");
        var list = Sys.Billing.GetTransactions(Session, _branchId)
            .Where(t => (t.PaidAt ?? t.CreatedAt).Date >= from && (t.PaidAt ?? t.CreatedAt).Date <= to).ToList();
        ShowTransactions(list, $"Transactions {Fmt.Date(from)} - {Fmt.Date(to)}");
    }

    private void FilterByMethod()
    {
        Header("Filter by Payment Method");
        var method = Ui.SelectEnum("Payment method", Enum.GetValues<PaymentMethod>(), m => m.Label());
        if (method == null) return;
        var ids = Data.Payments.Where(p => p.Method == method).Select(p => p.Id).ToHashSet();
        var list = Sys.Billing.GetTransactions(Session, _branchId).Where(t => t.PaymentId != null && ids.Contains(t.PaymentId)).ToList();
        ShowTransactions(list, $"{method} Transactions");
    }

    public void ShowDetails(Transaction t)
    {
        Header("Transaction Details", t.Id);
        AnsiConsole.Write(BuildBill(t));
        var payment = Sys.Billing.GetPayment(t);
        var rows = new List<(string, string)>
        {
            ("Billed", $"{Fmt.DateAndTime(t.CreatedAt)} by {Esc(Sys.Auth.FindUser(t.CreatedByUserId)?.FullName ?? "-")}")
        };
        if (payment != null)
        {
            rows.Add(("Paid", $"{Fmt.DateAndTime(payment.PaidAt)} by {Esc(Sys.Auth.FindUser(payment.ReceivedByUserId)?.FullName ?? "-")}"));
            rows.Add(("Method", payment.Method.ToString()));
            if (payment.ReferenceNumber != null) rows.Add(("Reference", Esc(payment.ReferenceNumber)));
            rows.Add(("Received / Change", $"{Fmt.Money(payment.AmountReceived)} / {Fmt.Money(payment.Change)}"));
        }
        if (t.ApprovedByUserId != null) rows.Add(("Approved by", Esc(Sys.Auth.FindUser(t.ApprovedByUserId)?.FullName ?? "-")));
        if (t.ClosedAt.HasValue)
            rows.Add(($"{t.Status}", $"{Fmt.DateAndTime(t.ClosedAt)} by {Esc(Sys.Auth.FindUser(t.ClosedByUserId)?.FullName ?? "-")}: {Esc(t.CloseReason)}"));
        AnsiConsole.Write(Ui.InfoPanel("Audit trail", rows, Theme.Muted));
        Ui.Pause();
    }

    // ----- Void / refund -----

    public void VoidOrRefund()
    {
        Header("Void / Refund Transaction");
        Ui.Info("Unpaid bills are voided (the service can be billed again). Paid transactions are refunded and need manager or owner approval.");
        AnsiConsole.WriteLine();
        var transaction = PickTransaction(t => t.Status is PaymentStatus.Pending or PaymentStatus.Paid);
        if (transaction == null) return;

        Header("Void / Refund Transaction", transaction.Id);
        AnsiConsole.Write(BuildBill(transaction));
        Ui.FormHint();
        var reason = Ui.AskRequired("Reason", v => Validation.CheckText(v, 120, "Reason"));

        if (transaction.Status == PaymentStatus.Pending)
        {
            if (!Ui.Confirm($"Void unpaid bill {transaction.Id}?")) throw new InputCancelledException();
            Sys.Billing.VoidBill(Session, transaction, reason);
            Ui.Success($"{transaction.Id} voided. {transaction.QueueNumber} is back in the billing list.");
            Ui.Pause();
            return;
        }

        User? approver = null;
        if (!AccessControl.Has(Session, Permission.ApproveRefunds))
        {
            Ui.Warning("A refund must be approved by the branch manager or the owner.");
            var username = Ui.AskRequired("Approver username");
            var password = Ui.AskPassword("Approver password");
            approver = Sys.Auth.VerifyApprover(username, password, transaction.BranchId);
        }
        if (!Ui.Confirm($"Refund {Fmt.Money(transaction.Total)} for {transaction.Id}? This removes it from revenue.")) throw new InputCancelledException();
        Sys.Billing.Refund(Session, transaction, reason, approver);
        Ui.Success($"{transaction.Id} refunded. Return {Fmt.Money(transaction.Total)} to the customer.");
        Ui.Pause();
    }
}
