using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DoctorSlot.Booking;

public record DaySlots(DateOnly Date, List<DateTime> Slots);

/// <summary>Answers "when is this doctor free?" for the website and, inside its transaction, for a booking.</summary>
public class CalendarService(AppDbContext db, ClinicClock clock, IOptions<ClinicOptions> clinic)
{
    public DateOnly LastBookableDay => clock.Today.AddDays(clinic.Value.BookingDays);

    /// <param name="ignoreAppointmentId">The appointment being moved: its own time counts as free.</param>
    public async Task<Dictionary<int, List<DaySlots>>> FreeSlotsAsync(
        IReadOnlyCollection<int> doctorIds, DateOnly from, int days, int? ignoreAppointmentId = null, CancellationToken ct = default)
    {
        if (from < clock.Today) from = clock.Today;
        var to = from.AddDays(days - 1);
        if (to > LastBookableDay) to = LastBookableDay;
        if (to < from) return doctorIds.ToDictionary(id => id, _ => new List<DaySlots>());

        var doctors = await db.Doctors.AsNoTracking().AsSplitQuery()
            .Where(d => doctorIds.Contains(d.Id) && d.IsAccepting)
            .Include(d => d.Hours)
            .Include(d => d.DaysOff.Where(o => o.Date >= from && o.Date <= to))
            .ToListAsync(ct);

        var (rangeStart, rangeEnd) = (clock.DayRange(from).From, clock.DayRange(to).To);
        var busy = (await db.Appointments
                .Where(a => doctorIds.Contains(a.DoctorId) && a.Status != AppointmentStatus.Cancelled
                    && a.Id != ignoreAppointmentId && a.StartsAt < rangeEnd && a.EndsAt > rangeStart)
                .Select(a => new { a.DoctorId, a.StartsAt, a.EndsAt })
                .ToListAsync(ct))
            .ToLookup(a => a.DoctorId, a => new TimeSpanUtc(a.StartsAt, a.EndsAt));

        var now = clock.UtcNow;
        return doctors.ToDictionary(d => d.Id, d =>
        {
            var taken = busy[d.Id].ToList();
            return Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
                .Select(from.AddDays)
                .Select(date => new DaySlots(date, d.DaysOff.Any(o => o.Date == date)
                    ? []
                    : SlotCalculator.FreeSlots(date, d.Hours, d.SlotMinutes, taken, clock.Zone, now)))
                .ToList();
        });
    }

    public async Task<bool> IsFreeAsync(int doctorId, DateTime startsAt, int? ignoreAppointmentId, CancellationToken ct)
    {
        var free = await FreeSlotsAsync([doctorId], clock.DateOf(startsAt), 1, ignoreAppointmentId, ct);
        return free.TryGetValue(doctorId, out var days) && days.Any(d => d.Slots.Contains(startsAt));
    }
}
