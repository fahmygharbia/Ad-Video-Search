using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The commercial surface's storage (design 9.1): accounts, what they agreed to, and what they have
/// used. Nothing about ads is here, because nothing about ads is stored.
/// </summary>
public abstract class AccountsDbContext : IdentityDbContext<AccountUser, IdentityRole<Guid>, Guid>
{
    protected AccountsDbContext(DbContextOptions options)
        : base(options)
    {
    }

    public DbSet<TermsAcceptanceRow> TermsAcceptances => Set<TermsAcceptanceRow>();

    public DbSet<UsageCounterRow> UsageCounters => Set<UsageCounterRow>();

    public DbSet<PlanRow> Plans => Set<PlanRow>();

    public DbSet<PlanTranslationRow> PlanTranslations => Set<PlanTranslationRow>();

    public DbSet<PlanEventRow> PlanEvents => Set<PlanEventRow>();

    public DbSet<SubscriptionRow> Subscriptions => Set<SubscriptionRow>();

    public DbSet<SubscriptionEventRow> SubscriptionEvents => Set<SubscriptionEventRow>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        // Identity's own tables keep the design's names; its columns keep the names the framework
        // reads, because renaming them buys nothing and a hand-mapped Identity table is a place for
        // subtle mistakes.
        builder.Entity<AccountUser>().ToTable("users");
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");

        // The two audit ledgers order by an identity column as well as by time: an instant is not
        // unique, and "which came first" is the question a ledger exists to answer.
        ConfigureLedgerOrder(builder.Entity<PlanEventRow>().Property(row => row.Seq));
        ConfigureLedgerOrder(builder.Entity<SubscriptionEventRow>().Property(row => row.Seq));
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        builder.Entity<AccountUser>(user =>
        {
            user.Property(candidate => candidate.DefaultCountry).HasMaxLength(64);
            user.Property(candidate => candidate.Status).HasConversion<string>().HasMaxLength(16);
            user.HasIndex(candidate => candidate.CreatedAt);
        });

        builder.Entity<TermsAcceptanceRow>(acceptance =>
        {
            acceptance.ToTable("terms_acceptances");
            acceptance.HasKey(row => row.Id);
            acceptance.Property(row => row.Id).HasColumnName("id");
            acceptance.Property(row => row.UserId).HasColumnName("user_id");
            acceptance.Property(row => row.Document).HasColumnName("document").HasMaxLength(64).IsRequired();
            acceptance.Property(row => row.Version).HasColumnName("version").HasMaxLength(32).IsRequired();
            acceptance.Property(row => row.AcceptedAt).HasColumnName("accepted_at");
            acceptance.Property(row => row.IpHash).HasColumnName("ip_hash").HasMaxLength(64);
            acceptance.HasIndex(row => new { row.UserId, row.Document, row.Version });
        });

        builder.Entity<UsageCounterRow>(counter =>
        {
            counter.ToTable("usage_counters");
            counter.HasKey(row => new { row.UserId, row.Window, row.WindowStart });
            counter.Property(row => row.UserId).HasColumnName("user_id");
            counter.Property(row => row.Window).HasColumnName("window").HasConversion<string>().HasMaxLength(8);
            counter.Property(row => row.WindowStart).HasColumnName("window_start");
            counter.Property(row => row.Searches).HasColumnName("searches");
            counter.Property(row => row.Downloads).HasColumnName("downloads");
            counter.HasIndex(row => row.WindowStart);
        });

        // The plan catalogue: the numbers the quota gate enforces, and the text a buyer reads in
        // each language the product ships in.
        builder.Entity<PlanRow>(plan =>
        {
            plan.ToTable("plans");
            plan.HasKey(row => row.Id);
            plan.Property(row => row.Id).HasColumnName("id");
            plan.Property(row => row.Code).HasColumnName("code").HasMaxLength(32).IsRequired();
            plan.Property(row => row.PriceAmount).HasColumnName("price_amount").HasPrecision(12, 2);
            plan.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            plan.Property(row => row.Interval).HasColumnName("interval").HasConversion<string>().HasMaxLength(8);
            plan.Property(row => row.SearchesPerHour).HasColumnName("searches_per_hour");
            plan.Property(row => row.SearchesPerDay).HasColumnName("searches_per_day");
            plan.Property(row => row.DownloadsPerDay).HasColumnName("downloads_per_day");
            plan.Property(row => row.Order).HasColumnName("plan_order");
            plan.Property(row => row.IsActive).HasColumnName("is_active");
            plan.Property(row => row.CreatedAt).HasColumnName("created_at");
            plan.Property(row => row.UpdatedAt).HasColumnName("updated_at");

            // The code is the stable machine key, so two plans cannot share one.
            plan.HasIndex(row => row.Code).IsUnique();
            plan.HasIndex(row => row.Order);

            plan.HasMany(row => row.Translations)
                .WithOne(translation => translation.Plan)
                .HasForeignKey(translation => translation.PlanId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<PlanTranslationRow>(translation =>
        {
            translation.ToTable("plan_translations");
            translation.HasKey(row => new { row.PlanId, row.Language });
            translation.Property(row => row.PlanId).HasColumnName("plan_id");
            translation.Property(row => row.Language).HasColumnName("language").HasMaxLength(8).IsRequired();
            translation.Property(row => row.Name).HasColumnName("name").HasMaxLength(120).IsRequired();
            translation.Property(row => row.Description).HasColumnName("description").HasMaxLength(500).IsRequired();
        });

        builder.Entity<PlanEventRow>(record =>
        {
            record.ToTable("plan_events");
            record.HasKey(row => row.Id);
            record.Property(row => row.Id).HasColumnName("id");
            record.Property(row => row.PlanId).HasColumnName("plan_id");
            record.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(16).IsRequired();
            record.Property(row => row.ActorAccountId).HasColumnName("actor_account_id");
            record.Property(row => row.ActorEmail).HasColumnName("actor_email").HasMaxLength(256).IsRequired();
            record.Property(row => row.OccurredAt).HasColumnName("occurred_at");
            record.Property(row => row.Changes).HasColumnName("changes").IsRequired();
            record.HasIndex(row => new { row.PlanId, row.OccurredAt });
        });

        // One subscription per account, and the ledger of everything that happened to it.
        builder.Entity<SubscriptionRow>(subscription =>
        {
            subscription.ToTable("subscriptions");
            subscription.HasKey(row => row.Id);
            subscription.Property(row => row.Id).HasColumnName("id");
            subscription.Property(row => row.AccountId).HasColumnName("account_id");
            subscription.Property(row => row.PlanId).HasColumnName("plan_id");
            subscription.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
            subscription.Property(row => row.PeriodStart).HasColumnName("period_start");
            subscription.Property(row => row.PeriodEnd).HasColumnName("period_end");
            subscription.Property(row => row.ExternalReference).HasColumnName("external_reference").HasMaxLength(128);
            subscription.Property(row => row.Note).HasColumnName("note").HasMaxLength(500);
            subscription.Property(row => row.CreatedAt).HasColumnName("created_at");
            subscription.Property(row => row.UpdatedAt).HasColumnName("updated_at");

            subscription.HasIndex(row => row.AccountId).IsUnique();

            subscription.HasOne(row => row.Plan)
                .WithMany()
                .HasForeignKey(row => row.PlanId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<SubscriptionEventRow>(record =>
        {
            record.ToTable("subscription_events");
            record.HasKey(row => row.Id);
            record.Property(row => row.Id).HasColumnName("id");
            record.Property(row => row.AccountId).HasColumnName("account_id");
            record.Property(row => row.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(16);
            record.Property(row => row.FromPlanCode).HasColumnName("from_plan_code").HasMaxLength(32);
            record.Property(row => row.ToPlanCode).HasColumnName("to_plan_code").HasMaxLength(32);
            record.Property(row => row.ActorAccountId).HasColumnName("actor_account_id");
            record.Property(row => row.ActorEmail).HasColumnName("actor_email").HasMaxLength(256).IsRequired();
            record.Property(row => row.Source).HasColumnName("source").HasConversion<string>().HasMaxLength(16);
            record.Property(row => row.OccurredAt).HasColumnName("occurred_at");
            record.Property(row => row.Note).HasColumnName("note").HasMaxLength(500);
            record.Property(row => row.ExternalReference).HasColumnName("external_reference").HasMaxLength(128);
            record.HasIndex(row => new { row.AccountId, row.OccurredAt });
        });
    }

    private void ConfigureLedgerOrder<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<T> property)
    {
        property.ValueGeneratedOnAdd();

        if (Database.IsNpgsql())
        {
            property.HasAnnotation(
                "Npgsql:ValueGenerationStrategy",
                Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);
        }
        else
        {
            property.HasAnnotation(
                "SqlServer:ValueGenerationStrategy",
                Microsoft.EntityFrameworkCore.Metadata.SqlServerValueGenerationStrategy.IdentityColumn);
        }
    }
}

/// <summary>
/// SQL Server's account context. The migration set that belongs to this engine is bound to this
/// type, so EF finds that set and never the other engine's.
/// </summary>
public sealed class SqlServerAccountsDbContext : AccountsDbContext
{
    public SqlServerAccountsDbContext(DbContextOptions<SqlServerAccountsDbContext> options)
        : base(options)
    {
    }
}

/// <summary>
/// Postgres's account context, kept apart from SQL Server's for the same reason: one context type
/// per engine is what keeps the two migration sets from being applied to the wrong database.
/// </summary>
public sealed class PostgresAccountsDbContext : AccountsDbContext
{
    public PostgresAccountsDbContext(DbContextOptions<PostgresAccountsDbContext> options)
        : base(options)
    {
    }
}
