// Shapes of the .NET API's answers. Moments are UTC texts ("2026-12-26T03:00:00Z"), calendar days are "yyyy-MM-dd".

export type Role = 'Patient' | 'Doctor' | 'Admin';
export type Weekday = 'Saturday' | 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday';
export type AppointmentStatus = 'Booked' | 'Completed' | 'NoShow' | 'Cancelled';

export interface Session {
  token: string;
  expiresAt: string;
  user: { id: number; fullName: string; email: string; role: Role };
}

export interface Clinic {
  name: string;
  timeZone: string;
}

export interface Appointment {
  id: number;
  doctorId: number;
  doctorName: string;
  specialty: string;
  patientId: number;
  patientName: string;
  patientPhone: string;
  startsAt: string;
  endsAt: string;
  status: AppointmentStatus;
  reason: string;
  fee: number;
  cancelReason: string;
  prescription: string;
  /** Null for everyone but doctors. */
  privateNotes: string | null;
}

export interface DaySlots {
  date: string;
  slots: string[];
}

export interface Hours {
  day: Weekday;
  start: string;
  end: string;
}

export interface Schedule {
  slotMinutes: number;
  hours: Hours[];
  daysOff: { id: number; date: string; reason: string }[];
}

export interface AdminDoctor {
  id: number;
  name: string;
  email: string;
  specialty: string;
  qualifications: string;
  about: string;
  fee: number;
  isAccepting: boolean;
  upcoming: number;
}

export interface QueuedEmail {
  id: number;
  to: string;
  subject: string;
  createdAt: string;
  sentAt: string | null;
  attempts: number;
  lastError: string;
  gaveUp: boolean;
}
