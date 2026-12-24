using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using DoctorSlot.Admin;
using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Data;
using DoctorSlot.Doctors;
using DoctorSlot.Emails;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DoctorSlot.Tests;

/// <summary>Runs the real API with its own temporary SQLite database, one per test class. Tests start the jobs themselves.</summary>
public class ApiFixture : WebApplicationFactory<Program>
{
    public const string Password = "Test@12345";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"doctorslot-test-{Guid.NewGuid():N}.db");

    public FakeEmailSender Mail { get; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", $"Data Source={_dbPath}");
        builder.UseSetting("Email:Provider", "Folder");
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Jwt:Key", "test-only-signing-key-that-is-long-enough");
        builder.UseSetting("Seed:DemoData", "true");
        builder.UseSetting("Seed:DemoPassword", Password);
        builder.UseSetting("RateLimit:AuthPerMinute", "1000");
        builder.ConfigureTestServices(s => s.AddSingleton<IEmailSender>(Mail));
    }

    public Task<HttpClient> AdminAsync() => SignInAsync("admin@doctorslot.test");

    public Task<HttpClient> SignInAsync(string email) =>
        AuthorizeAsync("/api/auth/login", new LoginRequest(email, Password));

    public Task<HttpClient> NewPatientAsync(string? email = null) =>
        AuthorizeAsync("/api/auth/register", new RegisterRequest("Test Patient", email ?? $"{Guid.NewGuid():N}@example.test", "01712345678", Password));

    /// <summary>A new doctor who works every day from 8:00 to 20:00 in half-hour slots.</summary>
    public async Task<TestDoctor> NewDoctorAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var created = await (await (await AdminAsync()).PostAsJsonAsync("/api/admin/doctors",
            new CreateDoctorRequest("Dr. Test", email, Password, "Medicine", "MBBS", null, 500))).ReadAsync<CreatedId>();
        var client = await SignInAsync(email);
        await client.SaveScheduleAsync(30, [.. Enum.GetValues<DayOfWeek>().Select(d => new HoursDto(d, new(8, 0), new(20, 0)))]);
        return new TestDoctor(created.Id, client);
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using var scope = Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public async Task RunJobAsync(Func<EmailJobs, Task> job)
    {
        using var scope = Services.CreateScope();
        await job(scope.ServiceProvider.GetRequiredService<EmailJobs>());
    }

    /// <summary>Tests cannot wait, so the appointment moves into the past instead.</summary>
    public Task MakeStartedAsync(int appointmentId) => WithDbAsync(db =>
    {
        var start = DateTime.UtcNow.AddMinutes(-10).AddTicks(Random.Shared.Next(1_000_000));
        return db.Appointments.Where(a => a.Id == appointmentId).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.StartsAt, start).SetProperty(a => a.EndsAt, start.AddMinutes(30)));
    });

    private async Task<HttpClient> AuthorizeAsync(string url, object body)
    {
        var client = CreateClient();
        var login = await (await client.PostAsJsonAsync(url, body)).ReadAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.Token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            File.Delete(_dbPath + suffix);
    }
}

public record CreatedId(int Id);
public record TestDoctor(int Id, HttpClient Client);
public record SentEmail(string To, string Subject, string Body);

public class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<SentEmail> Sent { get; } = [];
    public string? FailFor { get; set; }

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        await Task.Delay(5, ct); // Gives two jobs running at once a real chance to collide.
        if (to == FailFor) throw new IOException("Mail server is down.");
        Sent.Enqueue(new SentEmail(to, subject, body));
    }
}

public static class ClinicSteps
{
    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            Assert.Fail($"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(ApiFixture.Json))!;
    }

    public static async Task<T> GetAsync<T>(this HttpClient client, string url) =>
        await (await client.GetAsync(url)).ReadAsync<T>();

    /// <summary>Free times two days from now, clear of the change deadline and the reminder.</summary>
    public static async Task<List<DateTime>> SlotsAsync(this HttpClient client, int doctorId, int daysAhead = 2)
    {
        var from = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)).AddDays(daysAhead); // Dhaka is UTC+6
        return (await client.GetAsync<List<DaySlots>>($"/api/doctors/{doctorId}/slots?from={from:yyyy-MM-dd}&days=1")).Single().Slots;
    }

    public static Task<HttpResponseMessage> TryBookAsync(this HttpClient client, int doctorId, DateTime startsAt) =>
        client.PostAsJsonAsync("/api/appointments", new BookRequest(doctorId, startsAt, "Check-up"));

    public static async Task<AppointmentDto> BookAsync(this HttpClient client, int doctorId, DateTime startsAt) =>
        await (await client.TryBookAsync(doctorId, startsAt)).ReadAsync<AppointmentDto>();

    public static Task<HttpResponseMessage> CancelAsync(this HttpClient client, int id, string? reason = null) =>
        client.PostAsJsonAsync($"/api/appointments/{id}/cancel", new CancelRequest(reason));

    public static Task<HttpResponseMessage> MoveAsync(this HttpClient client, int id, DateTime startsAt) =>
        client.PostAsJsonAsync($"/api/appointments/{id}/move", new MoveRequest(startsAt));

    public static async Task<ScheduleDto> SaveScheduleAsync(this HttpClient doctor, int minutes, List<HoursDto> hours) =>
        await (await doctor.PutAsJsonAsync("/api/desk/schedule", new SaveScheduleRequest(minutes, hours), ApiFixture.Json)).ReadAsync<ScheduleDto>();
}
