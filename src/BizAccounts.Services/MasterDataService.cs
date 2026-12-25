using BizAccounts.Data;
using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Services;

/// <summary>Setup data: business profile, accounts, payment methods, categories, suppliers (FR-001..FR-005, FR-040).
/// Masters are deactivated rather than deleted so history stays intact.</summary>
public class MasterDataService(Db db, IClock clock)
{
    // ---- Profile ---------------------------------------------------------

    public BusinessProfile GetProfile()
    {
        using var ctx = db.Create();
        return ctx.BusinessProfiles.AsNoTracking().First();
    }

    public void SaveProfile(BusinessProfile p)
    {
        if (string.IsNullOrWhiteSpace(p.BusinessName)) throw new BusinessRuleException("Business name is required.");
        if (p.FinancialYearEnd <= p.FinancialYearStart) throw new BusinessRuleException("Financial year end must be after its start.");
        if (string.IsNullOrWhiteSpace(p.CurrencySymbol)) throw new BusinessRuleException("Currency symbol is required.");
        using var ctx = db.Create();
        var e = ctx.BusinessProfiles.First();
        var old = Clone(e);
        e.BusinessName = p.BusinessName.Trim();
        e.Address = p.Address?.Trim();
        e.Phone = p.Phone?.Trim();
        e.Email = p.Email?.Trim();
        e.CurrencyCode = p.CurrencyCode.Trim().ToUpperInvariant();
        e.CurrencySymbol = p.CurrencySymbol.Trim();
        e.FinancialYearStart = p.FinancialYearStart;
        e.FinancialYearEnd = p.FinancialYearEnd;
        Audit.Write(ctx, clock, "BusinessProfile", e.Id, "Edit", old, Clone(e));
        ctx.SaveChanges();
        Money.Symbol = e.CurrencySymbol;
    }

    private static object Clone(BusinessProfile e) => new
    {
        e.BusinessName, e.Address, e.Phone, e.Email, e.CurrencyCode, e.CurrencySymbol,
        FinancialYearStart = e.FinancialYearStart.ToString("yyyy-MM-dd"), FinancialYearEnd = e.FinancialYearEnd.ToString("yyyy-MM-dd")
    };

    // ---- Money accounts --------------------------------------------------

    public List<MoneyAccount> GetAccounts(bool activeOnly = false)
    {
        using var ctx = db.Create();
        return ctx.MoneyAccounts.AsNoTracking().Where(a => !activeOnly || a.IsActive)
            .OrderBy(a => a.AccountType).ThenBy(a => a.Name).ToList();
    }

    public MoneyAccount SaveAccount(MoneyAccount a)
    {
        if (string.IsNullOrWhiteSpace(a.Name)) throw new BusinessRuleException("Account name is required.");
        if (a.OpeningDate == default) throw new BusinessRuleException("Opening date is required.");
        using var ctx = db.Create();
        var name = a.Name.Trim();
        if (ctx.MoneyAccounts.Any(x => x.Name == name && x.Id != a.Id))
            throw new BusinessRuleException($"An account named '{name}' already exists.");

        if (a.Id == 0)
        {
            var e = new MoneyAccount
            {
                Name = name, AccountType = a.AccountType, OpeningBalance = a.OpeningBalance,
                OpeningDate = a.OpeningDate, IsActive = a.IsActive, Notes = a.Notes
            };
            ctx.MoneyAccounts.Add(e);
            ctx.SaveChanges();
            Audit.Write(ctx, clock, "MoneyAccount", e.Id, "Create", null, Snap(e));
            ctx.SaveChanges();
            return e;
        }

        var cur = ctx.MoneyAccounts.First(x => x.Id == a.Id);
        var first = ctx.TxnLines.Where(l => l.MoneyAccountId == a.Id).Select(l => (DateOnly?)l.Txn!.Date).Min();
        if (first != null && a.OpeningDate > first)
            throw new BusinessRuleException($"Opening date cannot be after the first transaction on this account ({first:d}).");
        if (cur.AccountType != a.AccountType && (cur.AccountType == AccountType.Savings || a.AccountType == AccountType.Savings) &&
            ctx.TxnLines.Any(l => l.MoneyAccountId == a.Id))
            throw new BusinessRuleException("Cannot change to/from a Savings account once it has transactions.");
        if (!a.IsActive && cur.IsActive && ctx.PaymentMethods.Any(m => m.MoneyAccountId == a.Id && m.IsActive))
            throw new BusinessRuleException("Deactivate or remap the payment methods that use this account first.");

        var old = Snap(cur);
        cur.Name = name;
        cur.AccountType = a.AccountType;
        cur.OpeningBalance = a.OpeningBalance;
        cur.OpeningDate = a.OpeningDate;
        cur.IsActive = a.IsActive;
        cur.Notes = a.Notes;
        Audit.Write(ctx, clock, "MoneyAccount", cur.Id, "Edit", old, Snap(cur));
        ctx.SaveChanges();
        return cur;
    }

    private static object Snap(MoneyAccount e) => new
    {
        e.Name, Type = e.AccountType.ToString(), e.OpeningBalance, OpeningDate = e.OpeningDate.ToString("yyyy-MM-dd"), e.IsActive
    };

    // ---- Payment methods -------------------------------------------------

    public List<PaymentMethod> GetPaymentMethods(bool activeOnly = false)
    {
        using var ctx = db.Create();
        return ctx.PaymentMethods.AsNoTracking().Include(m => m.MoneyAccount)
            .Where(m => !activeOnly || m.IsActive).OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToList();
    }

    public PaymentMethod SavePaymentMethod(PaymentMethod m)
    {
        if (string.IsNullOrWhiteSpace(m.Name)) throw new BusinessRuleException("Payment method name is required.");
        using var ctx = db.Create();
        var name = m.Name.Trim();
        if (ctx.PaymentMethods.Any(x => x.Name == name && x.Id != m.Id))
            throw new BusinessRuleException($"A payment method named '{name}' already exists.");
        if (m.MoneyAccountId != null && !ctx.MoneyAccounts.Any(a => a.Id == m.MoneyAccountId && a.IsActive))
            throw new BusinessRuleException("The mapped account must be an active money account.");

        var e = m.Id == 0 ? new PaymentMethod() : ctx.PaymentMethods.First(x => x.Id == m.Id);
        var old = m.Id == 0 ? null : new { e.Name, e.MoneyAccountId, e.IsActive };
        e.Name = name;
        e.MoneyAccountId = m.MoneyAccountId;
        e.IsActive = m.IsActive;
        e.SortOrder = m.SortOrder;
        if (m.Id == 0) ctx.PaymentMethods.Add(e);
        ctx.SaveChanges();
        Audit.Write(ctx, clock, "PaymentMethod", e.Id, m.Id == 0 ? "Create" : "Edit", old, new { e.Name, e.MoneyAccountId, e.IsActive });
        ctx.SaveChanges();
        return e;
    }

    // ---- Categories ------------------------------------------------------

    public List<Category> GetCategories(params CategoryKind[] kinds) => GetCategories(false, kinds);

    public List<Category> GetCategories(bool activeOnly, params CategoryKind[] kinds)
    {
        using var ctx = db.Create();
        var q = ctx.Categories.AsNoTracking().Where(c => !activeOnly || c.IsActive);
        if (kinds.Length > 0) q = q.Where(c => kinds.Contains(c.Kind));
        return q.OrderBy(c => c.Kind).ThenBy(c => c.Name).ToList();
    }

    public Category SaveCategory(Category c)
    {
        if (string.IsNullOrWhiteSpace(c.Name)) throw new BusinessRuleException("Category name is required.");
        using var ctx = db.Create();
        var name = c.Name.Trim();
        if (ctx.Categories.Any(x => x.Name == name && x.Kind == c.Kind && x.Id != c.Id))
            throw new BusinessRuleException($"A {c.Kind} category named '{name}' already exists.");
        var e = c.Id == 0 ? new Category() : ctx.Categories.First(x => x.Id == c.Id);
        if (c.Id != 0 && e.Kind != c.Kind && ctx.Txns.Any(t => t.CategoryId == c.Id))
            throw new BusinessRuleException("The kind of a category in use cannot be changed.");
        var old = c.Id == 0 ? null : new { e.Name, Kind = e.Kind.ToString(), Treatment = e.Treatment.ToString(), e.IsActive };
        e.Name = name;
        e.Kind = c.Kind;
        e.Treatment = c.Treatment;
        e.IsActive = c.IsActive;
        if (c.Id == 0) ctx.Categories.Add(e);
        ctx.SaveChanges();
        Audit.Write(ctx, clock, "Category", e.Id, c.Id == 0 ? "Create" : "Edit", old,
            new { e.Name, Kind = e.Kind.ToString(), Treatment = e.Treatment.ToString(), e.IsActive });
        ctx.SaveChanges();
        return e;
    }

    // ---- Suppliers -------------------------------------------------------

    public List<Supplier> GetSuppliers(bool activeOnly = false)
    {
        using var ctx = db.Create();
        return ctx.Suppliers.AsNoTracking().Where(s => !activeOnly || s.IsActive).OrderBy(s => s.Name).ToList();
    }

    public Supplier SaveSupplier(Supplier s)
    {
        if (string.IsNullOrWhiteSpace(s.Name)) throw new BusinessRuleException("Supplier name is required.");
        if (s.OpeningBalance < 0) throw new BusinessRuleException("Supplier opening balance cannot be negative.");
        if (s.OpeningDate == default) throw new BusinessRuleException("Opening date is required.");
        using var ctx = db.Create();
        var name = s.Name.Trim();
        if (ctx.Suppliers.Any(x => x.Name == name && x.Id != s.Id))
            throw new BusinessRuleException($"A supplier named '{name}' already exists.");
        var e = s.Id == 0 ? new Supplier() : ctx.Suppliers.First(x => x.Id == s.Id);
        var old = s.Id == 0 ? null : SnapS(e);
        e.Name = name;
        e.ContactPerson = s.ContactPerson?.Trim();
        e.Phone = s.Phone?.Trim();
        e.Address = s.Address?.Trim();
        e.Notes = s.Notes?.Trim();
        e.OpeningBalance = s.OpeningBalance;
        e.OpeningDate = s.OpeningDate;
        e.IsActive = s.IsActive;
        if (s.Id == 0) ctx.Suppliers.Add(e);
        ctx.SaveChanges();
        Audit.Write(ctx, clock, "Supplier", e.Id, s.Id == 0 ? "Create" : "Edit", old, SnapS(e));
        ctx.SaveChanges();
        return e;
    }

    private static object SnapS(Supplier e) => new
    {
        e.Name, e.ContactPerson, e.Phone, e.Address, e.OpeningBalance, OpeningDate = e.OpeningDate.ToString("yyyy-MM-dd"), e.IsActive
    };

    /// <summary>Distinct customer / party names already used, for autocomplete.</summary>
    public List<string> GetPartyNames()
    {
        using var ctx = db.Create();
        return ctx.Txns.AsNoTracking().Where(t => t.Party != null).Select(t => t.Party!).Distinct().OrderBy(x => x).ToList();
    }
}
