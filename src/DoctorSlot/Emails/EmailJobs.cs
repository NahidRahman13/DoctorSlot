using DoctorSlot.Common;
using DoctorSlot.Data;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Emails;

/// <summary>
/// Background work started by Hangfire. What is left to do lives in our own tables, not in Hangfire, so nothing is
/// lost on a restart, and a job that runs twice at once does its work once.
/// </summary>
public class EmailJobs(AppDbContext db, EmailQueue queue, IEmailSender sender, ClinicClock clock, ILogger<EmailJobs> logger)
{
    public const int MaxAttempts = 5;

    public async Task QueueRemindersAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.UtcNow;
        var due = await db.Appointments.Include(a => a.Doctor).ThenInclude(d => d.User).Include(a => a.Patient)
            .Where(a => a.RemindAt <= now && a.Status == AppointmentStatus.Booked)
            .OrderBy(a => a.RemindAt).Take(200)
            .ToListAsync(ct);
        foreach (var appointment in due)
        {
            // After a long outage the appointment may be over already.
            if (appointment.StartsAt > now) queue.Reminder(appointment);
            appointment.RemindAt = null;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task SendQueuedAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var waiting = await db.Emails.AsNoTracking()
            .Where(e => e.SentAt == null && e.Attempts < MaxAttempts && e.NextAttemptAt <= now)
            .OrderBy(e => e.Id).Take(50)
            .ToListAsync(ct);

        foreach (var email in waiting)
        {
            // Claim it first: only one job can raise the counter from this value.
            var retryAt = clock.UtcNow.AddMinutes(Math.Pow(5, email.Attempts)); // 1, 5, 25, 125 minutes
            var claimed = await db.Emails.Where(e => e.Id == email.Id && e.Attempts == email.Attempts && e.SentAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.Attempts, email.Attempts + 1)
                    .SetProperty(e => e.NextAttemptAt, retryAt), ct);
            if (claimed == 0) continue;

            try
            {
                await sender.SendAsync(email.To, email.Subject, email.Body, ct);
                var sentAt = clock.UtcNow;
                await db.Emails.Where(e => e.Id == email.Id).ExecuteUpdateAsync(s => s
                    .SetProperty(e => e.SentAt, sentAt).SetProperty(e => e.LastError, ""), CancellationToken.None);
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(e, "Email {Id} was not sent, attempt {Attempt} of {Max}.", email.Id, email.Attempts + 1, MaxAttempts);
                var error = e.Message.Length <= 500 ? e.Message : e.Message[..500];
                await db.Emails.Where(x => x.Id == email.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastError, error), ct);
            }
        }
    }
}
