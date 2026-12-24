using Microsoft.Extensions.Options;

namespace DoctorSlot.Common;

public class ClinicOptions
{
    public const string Section = "Clinic";
    public string Name { get; set; } = "DoctorSlot Clinic";
    public string Address { get; set; } = "";
    public string TimeZone { get; set; } = "Asia/Dhaka";
    /// <summary>How many days ahead patients can book.</summary>
    public int BookingDays { get; set; } = 30;
    /// <summary>Patients cannot cancel or move an appointment later than this.</summary>
    public int ChangeDeadlineHours { get; set; } = 2;
    public int ReminderHours { get; set; } = 24;
    /// <summary>Stops one account from reserving a doctor's whole week.</summary>
    public int MaxUpcomingPerPatient { get; set; } = 5;
}

/// <summary>
/// The clinic's clock. Times are stored in UTC. Opening hours and calendar days belong to the clinic's own time zone,
/// so every conversion between the two goes through this class.
/// </summary>
public class ClinicClock(IOptions<ClinicOptions> options, TimeProvider time)
{
    public TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZone);

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;
    public DateOnly Today => DateOf(UtcNow);

    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, Zone);
    public DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(ToLocal(utc));

    /// <summary>The UTC moments between which a clinic day lies.</summary>
    public (DateTime From, DateTime To) DayRange(DateOnly date, int days = 1) => (StartOf(date), StartOf(date.AddDays(days)));

    public string Format(DateTime utc) =>
        ToLocal(utc).ToString("dddd d MMMM yyyy, h:mm tt", System.Globalization.CultureInfo.InvariantCulture);

    private DateTime StartOf(DateOnly date)
    {
        var midnight = date.ToDateTime(TimeOnly.MinValue);
        while (Zone.IsInvalidTime(midnight)) midnight = midnight.AddMinutes(30); // Some zones change clocks at midnight.
        return TimeZoneInfo.ConvertTimeToUtc(midnight, Zone);
    }
}
