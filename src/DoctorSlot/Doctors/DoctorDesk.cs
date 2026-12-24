using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Doctors;

public record HoursDto(DayOfWeek Day, TimeOnly Start, TimeOnly End);
public record DayOffDto(int Id, DateOnly Date, string Reason);
public record ScheduleDto(int SlotMinutes, List<HoursDto> Hours, List<DayOffDto> DaysOff);
public record SaveScheduleRequest([property: Range(5, 120)] int SlotMinutes, [property: Required, MaxLength(42)] List<HoursDto> Hours);
public record AddDayOffRequest(DateOnly Date, [property: StringLength(200)] string? Reason, bool CancelBooked = false);
public record CompleteRequest(
    [property: StringLength(4000)] string? Prescription, [property: StringLength(4000)] string? PrivateNotes);

/// <summary>What a doctor does: the day's list, visit notes, opening hours and days off.</summary>
public class DoctorDesk(AppDbContext db, AppointmentService appointments, ClinicClock clock)
{
    public async Task<List<AppointmentDto>> DayAsync(int userId, DateOnly? date, int days, CancellationToken ct)
    {
        var (from, to) = clock.DayRange(date ?? clock.Today, days);
        var list = await appointments.WithPeople.AsNoTracking()
            .Where(a => a.Doctor.UserId == userId && a.StartsAt >= from && a.StartsAt < to && a.Status != AppointmentStatus.Cancelled)
            .OrderBy(a => a.StartsAt).ToListAsync(ct);
        return list.ConvertAll(a => appointments.ToDto(a, UserRole.Doctor));
    }

    /// <summary>Saving again is allowed, so a doctor can correct a prescription.</summary>
    public async Task<AppointmentDto> CompleteAsync(int userId, int id, CompleteRequest request, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var appointment = await StartedAsync(userId, id, ct);
        appointment.Status = AppointmentStatus.Completed;
        appointment.Prescription = request.Prescription?.Trim() ?? "";
        appointment.PrivateNotes = request.PrivateNotes?.Trim() ?? "";
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return appointments.ToDto(appointment, UserRole.Doctor);
    }

    public async Task<AppointmentDto> NoShowAsync(int userId, int id, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var appointment = await StartedAsync(userId, id, ct);
        if (appointment.Status == AppointmentStatus.Completed)
            throw new BusinessRuleException("This visit is already completed.");
        appointment.Status = AppointmentStatus.NoShow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return appointments.ToDto(appointment, UserRole.Doctor);
    }

    /// <summary>Completed visits with any doctor of the clinic, but only for a patient this doctor sees.</summary>
    public async Task<List<AppointmentDto>> HistoryAsync(int userId, int patientId, CancellationToken ct)
    {
        if (!await db.Appointments.AnyAsync(a => a.PatientId == patientId && a.Doctor.UserId == userId
                && a.Status != AppointmentStatus.Cancelled, ct))
            throw new NotFoundException("Patient not found.");
        var visits = await appointments.WithPeople.AsNoTracking()
            .Where(a => a.PatientId == patientId && a.Status == AppointmentStatus.Completed)
            .OrderByDescending(a => a.StartsAt).Take(50).ToListAsync(ct);
        return visits.ConvertAll(a => appointments.ToDto(a, UserRole.Doctor));
    }

    public async Task<ScheduleDto> ScheduleAsync(int userId, CancellationToken ct)
    {
        var today = clock.Today;
        var doctor = await db.Doctors.AsNoTracking().AsSplitQuery()
            .Include(d => d.Hours).Include(d => d.DaysOff.Where(o => o.Date >= today))
            .FirstAsync(d => d.UserId == userId, ct);
        return new ScheduleDto(doctor.SlotMinutes,
            [.. doctor.Hours.OrderBy(h => h.Day).ThenBy(h => h.Start).Select(h => new HoursDto(h.Day, h.Start, h.End))],
            [.. doctor.DaysOff.OrderBy(o => o.Date).Select(o => new DayOffDto(o.Id, o.Date, o.Reason))]);
    }

    /// <summary>Changes what can be booked from now on. Existing appointments keep their time and length.</summary>
    public async Task<ScheduleDto> SaveScheduleAsync(int userId, SaveScheduleRequest request, CancellationToken ct)
    {
        foreach (var day in request.Hours.GroupBy(h => h.Day))
        {
            var sessions = day.OrderBy(h => h.Start).ToList();
            if (sessions.Any(h => h.End <= h.Start))
                throw new BusinessRuleException($"{day.Key}: the end must be later than the start.");
            if (sessions.Zip(sessions.Skip(1)).Any(pair => pair.Second.Start < pair.First.End))
                throw new BusinessRuleException($"{day.Key}: two sessions overlap.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var doctor = await db.Doctors.Include(d => d.Hours).FirstAsync(d => d.UserId == userId, ct);
        doctor.SlotMinutes = request.SlotMinutes;
        doctor.Hours.Clear();
        doctor.Hours.AddRange(request.Hours.Select(h => new WorkingHours { Day = h.Day, Start = h.Start, End = h.End }));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await ScheduleAsync(userId, ct);
    }

    /// <summary>A day with patients on it is refused unless the doctor agrees to cancel them. Each one gets an email.</summary>
    public async Task<ScheduleDto> AddDayOffAsync(int userId, AddDayOffRequest request, CancellationToken ct)
    {
        if (request.Date < clock.Today) throw new BusinessRuleException("Choose today or a later day.");
        var reason = request.Reason?.Trim() ?? "";

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var doctorId = await db.Doctors.Where(d => d.UserId == userId).Select(d => d.Id).FirstAsync(ct);
        if (await db.DaysOff.AnyAsync(o => o.DoctorId == doctorId && o.Date == request.Date, ct))
            throw new ConflictException("This day is already marked as off.");

        var (from, to) = clock.DayRange(request.Date);
        var now = clock.UtcNow;
        var booked = await appointments.WithPeople.Where(a => a.DoctorId == doctorId && a.Status == AppointmentStatus.Booked
            && a.StartsAt >= from && a.StartsAt < to && a.StartsAt > now).ToListAsync(ct);
        if (booked.Count > 0 && !request.CancelBooked)
            throw new ConflictException(booked.Count == 1
                ? "1 patient is booked on this day. Agree to cancel the appointment first."
                : $"{booked.Count} patients are booked on this day. Agree to cancel the appointments first.");

        foreach (var appointment in booked) appointments.Cancel(appointment, reason, byClinic: true);
        db.DaysOff.Add(new DayOff { DoctorId = doctorId, Date = request.Date, Reason = reason });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await ScheduleAsync(userId, ct);
    }

    public async Task<ScheduleDto> RemoveDayOffAsync(int userId, int id, CancellationToken ct)
    {
        var doctorId = await db.Doctors.Where(d => d.UserId == userId).Select(d => d.Id).FirstAsync(ct);
        if (await db.DaysOff.Where(o => o.Id == id && o.DoctorId == doctorId).ExecuteDeleteAsync(ct) == 0)
            throw new NotFoundException("Day off not found.");
        return await ScheduleAsync(userId, ct);
    }

    private async Task<Appointment> StartedAsync(int userId, int id, CancellationToken ct)
    {
        var appointment = await appointments.FindAsync(id, userId, UserRole.Doctor, ct);
        if (appointment.Status == AppointmentStatus.Cancelled) throw new BusinessRuleException("This appointment was cancelled.");
        if (appointment.StartsAt > clock.UtcNow) throw new BusinessRuleException("This appointment has not started yet.");
        return appointment;
    }
}

public static class DoctorDeskEndpoints
{
    public static void MapDoctorDesk(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/desk").WithTags("Doctor's desk").RequireAuthorization(Policies.Doctor);

        group.MapGet("/day", (DateOnly? date, [Range(1, 14)] int? days, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.DayAsync(user.GetId(), date, days ?? 1, ct));
        group.MapPost("/appointments/{id:int}/complete", (int id, CompleteRequest request, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.CompleteAsync(user.GetId(), id, request, ct));
        group.MapPost("/appointments/{id:int}/no-show", (int id, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.NoShowAsync(user.GetId(), id, ct));
        group.MapGet("/patients/{id:int}/history", (int id, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.HistoryAsync(user.GetId(), id, ct));
        group.MapGet("/schedule", (ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.ScheduleAsync(user.GetId(), ct));
        group.MapPut("/schedule", (SaveScheduleRequest request, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.SaveScheduleAsync(user.GetId(), request, ct));
        group.MapPost("/days-off", (AddDayOffRequest request, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.AddDayOffAsync(user.GetId(), request, ct));
        group.MapDelete("/days-off/{id:int}", (int id, ClaimsPrincipal user, DoctorDesk desk, CancellationToken ct) =>
            desk.RemoveDayOffAsync(user.GetId(), id, ct));
    }
}
