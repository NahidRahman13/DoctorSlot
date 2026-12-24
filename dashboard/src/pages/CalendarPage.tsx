import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { api } from '../api';
import { useClinic } from '../clinic';
import { useAppointment, useAppointments, useCalendarChange, useDoctors, useFreeSlots } from '../queries';
import { useSession } from '../session';
import { addDays, dateLabel, isDate, weekStart } from '../time';
import type { Appointment } from '../types';
import { Button, Empty, ErrorText, Field, QueryState, useToast } from '../ui';
import { AppointmentDialog } from './AppointmentDialog';

const PIXELS_PER_MINUTE = 1.7; // A 15-minute appointment still has room for one line of text.

const BLOCK = {
  Booked: 'bg-accent-soft border-accent text-accent-dark',
  Completed: 'bg-good-soft border-good text-good',
  NoShow: 'bg-warn-soft border-warn text-warn',
  Cancelled: '',
};

/**
 * A week of one doctor. The week, the doctor and the appointment being moved are all in the address.
 * While moving, the free times appear as buttons. If somebody else takes one first, the server refuses,
 * the message is shown and the calendar loads again, still ready for another choice.
 */
export function CalendarPage() {
  const { clock } = useClinic();
  const toast = useToast();
  const isAdmin = useSession()?.user.role === 'Admin';
  const [params, setParams] = useSearchParams();
  const [openId, setOpenId] = useState<number | null>(null);

  const asked = params.get('from');
  const from = weekStart(isDate(asked) ? asked : clock.today());
  const moveId = Number(params.get('move')) || null;
  const moving = useAppointment(moveId);
  const doctors = useDoctors(isAdmin);
  const doctorId = moving.data?.doctorId ?? (Number(params.get('doctor')) || doctors.data?.[0]?.id);

  const appointments = useAppointments(from, 7, isAdmin ? doctorId : undefined);
  const slots = useFreeSlots(moving.data?.doctorId, from, moveId !== null);

  const change = (values: Record<string, string | null>) => setParams((old) => {
    const next = new URLSearchParams(old);
    for (const [key, value] of Object.entries(values)) if (value === null) next.delete(key); else next.set(key, value);
    return next;
  });

  const move = useCalendarChange((startsAt: string) => api(`appointments/${moveId}/move`, 'POST', { startsAt }));
  const moveTo = (slot: string) => move.mutate(slot, {
    onSuccess: () => { toast('Appointment moved. The patient gets an email.'); change({ move: null, doctor: String(doctorId) }); },
    onError: (error) => toast(error.message, true),
  });

  if (isAdmin && !doctors.data) return <QueryState query={doctors} />;
  if (isAdmin && doctorId === undefined) return <Empty>Add a doctor first.</Empty>;

  const shown = appointments.data?.filter((a) => a.status !== 'Cancelled');
  const open = shown?.find((a) => a.id === openId);
  const days = Array.from({ length: 7 }, (_, i) => addDays(from, i));

  return (
    <>
      <div className="mb-5 flex flex-wrap items-end justify-between gap-3">
        <h1>{dateLabel(from, { day: 'numeric', month: 'long' })} to {dateLabel(addDays(from, 6), { day: 'numeric', month: 'long' })}</h1>
        <div className="flex flex-wrap items-end gap-2">
          {isAdmin && (
            <Field label="Doctor">
              <select value={doctorId} disabled={moveId !== null} onChange={(e) => change({ doctor: e.target.value })}>
                {doctors.data?.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
              </select>
            </Field>
          )}
          <Button onClick={() => change({ from: addDays(from, -7) })}>Earlier</Button>
          <Button onClick={() => change({ from: null })}>This week</Button>
          <Button onClick={() => change({ from: addDays(from, 7) })}>Later</Button>
        </div>
      </div>

      {moveId !== null && (
        <div className="mb-4 flex flex-wrap items-center justify-between gap-3 rounded-lg bg-warn-soft px-4 py-3">
          <p className="font-semibold text-warn">
            {moving.error ? moving.error.message
              : moving.data ? `Choose a new time for ${moving.data.patientName}, now ${clock.dayAndTime(moving.data.startsAt)}.` : 'Loading…'}
          </p>
          <Button onClick={() => change({ move: null, doctor: doctorId === undefined ? null : String(doctorId) })}>Stop moving</Button>
        </div>
      )}
      <ErrorText error={slots.error} />

      {!shown ? <QueryState query={appointments} /> : (
        <Week days={days} appointments={shown} movingId={moveId}
          slots={moveId === null ? [] : slots.data?.flatMap((d) => d.slots) ?? []}
          busy={move.isPending} onOpen={setOpenId} onSlot={moveTo} />
      )}
      {open && moveId === null && <AppointmentDialog key={open.id} appointment={open} onClose={() => setOpenId(null)} />}
    </>
  );
}

interface WeekProps {
  days: string[];
  appointments: Appointment[];
  slots: string[];
  movingId: number | null;
  busy: boolean;
  onOpen: (id: number) => void;
  onSlot: (slot: string) => void;
}

function Week({ days, appointments, slots, movingId, busy, onOpen, onSlot }: WeekProps) {
  const { clock } = useClinic();
  const today = clock.today();
  const lengthOf = (a: Appointment) => (Date.parse(a.endsAt) - Date.parse(a.startsAt)) / 60_000;

  // Whole hours that hold everything, and at least 9:00 to 17:00.
  const starts = [...appointments.map((a) => clock.minutesOf(a.startsAt)), ...slots.map(clock.minutesOf)];
  const ends = [...appointments.map((a) => clock.minutesOf(a.startsAt) + lengthOf(a)), ...slots.map((s) => clock.minutesOf(s) + 30)];
  const firstHour = Math.floor(Math.min(9 * 60, ...starts) / 60);
  const lastHour = Math.min(24, Math.ceil(Math.max(17 * 60, ...ends) / 60));
  const hours = Array.from({ length: lastHour - firstHour }, (_, i) => firstHour + i);
  const top = (moment: string) => (clock.minutesOf(moment) - firstHour * 60) * PIXELS_PER_MINUTE;
  const hourHeight = 60 * PIXELS_PER_MINUTE;

  return (
    <div className="relative overflow-x-auto rounded-lg border border-line">
      <div className="grid min-w-[860px] grid-cols-[56px_repeat(7,minmax(0,1fr))]">
        <div className="border-b border-line bg-soft" />
        {days.map((date) => (
          <h2 key={date} className={`border-b border-l border-line py-2 text-center text-base ${date === today ? 'bg-accent text-white' : 'bg-soft'}`}>
            {dateLabel(date, { weekday: 'short', day: 'numeric' })}
          </h2>
        ))}

        <div>
          {hours.map((hour) => (
            <p key={hour} style={{ height: hourHeight }} className="pt-1 pr-2 text-right text-xs text-muted">
              {hour % 12 || 12} {hour < 12 ? 'am' : 'pm'}
            </p>
          ))}
        </div>
        {days.map((date) => (
          <div key={date} role="group" aria-label={dateLabel(date)} className="relative border-l border-line"
            style={{ background: `repeating-linear-gradient(to bottom, var(--color-line) 0 1px, transparent 1px ${hourHeight}px)` }}>
            {appointments.filter((a) => clock.dateOf(a.startsAt) === date).map((a) => (
              <button key={a.id} type="button" disabled={movingId !== null} onClick={() => onOpen(a.id)}
                aria-label={`${clock.time(a.startsAt)}, ${a.patientName}`}
                style={{ top: top(a.startsAt), height: lengthOf(a) * PIXELS_PER_MINUTE - 2 }}
                className={`absolute inset-x-1 overflow-hidden rounded border-l-4 px-1.5 text-left text-xs leading-snug ${BLOCK[a.status]} ${a.id === movingId ? 'ring-2 ring-sun' : ''} ${movingId !== null && a.id !== movingId ? 'opacity-50' : ''}`}>
                <b>{clock.time(a.startsAt)}</b> {a.patientName}
              </button>
            ))}
            {slots.filter((s) => clock.dateOf(s) === date).map((slot) => (
              <button key={slot} type="button" disabled={busy} onClick={() => onSlot(slot)} style={{ top: top(slot) }}
                aria-label={`Move to ${dateLabel(date)}, ${clock.time(slot)}`}
                className="absolute inset-x-1 h-6 rounded border border-dashed border-accent bg-white text-xs font-semibold text-accent hover:bg-accent hover:text-white disabled:opacity-50">
                {clock.time(slot)}
              </button>
            ))}
          </div>
        ))}
      </div>
    </div>
  );
}
