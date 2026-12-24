using System.ComponentModel.DataAnnotations;
using DoctorSlot.Booking;
using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DoctorSlot.Doctors;

public record DoctorDto(
    int Id, string Name, string Specialty, string Qualifications, string About, decimal Fee, int SlotMinutes, DateTime? NextFree);

public record ClinicDto(string Name, string Address, string TimeZone, int BookingDays, int ChangeDeadlineHours);

/// <summary>The public pages: who works here and when they are free. Free times show no patient data.</summary>
public static class DoctorDirectory
{
    public static void MapDirectory(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api").WithTags("Doctors").AllowAnonymous();

        group.MapGet("/clinic", (IOptions<ClinicOptions> options) => new ClinicDto(
            options.Value.Name, options.Value.Address, options.Value.TimeZone, options.Value.BookingDays, options.Value.ChangeDeadlineHours));

        group.MapGet("/doctors", async (string? specialty, AppDbContext db, CalendarService calendar, IOptions<ClinicOptions> options, CancellationToken ct) =>
        {
            var doctors = await db.Doctors.AsNoTracking().Include(d => d.User)
                .Where(d => d.IsAccepting && (string.IsNullOrEmpty(specialty) || d.Specialty == specialty))
                .OrderBy(d => d.User.FullName).ToListAsync(ct);
            var free = await calendar.FreeSlotsAsync(
                doctors.ConvertAll(d => d.Id), DateOnly.MinValue, options.Value.BookingDays, ct: ct);
            return doctors.ConvertAll(d => ToDto(d, free.GetValueOrDefault(d.Id)));
        });

        group.MapGet("/doctors/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
            ToDto(await db.Doctors.AsNoTracking().Include(d => d.User).FirstOrDefaultAsync(d => d.Id == id && d.IsAccepting, ct)
                ?? throw new NotFoundException("Doctor not found."), null));

        group.MapGet("/doctors/{id:int}/slots", async (
            int id, DateOnly? from, [Range(1, 14)] int? days, CalendarService calendar, ClinicClock clock, CancellationToken ct) =>
        {
            var free = await calendar.FreeSlotsAsync([id], from ?? clock.Today, days ?? 7, ct: ct);
            return free.TryGetValue(id, out var result) ? result : throw new NotFoundException("Doctor not found.");
        });
    }

    private static DoctorDto ToDto(Doctor d, List<DaySlots>? free) => new(
        d.Id, d.User.FullName, d.Specialty, d.Qualifications, d.About, d.Fee, d.SlotMinutes,
        free?.SelectMany(day => day.Slots).Cast<DateTime?>().FirstOrDefault());
}
