using System.Net;
using DoctorSlot.Booking;
using DoctorSlot.Data;
using DoctorSlot.Doctors;
using Microsoft.EntityFrameworkCore;

namespace DoctorSlot.Tests;

public class BookingTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task Booked_slot_disappears_and_returns_after_cancelling()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var slot = (await patient.SlotsAsync(doctor.Id))[3];

        var appointment = await patient.BookAsync(doctor.Id, slot);
        Assert.Equal((slot, slot.AddMinutes(30), 500m), (appointment.StartsAt, appointment.EndsAt, appointment.Fee));
        Assert.DoesNotContain(slot, await patient.SlotsAsync(doctor.Id));

        Assert.Equal(HttpStatusCode.OK, (await patient.CancelAsync(appointment.Id)).StatusCode);
        Assert.Contains(slot, await patient.SlotsAsync(doctor.Id));
        await patient.BookAsync(doctor.Id, slot);
    }

    [Fact]
    public async Task Only_one_of_many_patients_gets_the_same_slot()
    {
        var doctor = await api.NewDoctorAsync();
        var patients = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => api.NewPatientAsync()));
        var slot = (await patients[0].SlotsAsync(doctor.Id))[0];

        var responses = await Task.WhenAll(patients.Select(p => p.TryBookAsync(doctor.Id, slot)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Database_itself_refuses_a_second_live_appointment()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var first = await patient.BookAsync(doctor.Id, (await patient.SlotsAsync(doctor.Id))[0]);

        await api.WithDbAsync(async db =>
        {
            db.Appointments.Add(new Appointment
            {
                DoctorId = doctor.Id, PatientId = first.PatientId, StartsAt = first.StartsAt, EndsAt = first.EndsAt
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        });
    }

    [Fact]
    public async Task Times_outside_the_schedule_are_refused()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var slots = await patient.SlotsAsync(doctor.Id);

        Assert.All([slots[0].AddMinutes(10), slots[0].AddHours(-3), slots[0].AddDays(-9), slots[0].AddDays(60)], time =>
            Assert.Equal(HttpStatusCode.Conflict, patient.TryBookAsync(doctor.Id, time).Result.StatusCode));
    }

    [Fact]
    public async Task Patient_cannot_be_in_two_places_at_once()
    {
        var (one, two) = (await api.NewDoctorAsync(), await api.NewDoctorAsync());
        var patient = await api.NewPatientAsync();
        var slot = (await patient.SlotsAsync(one.Id))[0];
        await patient.BookAsync(one.Id, slot);

        Assert.Equal(HttpStatusCode.BadRequest, (await patient.TryBookAsync(two.Id, slot)).StatusCode);
    }

    [Fact]
    public async Task Sixth_upcoming_appointment_is_refused()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var slots = await patient.SlotsAsync(doctor.Id);
        foreach (var slot in slots.Take(5)) await patient.BookAsync(doctor.Id, slot);

        Assert.Equal(HttpStatusCode.BadRequest, (await patient.TryBookAsync(doctor.Id, slots[6])).StatusCode);
    }

    [Fact]
    public async Task Moving_frees_the_old_time_and_takes_the_new_one()
    {
        var doctor = await api.NewDoctorAsync();
        var (patient, other) = (await api.NewPatientAsync(), await api.NewPatientAsync());
        var slots = await patient.SlotsAsync(doctor.Id);
        var appointment = await patient.BookAsync(doctor.Id, slots[0]);
        await other.BookAsync(doctor.Id, slots[1]);

        Assert.Equal(HttpStatusCode.Conflict, (await patient.MoveAsync(appointment.Id, slots[1])).StatusCode);
        var moved = await (await patient.MoveAsync(appointment.Id, slots[2])).ReadAsync<AppointmentDto>();

        Assert.Equal((appointment.Id, slots[2]), (moved.Id, moved.StartsAt));
        var free = await patient.SlotsAsync(doctor.Id);
        Assert.Contains(slots[0], free);
        Assert.DoesNotContain(slots[2], free);
    }

    [Fact]
    public async Task Moving_works_after_the_slot_length_changed()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var slot = (await patient.SlotsAsync(doctor.Id))[0]; // 8:00 to 8:30
        var appointment = await patient.BookAsync(doctor.Id, slot);
        var schedule = await doctor.Client.GetAsync<ScheduleDto>("/api/desk/schedule");
        await doctor.Client.SaveScheduleAsync(20, schedule.Hours);

        // 8:20 overlaps the appointment's own old time, which must not stand in its way.
        var moved = await (await patient.MoveAsync(appointment.Id, slot.AddMinutes(20))).ReadAsync<AppointmentDto>();
        Assert.Equal(slot.AddMinutes(40), moved.EndsAt);
    }

    [Fact]
    public async Task Late_changes_are_for_the_clinic_only()
    {
        var doctor = await api.NewDoctorAsync();
        var patient = await api.NewPatientAsync();
        var appointment = await patient.BookAsync(doctor.Id, (await patient.SlotsAsync(doctor.Id))[0]);
        var soon = DateTime.UtcNow.AddMinutes(90);
        await api.WithDbAsync(db => db.Appointments.Where(a => a.Id == appointment.Id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.StartsAt, soon).SetProperty(a => a.EndsAt, soon.AddMinutes(30))));

        Assert.False((await patient.GetAsync<AppointmentDto>($"/api/appointments/{appointment.Id}")).CanChange);
        Assert.Equal(HttpStatusCode.BadRequest, (await patient.CancelAsync(appointment.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await doctor.Client.CancelAsync(appointment.Id, "Emergency")).StatusCode);
    }
}
