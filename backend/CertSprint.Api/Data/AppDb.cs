using Microsoft.EntityFrameworkCore;

namespace CertSprint.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<AppConfig> AppConfigs => Set<AppConfig>();
    public DbSet<Certification> Certifications => Set<Certification>();
    public DbSet<MonthlyPlan> MonthlyPlans => Set<MonthlyPlan>();
    public DbSet<DailySprint> DailySprints => Set<DailySprint>();
    public DbSet<LinkedInMilestone> LinkedInMilestones => Set<LinkedInMilestone>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppConfig>(e => { e.Property(x => x.Key).HasMaxLength(64); e.HasIndex(x => x.Key).IsUnique(); });
        b.Entity<Certification>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(255);
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Status).HasMaxLength(16);
            e.Property(x => x.Url).HasMaxLength(1024);
        });
        b.Entity<MonthlyPlan>(e =>
        {
            e.HasIndex(x => new { x.MonthIndex, x.CertificationId }).IsUnique();
            e.HasOne(x => x.Certification).WithMany().HasForeignKey(x => x.CertificationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DailySprint>(e => { e.HasIndex(x => x.Date).IsUnique(); e.Property(x => x.Status).HasMaxLength(16); });
        b.Entity<LinkedInMilestone>(e => e.HasIndex(x => x.MonthIndex).IsUnique());
        b.Entity<Voucher>(e => { e.Property(x => x.ProgramName).HasMaxLength(255); e.HasIndex(x => x.ProgramName).IsUnique(); });
    }
}
