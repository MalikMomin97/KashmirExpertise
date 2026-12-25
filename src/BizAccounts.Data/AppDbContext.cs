using BizAccounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BizAccounts.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<BusinessProfile> BusinessProfiles => Set<BusinessProfile>();
    public DbSet<MoneyAccount> MoneyAccounts => Set<MoneyAccount>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Txn> Txns => Set<Txn>();
    public DbSet<TxnLine> TxnLines => Set<TxnLine>();
    public DbSet<SaleItem> SaleItems => Set<SaleItem>();
    public DbSet<DailyClosing> DailyClosings => Set<DailyClosing>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Enums as readable text keeps the database file self-describing (NFR-006).
        b.Entity<MoneyAccount>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.AccountType).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<PaymentMethod>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(60);
            e.HasIndex(x => x.Name).IsUnique();
            e.HasOne(x => x.MoneyAccount).WithMany().HasForeignKey(x => x.MoneyAccountId)
                .OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.IsCredit);
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(100);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Treatment).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
        });

        b.Entity<Supplier>(e =>
        {
            e.Property(x => x.Name).IsRequired().HasMaxLength(150);
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Txn>(e =>
        {
            e.Property(x => x.TxnNo).IsRequired().HasMaxLength(20);
            e.HasIndex(x => x.TxnNo).IsUnique();
            e.HasIndex(x => x.Date);
            e.HasIndex(x => new { x.Type, x.Date });
            e.HasIndex(x => x.SupplierId);
            e.HasIndex(x => x.Reference);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.DrawingType).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.SpecialKind).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AccountingPeriod).HasMaxLength(7);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Txn>().WithMany().HasForeignKey(x => x.OriginalTxnId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.Txn!).HasForeignKey(x => x.TxnId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.TxnId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TxnLine>(e =>
        {
            e.HasIndex(x => x.MoneyAccountId);
            e.HasOne(x => x.MoneyAccount).WithMany().HasForeignKey(x => x.MoneyAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PaymentMethod).WithMany().HasForeignKey(x => x.PaymentMethodId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DailyClosing>(e =>
        {
            e.HasIndex(x => new { x.ClosingDate, x.CashAccountId }).IsUnique();
            e.HasOne<MoneyAccount>().WithMany().HasForeignKey(x => x.CashAccountId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => new { x.EntityName, x.EntityId });
            e.Property(x => x.EntityName).HasMaxLength(50);
            e.Property(x => x.Action).HasMaxLength(30);
        });

        b.Entity<AppSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(80);
        });
    }
}
