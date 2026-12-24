using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using DoctorSlot.Admin;
using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Common;
using DoctorSlot.Data;
using DoctorSlot.Doctors;
using DoctorSlot.Emails;
using Hangfire;
using Hangfire.InMemory;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);
var (services, configuration) = (builder.Services, builder.Configuration);

services.AddDbContext<AppDbContext>(o => o.UseSqlite(configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("ConnectionStrings:Default is not configured.")));
services.AddJwtAuthentication(configuration);
services.Configure<ClinicOptions>(configuration.GetSection(ClinicOptions.Section));
services.AddSingleton(TimeProvider.System);
services.AddSingleton<ClinicClock>();
services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
services.AddScoped<AccountService>();
services.AddScoped<CalendarService>();
services.AddScoped<AppointmentService>();
services.AddScoped<DoctorDesk>();
services.AddScoped<EmailQueue>();
services.AddScoped<EmailJobs>();
services.AddScoped<DatabaseSeeder>();

services.Configure<EmailOptions>(configuration.GetSection(EmailOptions.Section));
var email = configuration.GetSection(EmailOptions.Section).Get<EmailOptions>() ?? new EmailOptions();
switch (email.Provider)
{
    case "Folder":
        services.AddSingleton<IEmailSender, FolderEmailSender>();
        break;
    case "Smtp" when email.Host.Length > 0 && email.From.Length > 0:
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        break;
    default:
        throw new InvalidOperationException("Set Email:Host and Email:From, or set Email:Provider to Folder to write emails to files.");
}

// Memory is enough here: Hangfire only keeps the timetable. The work itself is stored in our database.
var runJobs = configuration.GetValue("Jobs:Enabled", true);
if (runJobs)
{
    services.AddHangfire(o => o.UseSimpleAssemblyNameTypeSerializer().UseRecommendedSerializerSettings().UseInMemoryStorage());
    services.AddHangfireServer(o => o.WorkerCount = 2);
}

services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
services.AddValidation();
services.AddProblemDetails();
services.AddExceptionHandler<ApiExceptionHandler>();
services.AddHealthChecks().AddDbContextCheck<AppDbContext>();

// Slows down password guessing and mass registration.
var authLimit = configuration.GetValue("RateLimit:AuthPerMinute", 10);
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authLimit, Window = TimeSpan.FromMinutes(1) }));
});

services.AddEndpointsApiExplorer();
services.AddSwaggerGen(o =>
{
    o.SwaggerDoc("v1", new OpenApiInfo { Title = "DoctorSlot API", Version = "v1" });
    o.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the token returned by POST /api/auth/login."
    });
    o.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    if (!context.Request.Path.StartsWithSegments("/swagger") && !context.Request.Path.StartsWithSegments("/jobs"))
        headers.ContentSecurityPolicy =
            "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
    await next();
});

app.UseSwagger();
app.UseSwaggerUI(o => o.DocumentTitle = "DoctorSlot API");
if (runJobs && app.Environment.IsDevelopment()) app.UseHangfireDashboard("/jobs"); // Also limited to local requests.

app.UseDefaultFiles();
app.UseStaticFiles();

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapAuth();
app.MapDirectory();
app.MapBooking();
app.MapDoctorDesk();
app.MapAdmin();
app.MapHealthChecks("/health").AllowAnonymous();
// The React dashboard, when it has been built. Its own router handles addresses below /dashboard.
app.MapFallbackToFile("/dashboard/{*path:nonfile}", "dashboard/index.html").AllowAnonymous();

using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>().SeedAsync();

if (runJobs)
{
    var jobs = app.Services.GetRequiredService<IRecurringJobManager>();
    jobs.AddOrUpdate<EmailJobs>("queue-reminders", j => j.QueueRemindersAsync(CancellationToken.None), "*/5 * * * *");
    jobs.AddOrUpdate<EmailJobs>("send-emails", j => j.SendQueuedAsync(CancellationToken.None), Cron.Minutely());
}

app.Run();

public partial class Program;
