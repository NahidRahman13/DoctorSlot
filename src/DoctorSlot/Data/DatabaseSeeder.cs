using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Common;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Data;

/// <summary>Applies migrations, creates the first admin and, in development, fills the clinic with fictional people.</summary>
public class DatabaseSeeder(
    AppDbContext db, AccountService accounts, CalendarService calendar, ClinicClock clock,
    IConfiguration configuration, ILogger<DatabaseSeeder> logger)
{
    public async Task SeedAsync()
    {
        await db.Database.MigrateAsync();
        if (await db.Users.AnyAsync(u => u.Role == UserRole.Admin)) return;

        if (configuration.GetValue<bool>("Seed:DemoData"))
        {
            await SeedDemoAsync(configuration["Seed:DemoPassword"]
                ?? throw new InvalidOperationException("Seed:DemoData needs Seed:DemoPassword."));
            return;
        }

        var (email, password) = (configuration["Seed:AdminEmail"], configuration["Seed:AdminPassword"]);
        if (string.IsNullOrWhiteSpace(email) || password is not { Length: >= 8 })
        {
            logger.LogWarning("There is no admin yet. Set Seed:AdminEmail and Seed:AdminPassword (8+ characters) and restart.");
            return;
        }
        db.Users.Add(await accounts.PrepareAsync("Administrator", email, "", password, UserRole.Admin));
        await db.SaveChangesAsync();
    }

    private async Task SeedDemoAsync(string password)
    {
        db.Users.Add(await accounts.PrepareAsync("Demo Admin", "admin@doctorslot.test", "", password, UserRole.Admin));
        var patient = await accounts.PrepareAsync("Demo Patient", "patient@doctorslot.test", "01700000001", password, UserRole.Patient);
        var second = await accounts.PrepareAsync("Karim Hossain", "karim@doctorslot.test", "01700000002", password, UserRole.Patient);
        db.Users.AddRange(patient, second);

        DayOfWeek[] weekdays = [DayOfWeek.Saturday, DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday];
        var doctors = new[]
        {
            await DoctorAsync("Dr. Farhana Rahman", "farhana", "Medicine", "MBBS, FCPS (Medicine)", 1000, 20,
                "Fever, diabetes, blood pressure and general check-ups for adults.", weekdays, (9, 13), (17, 20)),
            await DoctorAsync("Dr. Imran Chowdhury", "imran", "Cardiology", "MBBS, MD (Cardiology)", 1500, 30,
                "Chest pain, high blood pressure and follow-up after heart treatment.", [weekdays[0], weekdays[2], weekdays[4]], (16, 21)),
            await DoctorAsync("Dr. Nusrat Jahan", "nusrat", "Child health", "MBBS, DCH", 900, 15,
                "Newborn care, vaccination, growth and common childhood illness.", weekdays, (10, 14)),
            await DoctorAsync("Dr. Tanvir Ahmed", "tanvir", "Skin", "MBBS, DDV", 1200, 15,
                "Acne, eczema, hair loss and skin infections.", [weekdays[1], weekdays[3], weekdays[5]], (15, 20)),
            await DoctorAsync("Dr. Sadia Islam", "sadia", "Women's health", "MBBS, FCPS (Gynaecology)", 1200, 20,
                "Pregnancy care, periods and family planning.", weekdays, (11, 13), (18, 21))
        };
        db.Doctors.AddRange(doctors);
        await db.SaveChangesAsync();

        // A finished visit, so there is a history to look at.
        var lastWeek = clock.DayRange(clock.Today.AddDays(-7)).From.AddHours(10);
        db.Appointments.Add(new Appointment
        {
            Doctor = doctors[0], Patient = patient, StartsAt = lastWeek, EndsAt = lastWeek.AddMinutes(20), Fee = 1000,
            Status = AppointmentStatus.Completed, Reason = "Fever for three days", CreatedAt = lastWeek.AddDays(-2),
            Prescription = "Paracetamol 500 mg when feverish. Rest and plenty of water. Come back if the fever lasts five days.",
            PrivateNotes = "Demo note: probably viral."
        });

        var slots = (await calendar.FreeSlotsAsync([doctors[0].Id], clock.Today, 3))[doctors[0].Id].SelectMany(d => d.Slots).ToList();
        foreach (var (slot, who, reason) in new[] { (slots[1], second, "Follow-up for blood pressure"), (slots[4], patient, "General check-up") })
            db.Appointments.Add(new Appointment
            {
                Doctor = doctors[0], Patient = who, StartsAt = slot, EndsAt = slot.AddMinutes(20), Fee = 1000, Reason = reason, CreatedAt = clock.UtcNow
            });
        await db.SaveChangesAsync();

        async Task<Doctor> DoctorAsync(string name, string login, string specialty, string qualifications, decimal fee, int minutes,
            string about, DayOfWeek[] days, params (int From, int To)[] sessions) => new()
        {
            User = await accounts.PrepareAsync(name, $"{login}@doctorslot.test", "", password, UserRole.Doctor),
            Specialty = specialty, Qualifications = qualifications, Fee = fee, SlotMinutes = minutes, About = about,
            Hours = [.. from day in days from s in sessions
                        select new WorkingHours { Day = day, Start = new TimeOnly(s.From, 0), End = new TimeOnly(s.To, 0) }]
        };
    }
}
