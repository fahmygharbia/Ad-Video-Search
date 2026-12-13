using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AdSearch.Infrastructure.Accounts;

/// <summary>
/// The commercial surface's storage (design 9.1): accounts, what they agreed to, and what they have
/// used. Nothing about ads is here, because nothing about ads is stored.
/// </summary>
public sealed class AccountsDbContext : IdentityDbContext<AccountUser, IdentityRole<Guid>, Guid>
{
    public AccountsDbContext(DbContextOptions<AccountsDbContext> options)
        : base(options)
    {
    }

    public DbSet<TermsAcceptanceRow> TermsAcceptances => Set<TermsAcceptanceRow>();

    public DbSet<UsageCounterRow> UsageCounters => Set<UsageCounterRow>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        // Identity's own tables keep the design's names; its columns keep the names the framework
        // reads, because renaming them buys nothing and a hand-mapped Identity table is a place for
        // subtle mistakes.
        builder.Entity<AccountUser>().ToTable("users");
        builder.Entity<IdentityRole<Guid>>().ToTable("roles");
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
    }
}
