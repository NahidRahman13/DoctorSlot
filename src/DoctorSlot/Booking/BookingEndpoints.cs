using System.Security.Claims;
using DoctorSlot.Auth;

namespace DoctorSlot.Booking;

public static class BookingEndpoints
{
    public static void MapBooking(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/appointments").WithTags("Appointments");
        var patients = group.MapGroup("").RequireAuthorization(Policies.Patient);

        patients.MapGet("", (bool? past, ClaimsPrincipal user, AppointmentService service, CancellationToken ct) =>
            service.ListForPatientAsync(user.GetId(), past != true, ct));

        patients.MapPost("", async (BookRequest request, ClaimsPrincipal user, AppointmentService service, CancellationToken ct) =>
        {
            var appointment = await service.BookAsync(user.GetId(), request, ct);
            return TypedResults.Created($"/api/appointments/{appointment.Id}", appointment);
        });

        // Patients, the doctor concerned and admins. The service decides whose appointment it is.
        group.MapGet("/{id:int}", (int id, ClaimsPrincipal user, AppointmentService service, CancellationToken ct) =>
            service.GetAsync(user.GetId(), user.GetRole(), id, ct));

        group.MapPost("/{id:int}/move", (int id, MoveRequest request, ClaimsPrincipal user, AppointmentService service, CancellationToken ct) =>
            service.MoveAsync(user.GetId(), user.GetRole(), id, request, ct));

        group.MapPost("/{id:int}/cancel", (int id, CancelRequest request, ClaimsPrincipal user, AppointmentService service, CancellationToken ct) =>
            service.CancelAsync(user.GetId(), user.GetRole(), id, request, ct));
    }
}
