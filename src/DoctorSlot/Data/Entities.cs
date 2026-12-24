namespace DoctorSlot.Data;

public enum UserRole { Patient, Doctor, Admin }

public class User
{
    public int Id { get; set; }
    public required string FullName { get; set; }
    public required string Email { get; set; }
    public string Phone { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Doctor
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public User User { get; set; } = null!;
    public required string Specialty { get; set; }
    public required string Qualifications { get; set; }
    public string About { get; set; } = "";
    public decimal Fee { get; set; }
    public int SlotMinutes { get; set; } = 20;
    /// <summary>False hides the doctor and stops new bookings. Existing appointments stay.</summary>
    public bool IsAccepting { get; set; } = true;
    public List<WorkingHours> Hours { get; set; } = [];
    public List<DayOff> DaysOff { get; set; } = [];
}

/// <summary>One session on a weekday, in clinic time. A doctor may have several a day.</summary>
public class WorkingHours
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

public class DayOff
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "";
}

public enum AppointmentStatus { Booked, Completed, NoShow, Cancelled }

public class Appointment
{
    public int Id { get; set; }
    public int DoctorId { get; set; }
    public Doctor Doctor { get; set; } = null!;
    public int PatientId { get; set; }
    public User Patient { get; set; } = null!;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public AppointmentStatus Status { get; set; }
    /// <summary>What the patient wants to see the doctor about.</summary>
    public string Reason { get; set; } = "";
    /// <summary>The fee at the time of booking.</summary>
    public decimal Fee { get; set; }
    public string CancelReason { get; set; } = "";
    /// <summary>Shown to the patient.</summary>
    public string Prescription { get; set; } = "";
    /// <summary>Never shown to the patient.</summary>
    public string PrivateNotes { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    /// <summary>When the reminder is due. Null once it is queued, or when the booking was made too late for one.</summary>
    public DateTime? RemindAt { get; set; }
}

/// <summary>
/// An email waiting to be sent. It is saved in the same transaction as the change it reports, so a booking
/// never exists without its email, and a mail server that is down never makes a booking fail.
/// </summary>
public class QueuedEmail
{
    public int Id { get; set; }
    public required string To { get; set; }
    public required string Subject { get; set; }
    public required string Body { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public int Attempts { get; set; }
    public DateTime? SentAt { get; set; }
    public string LastError { get; set; } = "";
}
