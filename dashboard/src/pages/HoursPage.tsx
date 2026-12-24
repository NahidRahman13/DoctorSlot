import { useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api';
import { useClinic } from '../clinic';
import { useCalendarChange } from '../queries';
import { dateLabel } from '../time';
import type { Schedule, Weekday } from '../types';
import { Button, Dialog, ErrorText, Field, formValues, QueryState, useToast } from '../ui';

const WEEK: Weekday[] = ['Saturday', 'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'];
const KEY = ['schedule'];

export function HoursPage() {
  // No background refresh: it must not replace what the doctor is typing.
  const query = useQuery({ queryKey: KEY, queryFn: () => api<Schedule>('desk/schedule') });
  if (!query.data) return <QueryState query={query} />;
  return (
    <div className="grid gap-10 xl:grid-cols-[minmax(0,1fr)_340px]">
      <WeeklyHours schedule={query.data} />
      <DaysOff schedule={query.data} />
    </div>
  );
}

interface Row { key: number; day: Weekday; start: string; end: string }

function WeeklyHours({ schedule }: { schedule: Schedule }) {
  const toast = useToast();
  const client = useQueryClient();
  const nextKey = useRef(schedule.hours.length);
  const [rows, setRows] = useState<Row[]>(() =>
    schedule.hours.map((h, key) => ({ key, day: h.day, start: h.start.slice(0, 5), end: h.end.slice(0, 5) })));
  const [slotMinutes, setSlotMinutes] = useState(String(schedule.slotMinutes));

  const save = useMutation({
    mutationFn: () => api<Schedule>('desk/schedule', 'PUT', {
      slotMinutes: Number(slotMinutes),
      hours: rows.map((r) => ({ day: r.day, start: `${r.start}:00`, end: `${r.end}:00` })),
    }),
    onSuccess: (saved) => { client.setQueryData(KEY, saved); toast('Hours saved'); },
  });
  const edit = (key: number, values: Partial<Row>) => setRows((all) => all.map((r) => (r.key === key ? { ...r, ...values } : r)));

  return (
    <form onSubmit={(event) => { event.preventDefault(); save.mutate(); }}>
      <h1>Weekly hours</h1>
      <p className="text-muted">Changes apply to new bookings. Booked appointments stay as they are.</p>
      <div className="my-5">
        {WEEK.map((day) => (
          <fieldset key={day} className="grid grid-cols-[1fr_auto] items-start gap-x-4 gap-y-2 border-b border-line py-3 sm:grid-cols-[110px_1fr_auto]">
            <legend className="sr-only">{day}</legend>
            <b className="leading-10" aria-hidden>{day}</b>
            <div className="grid gap-2 max-sm:order-last max-sm:col-span-2">
              {rows.filter((r) => r.day === day).map((r) => (
                <div key={r.key} className="flex items-center gap-2">
                  <input type="time" required aria-label={`${day} from`} className="w-32!" value={r.start} onChange={(e) => edit(r.key, { start: e.target.value })} />
                  to
                  <input type="time" required aria-label={`${day} to`} className="w-32!" value={r.end} onChange={(e) => edit(r.key, { end: e.target.value })} />
                  <Button kind="link" onClick={() => setRows((all) => all.filter((x) => x.key !== r.key))}>Remove</Button>
                </div>
              ))}
            </div>
            <Button kind="link" onClick={() => setRows((all) => [...all, { key: nextKey.current++, day, start: '', end: '' }])}>Add hours</Button>
          </fieldset>
        ))}
      </div>
      <div className="grid justify-items-start gap-4">
        <Field label="Minutes per patient">
          <input type="number" min={5} max={120} required value={slotMinutes} onChange={(e) => setSlotMinutes(e.target.value)} />
        </Field>
        <ErrorText error={save.error} />
        <Button type="submit" kind="primary" disabled={save.isPending}>Save hours</Button>
      </div>
    </form>
  );
}

function DaysOff({ schedule }: { schedule: Schedule }) {
  const toast = useToast();
  const client = useQueryClient();
  const [adding, setAdding] = useState(false);
  const remove = useCalendarChange(async (id: number) =>
    client.setQueryData(KEY, await api<Schedule>(`desk/days-off/${id}`, 'DELETE')));
  return (
    <section>
      <h2>Days off</h2>
      {schedule.daysOff.length === 0 && <p className="my-3 text-muted">No days off planned.</p>}
      <ul className="my-3">
        {schedule.daysOff.map((d) => (
          <li key={d.id} className="flex items-center justify-between gap-3 border-b border-line py-2">
            <span><b>{dateLabel(d.date)}</b>{d.reason && <><br /><span className="text-muted">{d.reason}</span></>}</span>
            <Button kind="link" disabled={remove.isPending} aria-label={`Remove ${dateLabel(d.date)}`}
              onClick={() => remove.mutate(d.id, { onError: (error) => toast(error.message, true) })}>Remove</Button>
          </li>
        ))}
      </ul>
      <Button onClick={() => setAdding(true)}>Add a day off</Button>
      {adding && <DayOffDialog onClose={() => setAdding(false)} />}
    </section>
  );
}

function DayOffDialog({ onClose }: { onClose: () => void }) {
  const { clock } = useClinic();
  const toast = useToast();
  const client = useQueryClient();
  const add = useCalendarChange(async (v: Record<string, string | undefined>) =>
    client.setQueryData(KEY, await api<Schedule>('desk/days-off', 'POST', {
      date: v.date, reason: v.reason, cancelBooked: v.cancelBooked === 'on',
    })));
  return (
    <Dialog title="Add a day off" onClose={onClose}>
      <form className="grid gap-4" onSubmit={(event) => add.mutate(formValues(event), { onSuccess: () => { toast('Day off added'); onClose(); } })}>
        <Field label="Date"><input type="date" name="date" required min={clock.today()} /></Field>
        <Field label="Reason (optional, patients see this)"><input name="reason" maxLength={200} /></Field>
        <label className="flex items-center gap-2"><input type="checkbox" name="cancelBooked" className="size-4.5 accent-accent" /> Cancel appointments already booked on this day</label>
        <ErrorText error={add.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>Close</Button>
          <Button type="submit" kind="primary" disabled={add.isPending}>Add day off</Button>
        </div>
      </form>
    </Dialog>
  );
}
