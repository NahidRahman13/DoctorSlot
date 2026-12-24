using DoctorSlot.Data;

namespace DoctorSlot.Booking;

public readonly record struct TimeSpanUtc(DateTime Start, DateTime End);

/// <summary>Turns weekly opening hours into free start times. No database and no clock, so it is easy to test.</summary>
public static class SlotCalculator
{
    /// <param name="hours">The doctor's weekly hours, in clinic time.</param>
    /// <param name="busy">Existing appointments. They may have been booked when slots had another length.</param>
    /// <param name="earliest">Slots that start before this moment are left out.</param>
    /// <returns>Start times in UTC, in order.</returns>
    public static List<DateTime> FreeSlots(
        DateOnly date, IEnumerable<WorkingHours> hours, int slotMinutes,
        IReadOnlyCollection<TimeSpanUtc> busy, TimeZoneInfo zone, DateTime earliest)
    {
        var free = new List<DateTime>();
        foreach (var session in hours.Where(h => h.Day == date.DayOfWeek).OrderBy(h => h.Start))
        {
            var close = date.ToDateTime(session.End);
            for (var local = date.ToDateTime(session.Start); local.AddMinutes(slotMinutes) <= close; local = local.AddMinutes(slotMinutes))
            {
                if (zone.IsInvalidTime(local)) continue; // Skipped when clocks go forward.
                var start = TimeZoneInfo.ConvertTimeToUtc(local, zone);
                var end = start.AddMinutes(slotMinutes);
                if (start >= earliest && !busy.Any(b => b.Start < end && start < b.End)) free.Add(start);
            }
        }
        return free;
    }
}
