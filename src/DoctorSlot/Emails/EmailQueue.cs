using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.Extensions.Options;

namespace DoctorSlot.Emails;

/// <summary>Writes the emails and adds them to the current unit of work. The caller's SaveChanges stores them.</summary>
public class EmailQueue(AppDbContext db, ClinicClock clock, IOptions<ClinicOptions> clinic)
{
    public void Booked(Appointment a) => Add(a, "Appointment confirmed",
        $"Your appointment with {a.Doctor.User.FullName} is booked for {clock.Format(a.StartsAt)}.\n"
        + $"Fee: BDT {a.Fee:0.##}, paid at the clinic.\n"
        + $"You can move or cancel it on our website until {clinic.Value.ChangeDeadlineHours} hours before it starts.");

    public void Moved(Appointment a, DateTime previous) => Add(a, "Appointment moved",
        $"Your appointment with {a.Doctor.User.FullName} has moved from {clock.Format(previous)} to {clock.Format(a.StartsAt)}.");

    public void Cancelled(Appointment a, bool byClinic) => Add(a, "Appointment cancelled",
        (byClinic
            ? $"We are sorry: the clinic had to cancel your appointment with {a.Doctor.User.FullName} on {clock.Format(a.StartsAt)}."
            : $"Your appointment with {a.Doctor.User.FullName} on {clock.Format(a.StartsAt)} is cancelled.")
        + (byClinic && a.CancelReason.Length > 0 ? $"\nReason: {a.CancelReason}" : "")
        + "\nYou can book another time on our website.");

    public void Reminder(Appointment a) => Add(a, "Appointment reminder",
        $"This is a reminder of your appointment with {a.Doctor.User.FullName} on {clock.Format(a.StartsAt)}.");

    private void Add(Appointment a, string subject, string text)
    {
        var now = clock.UtcNow;
        db.Emails.Add(new QueuedEmail
        {
            To = a.Patient.Email,
            Subject = subject,
            Body = $"Dear {a.Patient.FullName},\n\n{text}\n\n{clinic.Value.Name}\n{clinic.Value.Address}".TrimEnd() + "\n",
            CreatedAt = now,
            NextAttemptAt = now
        });
    }
}
