using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DoctorSlot.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<WorkingHours> WorkingHours => Set<WorkingHours>();
    public DbSet<DayOff> DaysOff => Set<DayOff>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<QueuedEmail> Emails => Set<QueuedEmail>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<decimal>().HavePrecision(18, 2);
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        builder.Properties<UserRole>().HaveConversion<string>().HaveMaxLength(20);
        builder.Properties<AppointmentStatus>().HaveConversion<string>().HaveMaxLength(20);
        builder.Properties<DayOfWeek>().HaveConversion<string>().HaveMaxLength(10);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.HasIndex(x => x.Email).IsUnique();
        });

        model.Entity<Doctor>(e =>
        {
            e.Property(x => x.Specialty).HasMaxLength(100);
            e.Property(x => x.Qualifications).HasMaxLength(300);
            e.Property(x => x.About).HasMaxLength(2000);
            e.HasOne(x => x.User).WithOne().HasForeignKey<Doctor>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<DayOff>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasIndex(x => new { x.DoctorId, x.Date }).IsUnique();
        });

        model.Entity<Appointment>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(300);
            e.Property(x => x.Prescription).HasMaxLength(4000);
            e.Property(x => x.PrivateNotes).HasMaxLength(4000);
            e.HasOne(x => x.Doctor).WithMany().OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Patient).WithMany().OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.PatientId, x.StartsAt });
            e.HasIndex(x => x.RemindAt);

            // Last line of defence: the database itself refuses two live appointments at the same time.
            e.HasIndex(x => new { x.DoctorId, x.StartsAt }).IsUnique().HasFilter("\"Status\" <> 'Cancelled'");
        });

        model.Entity<QueuedEmail>(e =>
        {
            e.Property(x => x.To).HasMaxLength(200);
            e.Property(x => x.Subject).HasMaxLength(200);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasIndex(x => new { x.SentAt, x.NextAttemptAt });
        });
    }

    /// <summary>Marks values read back as UTC, so the API sends them with a trailing "Z".</summary>
    private class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        value => value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
