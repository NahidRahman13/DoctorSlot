import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { useClinic } from '../clinic';
import { useAppointments } from '../queries';
import { useSession } from '../session';
import { addDays, dateLabel, isDate } from '../time';
import { Button, Empty, QueryState, StatusTag } from '../ui';
import { AppointmentDialog } from './AppointmentDialog';

/** One day as a list. The date is in the address, so a page can be reloaded or shared. */
export function DayPage() {
  const { clock } = useClinic();
  const isAdmin = useSession()?.user.role === 'Admin';
  const [params, setParams] = useSearchParams();
  const [openId, setOpenId] = useState<number | null>(null);
  const today = clock.today();
  const asked = params.get('date');
  const date = isDate(asked) ? asked : today;
  const query = useAppointments(date, 1);
  const open = query.data?.find((a) => a.id === openId);
  const go = (value: string) => setParams(value === today ? {} : { date: value });
  const now = Date.now();

  return (
    <>
      <div className="mb-5 flex flex-wrap items-end justify-between gap-3">
        <h1>{date === today ? 'Today' : dateLabel(date)}</h1>
        <div className="flex flex-wrap gap-2">
          <Button onClick={() => go(addDays(date, -1))}>Previous day</Button>
          <input type="date" aria-label="Date" className="w-40!" value={date} onChange={(e) => e.target.value && go(e.target.value)} />
          <Button onClick={() => go(addDays(date, 1))}>Next day</Button>
        </div>
      </div>
      {!query.data ? <QueryState query={query} /> : (
        <div className="relative overflow-x-auto rounded-lg border border-line">
          {query.data.length === 0 ? <Empty>No appointments on this day.</Empty> : (
            <table className="w-full">
              <thead><tr><th>Time</th>{isAdmin && <th>Doctor</th>}<th>Patient</th><th>Reason</th><th>Status</th><th><span className="sr-only">Actions</span></th></tr></thead>
              <tbody>
                {query.data.map((a) => {
                  const isNow = a.status === 'Booked' && Date.parse(a.startsAt) <= now && now < Date.parse(a.endsAt);
                  return (
                    <tr key={a.id} className={isNow ? 'bg-warn-soft' : ''}>
                      <td className="font-semibold whitespace-nowrap tabular-nums">{clock.time(a.startsAt)}</td>
                      {isAdmin && <td>{a.doctorName}</td>}
                      <td>{a.patientName}<br /><span className="text-sm text-muted">{a.patientPhone}</span></td>
                      <td className="text-muted">{a.reason || 'Not given'}</td>
                      <td><StatusTag status={a.status} /></td>
                      <td className="text-right"><Button onClick={() => setOpenId(a.id)}>Open</Button></td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          )}
        </div>
      )}
      {open && <AppointmentDialog key={open.id} appointment={open} onClose={() => setOpenId(null)} />}
    </>
  );
}
