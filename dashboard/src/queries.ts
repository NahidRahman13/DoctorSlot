import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from './api';
import { useSession } from './session';
import type { AdminDoctor, Appointment, DaySlots } from './types';

/** Other people book at the same time, so open pages look for changes every half minute. */
const LIVE = { refetchInterval: 30_000 };

/** The signed-in doctor's appointments, or for an admin everyone's or one doctor's. */
export function useAppointments(from: string, days: number, doctorId?: number) {
  const role = useSession()?.user.role;
  const path = role === 'Admin'
    ? `admin/appointments?date=${from}&days=${days}${doctorId ? `&doctorId=${doctorId}` : ''}`
    : `desk/day?date=${from}&days=${days}`;
  return useQuery({ queryKey: ['appointments', path], queryFn: () => api<Appointment[]>(path), ...LIVE });
}

export const useAppointment = (id: number | null) => useQuery({
  queryKey: ['appointments', 'one', id],
  queryFn: () => api<Appointment>(`appointments/${id}`),
  enabled: id !== null,
});

export const useFreeSlots = (doctorId: number | undefined, from: string, enabled: boolean) => useQuery({
  queryKey: ['slots', doctorId, from],
  queryFn: () => api<DaySlots[]>(`doctors/${doctorId}/slots?from=${from}&days=7`),
  enabled: enabled && doctorId !== undefined,
  ...LIVE,
});

export const useDoctors = (enabled = true) => useQuery({
  queryKey: ['doctors'], queryFn: () => api<AdminDoctor[]>('admin/doctors'), enabled,
});

/**
 * A change to the calendar. Appointments and free times are loaded again whether it worked or not:
 * a refusal usually means that somebody else was faster, so the screen is out of date.
 */
export function useCalendarChange<T>(change: (input: T) => Promise<unknown>) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: change,
    onSettled: () => Promise.all([
      client.invalidateQueries({ queryKey: ['appointments'] }),
      client.invalidateQueries({ queryKey: ['slots'] }),
      client.invalidateQueries({ queryKey: ['history'] }),
    ]),
  });
}
