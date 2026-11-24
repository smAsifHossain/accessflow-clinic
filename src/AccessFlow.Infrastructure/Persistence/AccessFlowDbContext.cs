using AccessFlow.Domain;
using AccessFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AccessFlow.Infrastructure.Persistence;

public sealed class AccessFlowDbContext(DbContextOptions<AccessFlowDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Clinic> Clinics => Set<Clinic>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<VisitType> VisitTypes => Set<VisitType>();
    public DbSet<PatientProfile> Patients => Set<PatientProfile>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<WaitlistEntry> WaitlistEntries => Set<WaitlistEntry>();
    public DbSet<SlotOffer> SlotOffers => Set<SlotOffer>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<DemoEmailMessage> DemoEmails => Set<DemoEmailMessage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Clinic>().Property(x => x.Name).HasMaxLength(160);
        builder.Entity<Location>().Property(x => x.Name).HasMaxLength(120);
        builder.Entity<Location>().Property(x => x.Address).HasMaxLength(240);
        builder.Entity<Provider>().Property(x => x.Name).HasMaxLength(120);
        builder.Entity<Provider>().Property(x => x.Specialty).HasMaxLength(120);
        builder.Entity<VisitType>().Property(x => x.Name).HasMaxLength(120);
        builder.Entity<PatientProfile>().Property(x => x.FullName).HasMaxLength(160);
        builder.Entity<PatientProfile>().Property(x => x.Email).HasMaxLength(256);
        builder.Entity<PatientProfile>().HasIndex(x => new { x.ClinicId, x.Email });

        builder.Entity<Appointment>().Property(x => x.Status).HasConversion<string>();
        builder.Entity<Appointment>().Property(x => x.RiskLevel).HasConversion<string>();
        builder.Entity<Appointment>().HasIndex(x => new { x.ClinicId, x.StartsAtUtc });
        builder.Entity<Appointment>().HasIndex(x => new { x.ProviderId, x.StartsAtUtc });

        builder.Entity<WaitlistEntry>().Property(x => x.Status).HasConversion<string>();
        builder.Entity<WaitlistEntry>().HasIndex(x => new { x.ClinicId, x.Status, x.VisitTypeId });
        builder.Entity<SlotOffer>().Property(x => x.Status).HasConversion<string>();
        builder.Entity<SlotOffer>().HasIndex(x => x.PublicToken).IsUnique();
        builder.Entity<UserSession>().HasIndex(x => x.TokenHash).IsUnique();
        builder.Entity<DemoEmailMessage>().HasIndex(x => new { x.Recipient, x.CreatedAtUtc });

        // SQLite has no native DateTimeOffset type. The binary UTC representation keeps
        // expiry and schedule comparisons server-side while production can use timestamptz.
        var dateTimeOffsetConverter = new DateTimeOffsetToBinaryConverter();
        foreach (var property in builder.Model.GetEntityTypes().SelectMany(x => x.GetProperties()))
        {
            if (property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
            {
                property.SetValueConverter(dateTimeOffsetConverter);
            }
        }
    }
}
