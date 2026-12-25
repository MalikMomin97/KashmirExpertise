using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizAccounts.Data;
using BizAccounts.Domain;
using BizAccounts.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace BizAccounts.Mcp;

/// <summary>A problem with the agent's input; sent back as a readable error, never a crash.</summary>
public class ToolError(string message) : Exception(message);

public record PayPart(
    [property: Description("Payment method name as in get_setup, e.g. Cash, Bank Transfer, Google Pay / UPI, Credit. Partial names work.")] string Method,
    [property: Description("Amount in rupees, e.g. 250 or 99.50")] decimal Amount);

public record ItemInput(
    [property: Description("What was sold")] string Description,
    [property: Description("Quantity, default 1; decimals allowed (e.g. 1.5 kg)")] decimal Quantity = 1,
    [property: Description("Price per unit in rupees")] decimal Rate = 0,
    [property: Description("Discount on this line in rupees")] decimal Discount = 0);

/// <summary>Everything the tools share: the app's services, name lookup, money and date parsing, result shaping.
/// Tools never touch the database directly; every rule lives in the services, exactly as for the app's screens.</summary>
public sealed class Books(Db db, IClock clock, SettingsService settings, MasterDataService master, PostingService posting,
    BalanceService balances, QueryService query, ClosingService closing, DashboardService dashboard,
    ReportService reports, BackupService backup)
{
    public Db Db => db;
    public IClock Clock => clock;
    public SettingsService Settings => settings;
    public MasterDataService Master => master;
    public PostingService Posting => posting;
    public BalanceService Balances => balances;
    public QueryService Query => query;
    public ClosingService Closing => closing;
    public DashboardService Dashboard => dashboard;
    public ReportService Reports => reports;
    public BackupService Backup => backup;

    public static void Register(IServiceCollection s, Db db, IClock clock)
    {
        s.AddSingleton(db);
        s.AddSingleton(clock);
        s.AddSingleton<SettingsService>();
        s.AddSingleton<MasterDataService>();
        s.AddSingleton<PostingService>();
        s.AddSingleton<BalanceService>();
        s.AddSingleton<QueryService>();
        s.AddSingleton<ClosingService>();
        s.AddSingleton<DashboardService>();
        s.AddSingleton<ReportService>();
        s.AddSingleton<BackupService>();
        s.AddSingleton<Books>();
    }

    public const string Instructions = """
        These tools keep the books of the user's business in KashmirExpertise, an offline accounting app on this PC.
        - Money is in rupees (decimals allowed). In results, money lines are signed: + came in, - went out.
        - Dates are YYYY-MM-DD; "today" and "yesterday" also work. Leave a date out to use today. get_overview gives today's date.
        - Accounts, payment methods, categories and suppliers are matched by name; partial names work if they are unique.
          Call get_setup when unsure of the names.
        - If the user did not say how an amount was paid or received (cash, UPI, bank...), ask them briefly instead of guessing.
        - If a tool answers status "needs_confirmation", nothing was saved: tell the user the warnings and ask. Only if they
          agree, call the same tool again with the same values and confirm_warnings=true.
        - If it answers "rejected", nothing was saved: explain the errors and fix the input with the user.
        - After saving, tell the user the entry number (e.g. SAL-000012) and amount.
        - Savings: putting money aside is add_saving (cash/bank -> savings account). Spending saved money on something is
          the normal tool (e.g. add_expense) with method "Savings". Moving savings back to cash or bank is add_transfer.
          get_savings shows how much is in savings and what was spent from it.
        - Expenses vs drawings vs savings matter for profit: personal use is a drawing, money put aside is a saving,
          moving money between own accounts is a transfer, buying on credit from a supplier is a credit purchase.
        - Use delete_entry, restore_backup and delete_all_data only when the user explicitly asks for that action.
        """;

    // ---- Results -----------------------------------------------------------------

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string ToJson(object? value) => JsonSerializer.Serialize(value, Json);

    /// <summary>Runs a tool body and turns any failure into a readable answer for the agent.</summary>
    public static string Run(Func<object?> body)
    {
        try { return ToJson(body()); }
        catch (ToolError e) { return ToJson(new { status = "rejected", saved = false, error = e.Message }); }
        catch (BusinessRuleException e) { return ToJson(new { status = "rejected", saved = false, error = e.Message }); }
        catch (SqliteException e) when (e.SqliteErrorCode is 5 or 6)
        {
            return ToJson(new { status = "error", error = "The books are busy (the app is saving). Try again in a moment." });
        }
        catch (Exception e) { return ToJson(new { status = "error", error = $"{e.GetType().Name}: {e.Message}" }); }
    }

    public object Submit(TxnDraft d, bool confirm, int? editId = null)
    {
        var r = editId == null ? posting.Post(d, confirm) : posting.Update(editId.Value, d, confirm);
        if (r.HasErrors)
            return new { status = "rejected", saved = false, errors = r.Errors, warnings = r.Warnings.Count > 0 ? r.Warnings : null };
        if (r.NeedsConfirmation)
            return new
            {
                status = "needs_confirmation", saved = false, warnings = r.Warnings,
                next = "Nothing was saved. Tell the user these warnings and ask whether to save anyway. " +
                       "Only if they agree, call the same tool again with the same values and confirm_warnings=true."
            };
        return new
        {
            status = "saved", saved = true,
            message = $"{(editId == null ? "Saved" : "Updated")} {r.Txn!.TxnNo}",
            entry = Entry(r.Txn.Id, history: false)
        };
    }

    public static decimal R(long paise) => Money.ToDecimal(paise);

    public object? Entry(int id, bool history)
    {
        var d = query.GetDetail(id);
        if (d == null) return null;
        var t = d.Txn;
        return new
        {
            txn_no = t.TxnNo,
            type = TxnTypeInfo.Label(t.Type),
            date = Iso(t.Date),
            status = t.Status.ToString(),
            amount = R(t.Amount),
            category = t.Category?.Name,
            supplier = t.Supplier?.Name,
            party = t.Party,
            description = t.Description,
            reference = t.Reference,
            invoice_no = t.InvoiceNo,
            due_date = t.DueDate is { } dd ? Iso(dd) : null,
            accounting_period = t.AccountingPeriod,
            drawing_type = t.DrawingType?.ToString(),
            special_kind = t.SpecialKind?.ToString(),
            item = t.Item,
            original_sale = d.OriginalTxnNo,
            money = d.Lines.Select(l => new { account = l.Account, method = l.Method, amount = R(l.Amount) }),
            on_credit = d.CreditPortion != 0 ? R(d.CreditPortion) : (decimal?)null,
            items = d.Items.Count == 0 ? null : d.Items.Select(i => new
            {
                description = i.Description, quantity = i.QuantityMilli / 1000m, rate = R(i.Rate), discount = R(i.Discount), total = R(i.LineTotal)
            }),
            void_reason = t.VoidReason,
            history = history ? d.History.Select(h => new { at = h.ChangedAt.ToString("yyyy-MM-dd HH:mm"), action = h.Action, by = h.User }) : null
        };
    }

    /// <summary>A flat copy of an object for the agent: money (long paise) as rupees, dates as text, snake_case names.</summary>
    public static Dictionary<string, object?> Plain(object o, params string[] money)
    {
        var result = new Dictionary<string, object?>();
        foreach (var p in o.GetType().GetProperties())
        {
            if (p.GetIndexParameters().Length > 0) continue;
            var v = p.GetValue(o);
            object? value = v switch
            {
                long l when money.Length == 0 || money.Contains(p.Name) => R(l),
                DateOnly d => Iso(d),
                DateTime dt => dt.ToString("yyyy-MM-dd HH:mm"),
                Enum e => e.ToString(),
                string or bool or int or long or decimal or null => v,
                _ => null
            };
            if (value != null || v == null) result[Snake(p.Name)] = value;
        }
        return result;
    }

    public static string Snake(string name)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    // ---- Input parsing -------------------------------------------------------------

    public static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static readonly string[] DateFormats =
        ["yyyy-MM-dd", "yyyy-M-d", "dd-MM-yyyy", "d-M-yyyy", "dd/MM/yyyy", "d/M/yyyy", "d MMM yyyy", "d MMMM yyyy", "MMM d yyyy", "MMMM d yyyy"];

    public DateOnly Date(string? text, DateOnly? fallback = null)
    {
        var s = text?.Trim();
        if (string.IsNullOrEmpty(s)) return fallback ?? clock.Today;
        switch (s.ToLowerInvariant())
        {
            case "today": return clock.Today;
            case "yesterday": return clock.Today.AddDays(-1);
        }
        if (DateOnly.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return d;
        throw new ToolError($"Could not read the date '{text}'. Use YYYY-MM-DD, e.g. {Iso(clock.Today)}.");
    }

    public DateOnly? OptDate(string? text) => string.IsNullOrWhiteSpace(text) ? null : Date(text);

    public static long Paise(decimal rupees, string what = "Amount")
    {
        if (rupees < 0) throw new ToolError($"{what} cannot be negative.");
        if (decimal.Round(rupees, 2) != rupees) throw new ToolError($"{what} can have at most 2 decimal places.");
        return Money.FromDecimal(rupees);
    }

    public static T ParseEnum<T>(string? text, string what) where T : struct, Enum
    {
        static string Key(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var key = Key(text ?? "");
        foreach (var v in Enum.GetValues<T>())
            if (Key(v.ToString()) == key) return v;
        throw new ToolError($"Unknown {what} '{text}'. Choose one of: {string.Join(", ", Enum.GetNames<T>())}.");
    }

    public static TxnType ParseType(string text)
    {
        foreach (var t in Enum.GetValues<TxnType>())
            if (string.Equals(TxnTypeInfo.Label(t), text.Trim(), StringComparison.OrdinalIgnoreCase) ||
                string.Equals(TxnTypeInfo.Prefix(t), text.Trim(), StringComparison.OrdinalIgnoreCase))
                return t;
        return ParseEnum<TxnType>(text, "entry type");
    }

    /// <summary>Finds one item by name: exact (any case) first, then a unique partial match.</summary>
    public static T Pick<T>(IReadOnlyCollection<T> all, Func<T, string> name, string? input, string what)
    {
        var key = input?.Trim();
        if (string.IsNullOrEmpty(key)) throw new ToolError($"{Cap(what)} is required.");
        var exact = all.Where(x => string.Equals(name(x), key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count == 1) return exact[0];
        static string Loose(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var part = all.Where(x => Loose(name(x)).Contains(Loose(key))).ToList();
        if (part.Count == 1) return part[0];
        var many = what.EndsWith('y') ? what[..^1] + "ies" : what + "s";
        if (part.Count > 1) throw new ToolError($"'{key}' matches several {many}: {string.Join(", ", part.Select(name))}. Use the full name.");
        throw new ToolError(all.Count == 0
            ? $"There are no {many} yet."
            : $"Unknown {what} '{key}'. Known {many}: {string.Join(", ", all.Select(name))}.");
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public MoneyAccount Account(string? name) => Pick(master.GetAccounts(activeOnly: true), a => a.Name, name, "account");

    public Supplier Supplier(string? name) => Pick(master.GetSuppliers(activeOnly: true), s => s.Name, name, "supplier");

    public Category Category(string? name, params CategoryKind[] kinds) =>
        Pick(master.GetCategories(true, kinds), c => c.Name, name, kinds.Length == 1 ? $"{kinds[0].ToString().ToLowerInvariant()} category" : "category");

    /// <summary>Payment parts from a single method or a split. When <paramref name="required"/>, a missing method is
    /// answered with the list of methods, so the agent can ask the user how it was paid.</summary>
    public List<PaymentPart> Payments(string? method, IReadOnlyList<PayPart>? parts, long amount, bool required = true)
    {
        var methods = master.GetPaymentMethods(activeOnly: true);
        if (parts is { Count: > 0 })
            return parts.Select(p => new PaymentPart
            {
                PaymentMethodId = Pick(methods, m => m.Name, p.Method, "payment method").Id,
                Amount = Paise(p.Amount, "Payment amount")
            }).ToList();
        if (!string.IsNullOrWhiteSpace(method))
            return [new PaymentPart { PaymentMethodId = Pick(methods, m => m.Name, method, "payment method").Id, Amount = amount }];
        if (required)
            throw new ToolError("How was it paid? Ask the user, then give method (or payments). Payment methods: " +
                                string.Join(", ", methods.Select(m => m.IsCredit ? $"{m.Name} (unpaid, needs a customer)" : m.Name)) + ".");
        return [];
    }

    public static List<SaleItemDraft> Items(IReadOnlyList<ItemInput>? items) =>
        items?.Select(i =>
        {
            if (i.Quantity <= 0) throw new ToolError($"Quantity for '{i.Description}' must be more than zero.");
            return new SaleItemDraft
            {
                Description = i.Description?.Trim() ?? "",
                QuantityMilli = (long)decimal.Round(i.Quantity * 1000m),
                Rate = Paise(i.Rate, "Rate"),
                Discount = Paise(i.Discount, "Discount")
            };
        }).ToList() ?? [];

    /// <summary>Amount from items if given, else the stated amount.</summary>
    public static long AmountOf(decimal? amount, List<SaleItemDraft> items)
    {
        if (items.Count > 0) return items.Sum(i => i.LineTotal);
        if (amount == null) throw new ToolError("Amount is required (or give items).");
        return Paise(amount.Value);
    }

    public static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    // ---- Finding and re-editing entries ------------------------------------------------

    public TxnRow FindRow(string txnNo)
    {
        var key = txnNo?.Trim() ?? "";
        if (key.Length == 0) throw new ToolError("Entry number is required, e.g. SAL-000012.");
        var hit = query.Search(new TxnFilter { Text = key, IncludeVoided = true, Limit = 50 })
            .FirstOrDefault(r => string.Equals(r.TxnNo, key, StringComparison.OrdinalIgnoreCase));
        return hit ?? throw new ToolError($"No entry numbered '{key}'. Use search_entries to find it.");
    }

    /// <summary>Turns a saved entry back into a draft (what its form shows when you press Edit).</summary>
    public TxnDraft ToDraft(TxnDetail det)
    {
        var t = det.Txn;
        var d = new TxnDraft
        {
            Type = t.Type, Date = t.Date, AccountingPeriod = t.AccountingPeriod, Amount = t.Amount,
            Description = t.Description, Reference = t.Reference, Party = t.Party, CategoryId = t.CategoryId,
            SupplierId = t.SupplierId, InvoiceNo = t.InvoiceNo, DueDate = t.DueDate, DrawingType = t.DrawingType,
            SpecialKind = t.SpecialKind, Item = t.Item, OriginalTxnId = t.OriginalTxnId,
            Items = t.Items.Select(i => new SaleItemDraft
            {
                Description = i.Description, QuantityMilli = i.QuantityMilli, Rate = i.Rate, Discount = i.Discount
            }).ToList()
        };
        if (TxnTypeInfo.IsTransfer(t.Type))
        {
            d.FromAccountId = t.Lines.FirstOrDefault(l => l.Amount < 0)?.MoneyAccountId;
            d.ToAccountId = t.Lines.FirstOrDefault(l => l.Amount > 0)?.MoneyAccountId;
            return d;
        }
        d.MoneyIn = t.Lines.Sum(l => l.Amount) > 0;
        d.Payments = t.Lines.Where(l => l.PaymentMethodId != null).GroupBy(l => l.PaymentMethodId!.Value)
            .Select(g => new PaymentPart { PaymentMethodId = g.Key, Amount = Math.Abs(g.Sum(l => l.Amount)) }).ToList();
        if (det.CreditPortion > 0)
        {
            var credit = master.GetPaymentMethods(activeOnly: true).FirstOrDefault(m => m.IsCredit)
                         ?? throw new ToolError("This entry is partly on credit, but there is no active Credit payment method.");
            d.Payments.Add(new PaymentPart { PaymentMethodId = credit.Id, Amount = det.CreditPortion });
        }
        return d;
    }

    public static bool AppIsOpen()
    {
        if (!Mutex.TryOpenExisting(@"Local\BizAccounts.SingleInstance", out var m)) return false;
        m.Dispose();
        return true;
    }
}
