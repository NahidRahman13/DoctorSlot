using System.ComponentModel.DataAnnotations;
using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Common;
using DoctorSlot.Data;
using DoctorSlot.Emails;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Admin;

public record AdminDoctorDto(
    int Id, string Name, string Email, string Specialty, string Qualifications, string About, decimal Fee, bool IsAccepting, int Upcoming);

public record CreateDoctorRequest(
    [property: Required, StringLength(100, MinimumLength = 2)] string Name,
    [property: Required, EmailAddress, StringLength(200)] string Email,
    [property: Required, StringLength(100, MinimumLength = 8)] string Password,
    [property: Required, StringLength(100, MinimumLength = 2)] string Specialty,
    [property: Required, StringLength(300, MinimumLength = 2)] string Qualifications,
    [property: StringLength(2000)] string? About,
    [property: Range(0, 100000)] decimal Fee);

public record UpdateDoctorRequest(
    [property: Required, StringLength(100, MinimumLength = 2)] string Name,
    [property: Required, StringLength(100, MinimumLength = 2)] string Specialty,
    [property: Required, StringLength(300, MinimumLength = 2)] string Qualifications,
    [property: StringLength(2000)] string? About,
    [property: Range(0, 100000)] decimal Fee,
    bool IsAccepting);

public record EmailDto(int Id, string To, string Subject, DateTime CreatedAt, DateTime? SentAt, int Attempts, string LastError, bool GaveUp);

public static class AdminEndpoints
{
    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Admin);

        group.MapGet("/appointments", async (DateOnly? date, [Range(1, 14)] int? days, int? doctorId, AppointmentService appointments, ClinicClock clock, CancellationToken ct) =>
        {
            var (from, to) = clock.DayRange(date ?? clock.Today, days ?? 1);
            var list = await appointments.WithPeople.AsNoTracking().Where(a => a.StartsAt >= from && a.StartsAt < to && (doctorId == null || a.DoctorId == doctorId))
                .OrderBy(a => a.StartsAt).ThenBy(a => a.DoctorId).ToListAsync(ct);
            return list.ConvertAll(a => appointments.ToDto(a, UserRole.Admin));
        });

        group.MapGet("/doctors", async (AppDbContext db, ClinicClock clock, CancellationToken ct) =>
        {
            var now = clock.UtcNow;
            return await db.Doctors.OrderBy(d => d.User.FullName).Select(d => new AdminDoctorDto(
                d.Id, d.User.FullName, d.User.Email, d.Specialty, d.Qualifications, d.About, d.Fee, d.IsAccepting,
                db.Appointments.Count(a => a.DoctorId == d.Id && a.Status == AppointmentStatus.Booked && a.StartsAt > now))).ToListAsync(ct);
        });

        group.MapPost("/doctors", async (CreateDoctorRequest request, AppDbContext db, AccountService accounts, CancellationToken ct) =>
        {
            var user = await accounts.PrepareAsync(request.Name, request.Email, "", request.Password, UserRole.Doctor, ct);
            var doctor = new Doctor
            {
                User = user, Specialty = request.Specialty.Trim(), Qualifications = request.Qualifications.Trim(),
                About = request.About?.Trim() ?? "", Fee = request.Fee
            };
            db.Doctors.Add(doctor);
            await db.SaveChangesAsync(ct);
            return TypedResults.Created($"/api/doctors/{doctor.Id}", new { doctor.Id });
        });

        group.MapPut("/doctors/{id:int}", async (int id, UpdateDoctorRequest request, AppDbContext db, CancellationToken ct) =>
        {
            var doctor = await db.Doctors.Include(d => d.User).FirstOrDefaultAsync(d => d.Id == id, ct)
                ?? throw new NotFoundException("Doctor not found.");
            doctor.User.FullName = request.Name.Trim();
            doctor.Specialty = request.Specialty.Trim();
            doctor.Qualifications = request.Qualifications.Trim();
            doctor.About = request.About?.Trim() ?? "";
            doctor.Fee = request.Fee;
            doctor.IsAccepting = request.IsAccepting;
            await db.SaveChangesAsync(ct);
            return TypedResults.NoContent();
        });

        group.MapGet("/emails", (AppDbContext db, CancellationToken ct) =>
            db.Emails.OrderByDescending(e => e.Id).Take(100).Select(e => new EmailDto(
                e.Id, e.To, e.Subject, e.CreatedAt, e.SentAt, e.Attempts, e.LastError,
                e.SentAt == null && e.Attempts >= EmailJobs.MaxAttempts)).ToListAsync(ct));

        // After the mail settings are fixed, an admin can start over with an email the app gave up on.
        group.MapPost("/emails/{id:int}/retry", async (int id, AppDbContext db, ClinicClock clock, CancellationToken ct) =>
        {
            var now = clock.UtcNow;
            var updated = await db.Emails.Where(e => e.Id == id && e.SentAt == null && e.Attempts >= EmailJobs.MaxAttempts)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.Attempts, 0).SetProperty(e => e.NextAttemptAt, now), ct);
            return updated == 1 ? TypedResults.NoContent() : throw new NotFoundException("There is no failed email with this number.");
        });
    }
}
