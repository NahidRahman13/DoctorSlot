using System.Net;
using System.Net.Http.Json;
using DoctorSlot.Admin;
using DoctorSlot.Auth;
using DoctorSlot.Booking;
using DoctorSlot.Data;
using DoctorSlot.Doctors;
using Microsoft.AspNetCore.Hosting;

namespace DoctorSlot.Tests;

public class DeskAndAccessTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private static Task<HttpResponseMessage> CompleteAsync(HttpClient client, int id) =>
        client.PostAsJsonAsync($"/api/desk/appointments/{id}/complete", new CompleteRequest("Take rest", "Private remark"));

    [Fact]
    public async Task Visit_can_be_completed_once_it_has_started_and_private_notes_stay_private()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var appointment = await patient.BookAsync(doctor.Id, (await patient.SlotsAsync(doctor.Id))[0]);
        Assert.Equal(HttpStatusCode.BadRequest, (await CompleteAsync(doctor.Client, appointment.Id)).StatusCode);
        await api.MakeStartedAsync(appointment.Id);

        var done = await (await CompleteAsync(doctor.Client, appointment.Id)).ReadAsync<AppointmentDto>();

        Assert.Equal((AppointmentStatus.Completed, "Private remark"), (done.Status, done.PrivateNotes));
        var seenByPatient = await patient.GetAsync($"/api/appointments/{appointment.Id}");
        var text = await seenByPatient.Content.ReadAsStringAsync();
        Assert.Contains("Take rest", text);
        Assert.DoesNotContain("Private remark", text);
        Assert.Equal(HttpStatusCode.BadRequest, (await doctor.Client.PostAsync($"/api/desk/appointments/{appointment.Id}/no-show", null)).StatusCode);
    }

    [Fact]
    public async Task History_is_open_only_to_doctors_who_see_the_patient()
    {
        var (first, second, stranger) = (await api.NewDoctorAsync(), await api.NewDoctorAsync(), await api.NewDoctorAsync());
        var patient = await api.NewPatientAsync();
        var visit = await patient.BookAsync(first.Id, (await patient.SlotsAsync(first.Id))[0]);
        await api.MakeStartedAsync(visit.Id);
        await (await CompleteAsync(first.Client, visit.Id)).ReadAsync<AppointmentDto>();
        await patient.BookAsync(second.Id, (await patient.SlotsAsync(second.Id))[5]);

        Assert.Single(await second.Client.GetAsync<List<AppointmentDto>>($"/api/desk/patients/{visit.PatientId}/history"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/api/desk/patients/{visit.PatientId}/history")).StatusCode);
    }

    [Fact]
    public async Task Day_off_needs_consent_to_cancel_patients_and_then_tells_them()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var slot = (await patient.SlotsAsync(doctor.Id))[0];
        var appointment = await patient.BookAsync(doctor.Id, slot);
        var date = DateOnly.FromDateTime(slot.AddHours(6));
        Task<HttpResponseMessage> TakeOff(bool cancel) =>
            doctor.Client.PostAsJsonAsync("/api/desk/days-off", new AddDayOffRequest(date, "Conference", cancel));

        Assert.Equal(HttpStatusCode.Conflict, (await TakeOff(false)).StatusCode);
        var schedule = await (await TakeOff(true)).ReadAsync<ScheduleDto>();

        var cancelled = await patient.GetAsync<AppointmentDto>($"/api/appointments/{appointment.Id}");
        Assert.Equal((AppointmentStatus.Cancelled, "Conference"), (cancelled.Status, cancelled.CancelReason));
        Assert.Empty(await patient.SlotsAsync(doctor.Id));
        await doctor.Client.DeleteAsync($"/api/desk/days-off/{schedule.DaysOff.Single().Id}");
        Assert.Contains(slot, await patient.SlotsAsync(doctor.Id));
    }

    [Fact]
    public async Task Broken_schedules_are_refused()
    {
        var doctor = (await api.NewDoctorAsync()).Client;
        async Task<HttpStatusCode> Save(int minutes, params HoursDto[] hours) =>
            (await doctor.PutAsJsonAsync("/api/desk/schedule", new SaveScheduleRequest(minutes, [.. hours]), ApiFixture.Json)).StatusCode;

        Assert.Equal(HttpStatusCode.BadRequest, await Save(30, new HoursDto(DayOfWeek.Monday, new(12, 0), new(9, 0))));
        Assert.Equal(HttpStatusCode.BadRequest, await Save(30,
            new HoursDto(DayOfWeek.Monday, new(9, 0), new(12, 0)), new HoursDto(DayOfWeek.Monday, new(11, 0), new(13, 0))));
        Assert.Equal(HttpStatusCode.BadRequest, await Save(0)); // Would never end without validation.
    }

    [Fact]
    public async Task Clinic_can_move_an_appointment_and_sees_it_in_the_week()
    {
        var (doctor, otherDoctor) = (await api.NewDoctorAsync(), await api.NewDoctorAsync());
        var (patient, admin) = (await api.NewPatientAsync(), await api.AdminAsync());
        var slots = await patient.SlotsAsync(doctor.Id);
        var id = (await patient.BookAsync(doctor.Id, slots[0])).Id;

        Assert.Equal(HttpStatusCode.NotFound, (await otherDoctor.Client.MoveAsync(id, slots[1])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await doctor.Client.MoveAsync(id, slots[1])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.MoveAsync(id, slots[2])).StatusCode);

        Assert.Equal(slots[2], (await doctor.Client.GetAsync<List<AppointmentDto>>("/api/desk/day?days=7")).Single().StartsAt);
        Assert.Empty(await doctor.Client.GetAsync<List<AppointmentDto>>("/api/desk/day"));
        Assert.Single(await admin.GetAsync<List<AppointmentDto>>($"/api/admin/appointments?days=7&doctorId={doctor.Id}"));
        await api.MakeStartedAsync(id);
        Assert.Equal(HttpStatusCode.BadRequest, (await doctor.Client.MoveAsync(id, slots[3])).StatusCode);
    }

    [Fact]
    public async Task Strangers_cannot_reach_an_appointment()
    {
        var (doctor, otherDoctor) = (await api.NewDoctorAsync(), await api.NewDoctorAsync());
        var (patient, stranger) = (await api.NewPatientAsync(), await api.NewPatientAsync());
        var slots = await patient.SlotsAsync(doctor.Id);
        var id = (await patient.BookAsync(doctor.Id, slots[0])).Id;

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/appointments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.CancelAsync(id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.MoveAsync(id, slots[1])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherDoctor.Client.GetAsync($"/api/appointments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await CompleteAsync(otherDoctor.Client, id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await doctor.Client.GetAsync($"/api/appointments/{id}")).StatusCode);
    }

    [Fact]
    public async Task Roles_and_sign_in_are_enforced()
    {
        var patient = await api.NewPatientAsync();
        var doctor = (await api.NewDoctorAsync()).Client;
        var anyone = api.CreateClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await patient.GetAsync("/api/desk/day")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await patient.GetAsync("/api/admin/emails")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.GetAsync("/api/admin/doctors")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await doctor.GetAsync("/api/appointments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anyone.GetAsync("/api/appointments")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync("/api/doctors")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anyone.GetAsync("/swagger/v1/swagger.json")).StatusCode);
    }

    [Fact]
    public async Task Registration_validates_input_and_ignores_a_role()
    {
        var anyone = api.CreateClient();
        var bad = await anyone.PostAsJsonAsync("/api/auth/register", new RegisterRequest("X", "no-email", "123", "short"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("Bangladeshi mobile number", await bad.Content.ReadAsStringAsync());

        var login = await (await anyone.PostAsJsonAsync("/api/auth/register", new
        {
            fullName = "Sneaky", email = "sneaky@example.test", phone = "01712345678", password = ApiFixture.Password, role = "Admin"
        })).ReadAsync<LoginResponse>();
        Assert.Equal(UserRole.Patient, login.User.Role);
    }

    [Fact]
    public async Task Doctor_who_stops_accepting_disappears_but_keeps_appointments()
    {
        var doctor = await api.NewDoctorAsync();
        var (patient, admin) = (await api.NewPatientAsync(), await api.AdminAsync());
        var slots = await patient.SlotsAsync(doctor.Id);
        await patient.BookAsync(doctor.Id, slots[0]);

        await admin.PutAsJsonAsync($"/api/admin/doctors/{doctor.Id}", new UpdateDoctorRequest("Dr. Test", "Medicine", "MBBS", null, 500, false));

        Assert.DoesNotContain(await patient.GetAsync<List<DoctorDto>>("/api/doctors"), d => d.Id == doctor.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await patient.TryBookAsync(doctor.Id, slots[1])).StatusCode);
        Assert.Single(await patient.GetAsync<List<AppointmentDto>>("/api/appointments"));
    }

    [Fact]
    public void Missing_mail_settings_stop_the_app_at_start() =>
        Assert.Throws<InvalidOperationException>(() =>
            api.WithWebHostBuilder(b => b.UseSetting("Email:Provider", "Smtp")).CreateClient());
}
