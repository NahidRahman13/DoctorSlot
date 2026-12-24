using System.ComponentModel.DataAnnotations;
using DoctorSlot.Common;
using DoctorSlot.Data;
using DoctorSlot.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DoctorSlot.Booking;

public record BookRequest(int DoctorId, DateTimeOffset StartsAt, [property: StringLength(500)] string? Reason);
public record MoveRequest(DateTimeOffset StartsAt);
public record CancelRequest([property: StringLength(300)] string? Reason);

/// <summary>PrivateNotes is filled in for doctors only.</summary>
public record AppointmentDto(
    int Id, int DoctorId, string DoctorName, string Specialty, int PatientId, string PatientName, string PatientPhone,
    DateTime StartsAt, DateTime EndsAt, AppointmentStatus Status, string Reason, decimal Fee, string CancelReason,
    string Prescription, string? PrivateNotes, bool CanChange);

/// <summary>
/// Booking, moving and cancelling. Each change runs in one write transaction. SQLite allows a single writer at a time,
/// so nobody can take the slot between the check and the save.
/// </summary>
public class AppointmentService(
    AppDbContext db, CalendarService calendar, EmailQueue emails, ClinicClock clock, IOptions<ClinicOptions> clinic)
{
    private const string Taken = "This time is no longer free. Choose another one.";

    public async Task<AppointmentDto> BookAsync(int patientId, BookRequest request, CancellationToken ct = default)
    {
        var startsAt = request.StartsAt.UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var doctor = await db.Doctors.Include(d => d.User)
            .FirstOrDefaultAsync(d => d.Id == request.DoctorId && d.IsAccepting, ct)
            ?? throw new NotFoundException("This doctor is not taking appointments.");
        var patient = await db.Users.FirstAsync(u => u.Id == patientId, ct);

        if (!await calendar.IsFreeAsync(doctor.Id, startsAt, null, ct)) throw new ConflictException(Taken);
        var endsAt = startsAt.AddMinutes(doctor.SlotMinutes);
        await EnsurePatientIsFreeAsync(patientId, startsAt, endsAt, null, ct);

        var now = clock.UtcNow;
        var limit = clinic.Value.MaxUpcomingPerPatient;
        if (await db.Appointments.CountAsync(a =>
                a.PatientId == patientId && a.Status == AppointmentStatus.Booked && a.StartsAt > now, ct) >= limit)
            throw new BusinessRuleException($"You already have {limit} upcoming appointments. Cancel one to book another.");

        var appointment = new Appointment
        {
            Doctor = doctor,
            Patient = patient,
            StartsAt = startsAt,
            EndsAt = endsAt,
            Reason = request.Reason?.Trim() ?? "",
            Fee = doctor.Fee,
            CreatedAt = now,
            RemindAt = ReminderFor(startsAt)
        };
        db.Appointments.Add(appointment);
        emails.Booked(appointment);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(appointment, UserRole.Patient);
    }

    /// <summary>Patients until the deadline. The doctor concerned and admins until the appointment starts.</summary>
    public async Task<AppointmentDto> MoveAsync(
        int userId, UserRole role, int id, MoveRequest request, CancellationToken ct = default)
    {
        var startsAt = request.StartsAt.UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var appointment = await FindAsync(id, userId, role, ct);
        if (role == UserRole.Patient) EnsurePatientCanChange(appointment);
        else if (appointment.Status != AppointmentStatus.Booked || appointment.StartsAt <= clock.UtcNow)
            throw new BusinessRuleException("Only a booked appointment that has not started can be moved.");

        if (appointment.StartsAt == startsAt) throw new BusinessRuleException("The appointment is already at this time.");
        if (!await calendar.IsFreeAsync(appointment.DoctorId, startsAt, id, ct)) throw new ConflictException(Taken);
        var endsAt = startsAt.AddMinutes(appointment.Doctor.SlotMinutes);
        await EnsurePatientIsFreeAsync(appointment.PatientId, startsAt, endsAt, id, ct);

        var previous = appointment.StartsAt;
        appointment.StartsAt = startsAt;
        appointment.EndsAt = endsAt;
        appointment.RemindAt = ReminderFor(startsAt);
        emails.Moved(appointment, previous);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(appointment, role);
    }

    public async Task<AppointmentDto> CancelAsync(
        int userId, UserRole role, int id, CancelRequest request, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var appointment = await FindAsync(id, userId, role, ct);
        if (role == UserRole.Patient) EnsurePatientCanChange(appointment);
        else if (appointment.Status != AppointmentStatus.Booked)
            throw new BusinessRuleException("Only a booked appointment can be cancelled.");

        Cancel(appointment, request.Reason?.Trim() ?? "", byClinic: role != UserRole.Patient);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToDto(appointment, role);
    }

    /// <summary>Changes the appointment and queues the email. The caller saves.</summary>
    public void Cancel(Appointment appointment, string reason, bool byClinic)
    {
        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancelReason = reason;
        appointment.RemindAt = null;
        emails.Cancelled(appointment, byClinic);
    }

    public async Task<AppointmentDto> GetAsync(int userId, UserRole role, int id, CancellationToken ct = default) =>
        ToDto(await FindAsync(id, userId, role, ct), role);

    /// <summary>A patient's own list: coming appointments soonest first, the rest newest first.</summary>
    public async Task<List<AppointmentDto>> ListForPatientAsync(int patientId, bool upcoming, CancellationToken ct = default)
    {
        var now = clock.UtcNow;
        var query = WithPeople.AsNoTracking().Where(a => a.PatientId == patientId);
        query = upcoming
            ? query.Where(a => a.Status == AppointmentStatus.Booked && a.EndsAt > now).OrderBy(a => a.StartsAt)
            : query.Where(a => a.Status != AppointmentStatus.Booked || a.EndsAt <= now).OrderByDescending(a => a.StartsAt).Take(100);
        return (await query.ToListAsync(ct)).ConvertAll(a => ToDto(a, UserRole.Patient));
    }

    public IQueryable<Appointment> WithPeople =>
        db.Appointments.Include(a => a.Doctor).ThenInclude(d => d.User).Include(a => a.Patient);

    /// <summary>Other people's appointments look exactly like missing ones.</summary>
    public async Task<Appointment> FindAsync(int id, int userId, UserRole role, CancellationToken ct) =>
        await WithPeople.FirstOrDefaultAsync(a => a.Id == id
            && (role == UserRole.Admin
                || (role == UserRole.Doctor && a.Doctor.UserId == userId)
                || (role == UserRole.Patient && a.PatientId == userId)), ct)
        ?? throw new NotFoundException("Appointment not found.");

    public AppointmentDto ToDto(Appointment a, UserRole viewer) => new(
        a.Id, a.DoctorId, a.Doctor.User.FullName, a.Doctor.Specialty, a.PatientId, a.Patient.FullName, a.Patient.Phone,
        a.StartsAt, a.EndsAt, a.Status, a.Reason, a.Fee, a.CancelReason, a.Prescription,
        viewer == UserRole.Doctor ? a.PrivateNotes : null,
        viewer == UserRole.Patient ? PatientCanChange(a) : a.Status == AppointmentStatus.Booked);

    private bool PatientCanChange(Appointment a) =>
        a.Status == AppointmentStatus.Booked && a.StartsAt >= clock.UtcNow.AddHours(clinic.Value.ChangeDeadlineHours);

    private void EnsurePatientCanChange(Appointment appointment)
    {
        if (appointment.Status != AppointmentStatus.Booked)
            throw new BusinessRuleException("Only a booked appointment can be changed.");
        if (!PatientCanChange(appointment))
            throw new BusinessRuleException(
                $"Appointments can be changed until {clinic.Value.ChangeDeadlineHours} hours before they start. Call the clinic instead.");
    }

    private async Task EnsurePatientIsFreeAsync(int patientId, DateTime start, DateTime end, int? ignoreId, CancellationToken ct)
    {
        if (await db.Appointments.AnyAsync(a => a.PatientId == patientId && a.Id != ignoreId
                && a.Status == AppointmentStatus.Booked && a.StartsAt < end && a.EndsAt > start, ct))
            throw new BusinessRuleException("The patient has another appointment at this time.");
    }

    /// <summary>No reminder for late bookings: the confirmation has only just arrived.</summary>
    private DateTime? ReminderFor(DateTime startsAt)
    {
        var due = startsAt.AddHours(-clinic.Value.ReminderHours);
        return due > clock.UtcNow ? due : null;
    }
}
