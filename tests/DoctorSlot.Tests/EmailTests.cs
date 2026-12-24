using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using DoctorSlot.Admin;
using DoctorSlot.Emails;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DoctorSlot.Tests;

public class EmailTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private readonly string _email = $"{Guid.NewGuid():N}@example.test";

    private IEnumerable<SentEmail> Received => api.Mail.Sent.Where(e => e.To == _email);
    private Task SendAsync() => api.RunJobAsync(j => j.SendQueuedAsync(default));

    [Fact]
    public async Task Booking_moving_and_cancelling_each_send_one_email()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync(_email);
        var slots = await patient.SlotsAsync(doctor.Id);
        var appointment = await patient.BookAsync(doctor.Id, slots[0]); // 8:00 in Dhaka
        await patient.MoveAsync(appointment.Id, slots[2]);
        await patient.CancelAsync(appointment.Id);

        // Two jobs at the same time must not send anything twice.
        await Task.WhenAll(SendAsync(), SendAsync(), SendAsync());

        Assert.Equal(["Appointment cancelled", "Appointment confirmed", "Appointment moved"], Received.Select(e => e.Subject).Order());
        Assert.Contains("8:00 AM", Received.Single(e => e.Subject == "Appointment confirmed").Body);
    }

    [Fact]
    public async Task Reminder_is_sent_once_when_it_is_due()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync(_email);
        var appointment = await patient.BookAsync(doctor.Id, (await patient.SlotsAsync(doctor.Id))[0]);
        Task Remind() => api.RunJobAsync(j => j.QueueRemindersAsync(default));

        await Remind();
        await SendAsync();
        Assert.DoesNotContain(Received, e => e.Subject == "Appointment reminder");

        await api.WithDbAsync(db => db.Appointments.Where(a => a.Id == appointment.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.RemindAt, DateTime.UtcNow.AddMinutes(-1))));
        await Task.WhenAll(Remind(), Remind(), Remind());
        await SendAsync();
        Assert.Single(Received, e => e.Subject == "Appointment reminder");
    }

    [Fact]
    public async Task Failing_mail_server_does_not_stop_bookings_and_the_email_is_retried()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync(_email);
        api.Mail.FailFor = _email;
        await patient.BookAsync(doctor.Id, (await patient.SlotsAsync(doctor.Id))[0]);

        for (var attempt = 0; attempt < EmailJobs.MaxAttempts + 2; attempt++)
        {
            await SendAsync();
            await api.WithDbAsync(db => db.Emails.Where(e => e.To == _email)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, DateTime.UtcNow.AddMinutes(-1))));
        }
        var admin = await api.AdminAsync();
        var email = (await admin.GetAsync<List<EmailDto>>("/api/admin/emails")).Single(e => e.To == _email);
        Assert.Equal((EmailJobs.MaxAttempts, true, "Mail server is down."), (email.Attempts, email.GaveUp, email.LastError));

        api.Mail.FailFor = null;
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/admin/emails/{email.Id}/retry", null)).StatusCode);
        await SendAsync();
        Assert.Single(Received);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Smtp_sender_delivers_and_reports_a_refused_address(bool accept)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = ServeAsync(listener, accept);
        var sender = new SmtpEmailSender(Options.Create(new EmailOptions
        {
            Host = "127.0.0.1", Port = ((IPEndPoint)listener.LocalEndpoint).Port, UseTls = false, From = "clinic@example.test"
        }));

        var send = sender.SendAsync("patient@example.test", "Appointment confirmed", "See you soon", default);

        if (accept)
        {
            await send;
            Assert.Contains("See you soon", await server);
        }
        else await Assert.ThrowsAnyAsync<Exception>(() => send);
    }

    /// <summary>A tiny mail server that takes one message, or refuses its recipient.</summary>
    private static async Task<string> ServeAsync(TcpListener listener, bool accept)
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
        await using var writer = new StreamWriter(client.GetStream(), Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        var message = new StringBuilder();
        await writer.WriteLineAsync("220 test");
        while (await reader.ReadLineAsync() is { } line)
        {
            if (line.StartsWith("DATA"))
            {
                await writer.WriteLineAsync("354 go");
                while (await reader.ReadLineAsync() is { } text && text != ".") message.AppendLine(text);
            }
            await writer.WriteLineAsync(line.StartsWith("RCPT") && !accept ? "550 no such user" : line.StartsWith("QUIT") ? "221 bye" : "250 ok");
            if (line.StartsWith("QUIT")) break;
        }
        return message.ToString();
    }
}
