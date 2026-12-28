using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Veeam.VSPC.Plugin.SDK.Data;

namespace BaptisteTellier.Plugin.HealthCheck.Runs;

public sealed class HealthDbContext : DbContext
{
    public HealthDbContext(DbContextOptions<HealthDbContext> options)
        : base(options)
    {
    }

    public DbSet<HealthRun> Runs => Set<HealthRun>();

    public DbSet<HealthRunFinding> Findings => Set<HealthRunFinding>();

    public DbSet<HealthRunReport> Reports => Set<HealthRunReport>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) => builder.UseUtcTextDateTimeOffset();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<HealthRun>(entity =>
        {
            entity.ToTable("Runs");
            entity.HasKey(run => run.Id);
            entity.Property(run => run.ServerName).HasMaxLength(256);
            entity.Property(run => run.CompanyName).HasMaxLength(256);
            entity.Property(run => run.Error).HasMaxLength(1000);
            entity.Property(run => run.State).HasMaxLength(16)
                .HasConversion(new ValueConverter<RunState, string>(value => RunNames.ToStored(value), stored => RunNames.ParseState(stored)));
            entity.Property(run => run.Trigger).HasMaxLength(16)
                .HasConversion(new ValueConverter<RunTrigger, string>(value => RunNames.ToStored(value), stored => RunNames.ParseTrigger(stored)));
            entity.HasIndex(run => new { run.BackupServerUid, run.CreatedAt });
            entity.HasIndex(run => run.CreatedAt);
        });

        builder.Entity<HealthRunFinding>(entity =>
        {
            entity.ToTable("Findings");
            entity.HasKey(finding => new { finding.RunId, finding.CheckId });
            entity.Property(finding => finding.CheckId).HasMaxLength(64);
            entity.Property(finding => finding.CheckTitle).HasMaxLength(256);
            entity.HasOne<HealthRun>().WithMany().HasForeignKey(finding => finding.RunId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<HealthRunReport>(entity =>
        {
            entity.ToTable("Reports");
            entity.HasKey(report => report.RunId);
            entity.HasOne<HealthRun>().WithOne().HasForeignKey<HealthRunReport>(report => report.RunId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
