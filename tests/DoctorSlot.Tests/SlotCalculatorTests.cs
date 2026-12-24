using DoctorSlot.Booking;
using DoctorSlot.Data;

namespace DoctorSlot.Tests;

public class SlotCalculatorTests
{
    private static readonly TimeZoneInfo Dhaka = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
    private static readonly DateOnly Monday = new(2026, 3, 2);

    private static WorkingHours Session(DayOfWeek day, string start, string end) =>
        new() { Day = day, Start = TimeOnly.Parse(start), End = TimeOnly.Parse(end) };

    private static DateTime Utc(int day, int hour, int minute) => new(2026, 3, day, hour, minute, 0, DateTimeKind.Utc);

    private static List<DateTime> Slots(IEnumerable<WorkingHours> hours, int minutes, DateTime? earliest = null, params TimeSpanUtc[] busy) =>
        SlotCalculator.FreeSlots(Monday, hours, minutes, busy, Dhaka, earliest ?? DateTime.MinValue);

    [Fact]
    public void Clinic_hours_become_utc_and_an_incomplete_slot_is_dropped() =>
        // 09:00 in Dhaka is 03:00 UTC. The slot at 09:40 would end after closing.
        Assert.Equal([Utc(2, 3, 0), Utc(2, 3, 20)], Slots([Session(DayOfWeek.Monday, "09:00", "09:50")], 20));

    [Fact]
    public void Two_sessions_are_listed_in_order_and_other_days_are_ignored() =>
        Assert.Equal([Utc(2, 3, 0), Utc(2, 11, 0)], Slots(
            [Session(DayOfWeek.Monday, "17:00", "17:30"), Session(DayOfWeek.Monday, "09:00", "09:30"), Session(DayOfWeek.Tuesday, "12:00", "13:00")], 30));

    [Fact]
    public void A_booking_with_an_older_length_blocks_every_slot_it_touches() =>
        // Booked 09:10 to 09:40. With 20-minute slots, 09:00, 09:20 are touched and 09:40 is free.
        Assert.Equal([Utc(2, 3, 40)], Slots([Session(DayOfWeek.Monday, "09:00", "10:00")], 20, null,
            new TimeSpanUtc(Utc(2, 3, 10), Utc(2, 3, 40))));

    [Fact]
    public void Past_slots_are_left_out() =>
        Assert.Equal([Utc(2, 3, 30)], Slots([Session(DayOfWeek.Monday, "09:00", "10:00")], 30, Utc(2, 3, 1)));

    [Fact]
    public void Times_skipped_by_daylight_saving_are_not_offered()
    {
        // In Berlin, 29 March 2026 goes from 02:00 straight to 03:00.
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var slots = SlotCalculator.FreeSlots(new(2026, 3, 29), [Session(DayOfWeek.Sunday, "01:00", "04:00")], 60, [], berlin, DateTime.MinValue);
        Assert.Equal([Utc(29, 0, 0), Utc(29, 1, 0)], slots);
    }
}
