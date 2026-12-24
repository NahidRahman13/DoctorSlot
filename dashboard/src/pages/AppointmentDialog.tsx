import { useState } from 'react';
import { useNavigate } from 'react-router';
import { useQuery } from '@tanstack/react-query';
import { api } from '../api';
import { useClinic } from '../clinic';
import { useCalendarChange } from '../queries';
import { useSession } from '../session';
import { money } from '../time';
import type { Appointment } from '../types';
import { Button, Dialog, ErrorText, Field, formValues, QueryState, StatusTag, useToast } from '../ui';

/** Everything that can be done with one appointment, depending on the role, the status and the time. */
export function AppointmentDialog({ appointment: a, onClose }: { appointment: Appointment; onClose: () => void }) {
  const { clock } = useClinic();
  const navigate = useNavigate();
  const toast = useToast();
  const isDoctor = useSession()?.user.role === 'Doctor';
  const [cancelling, setCancelling] = useState(false);
  const started = Date.parse(a.startsAt) <= Date.now();
  const booked = a.status === 'Booked';

  const noShow = useCalendarChange(() => api(`desk/appointments/${a.id}/no-show`, 'POST'));

  return (
    <Dialog title={a.patientName} onClose={onClose}>
      <div className="grid gap-1">
        <p className="font-semibold">{clock.longDay(a.startsAt)}, {clock.time(a.startsAt)} to {clock.time(a.endsAt)}</p>
        <p className="text-muted">{a.doctorName} · {money(a.fee)} · {a.patientPhone}</p>
        {a.reason && <p>{a.reason}</p>}
        {a.cancelReason && <p>Cancelled because: {a.cancelReason}</p>}
        <p className="mt-1"><StatusTag status={a.status} /></p>
      </div>

      {cancelling ? <CancelForm appointment={a} onBack={() => setCancelling(false)} onDone={onClose} /> : (
        <>
          {isDoctor && started && a.status !== 'Cancelled' && <VisitForm appointment={a} onDone={onClose} />}
          {isDoctor && a.status !== 'Cancelled' && <History appointment={a} />}
          <ErrorText error={noShow.error} />
          <div className="flex flex-wrap justify-end gap-2">
            <Button onClick={onClose}>Close</Button>
            {booked && isDoctor && started && (
              <Button disabled={noShow.isPending} onClick={() => noShow.mutate(undefined, { onSuccess: () => { toast('Marked as did not come'); onClose(); } })}>
                Did not come
              </Button>
            )}
            {booked && <Button kind="danger" onClick={() => setCancelling(true)}>Cancel appointment</Button>}
            {booked && !started && (
              <Button kind="primary" onClick={() => { onClose(); void navigate(`/calendar?from=${clock.dateOf(a.startsAt)}&move=${a.id}`); }}>Move</Button>
            )}
          </div>
        </>
      )}
    </Dialog>
  );
}

function CancelForm({ appointment, onBack, onDone }: { appointment: Appointment; onBack: () => void; onDone: () => void }) {
  const toast = useToast();
  const cancel = useCalendarChange((body: object) => api(`appointments/${appointment.id}/cancel`, 'POST', body));
  return (
    <form className="grid gap-4" onSubmit={(event) => cancel.mutate(formValues(event), { onSuccess: () => { toast('Appointment cancelled'); onDone(); } })}>
      <Field label="Reason for cancelling (the patient gets it by email)"><input name="reason" maxLength={300} autoFocus /></Field>
      <ErrorText error={cancel.error} />
      <div className="flex flex-wrap justify-end gap-2">
        <Button onClick={onBack}>Keep appointment</Button>
        <Button type="submit" kind="primary" disabled={cancel.isPending}>Cancel appointment</Button>
      </div>
    </form>
  );
}

function VisitForm({ appointment, onDone }: { appointment: Appointment; onDone: () => void }) {
  const toast = useToast();
  const save = useCalendarChange((body: object) => api(`desk/appointments/${appointment.id}/complete`, 'POST', body));
  return (
    <form className="grid gap-4" onSubmit={(event) => save.mutate(formValues(event), { onSuccess: () => { toast('Visit saved'); onDone(); } })}>
      <Field label="Prescription and advice (the patient sees this)">
        <textarea name="prescription" rows={4} maxLength={4000} defaultValue={appointment.prescription} />
      </Field>
      <Field label="Private notes (doctors only)">
        <textarea name="privateNotes" rows={2} maxLength={4000} defaultValue={appointment.privateNotes ?? ''} />
      </Field>
      <ErrorText error={save.error} />
      <div><Button type="submit" kind="primary" disabled={save.isPending}>Save visit</Button></div>
    </form>
  );
}

function History({ appointment }: { appointment: Appointment }) {
  const { clock } = useClinic();
  const query = useQuery({
    queryKey: ['history', appointment.patientId],
    queryFn: () => api<Appointment[]>(`desk/patients/${appointment.patientId}/history`),
  });
  const visits = query.data?.filter((v) => v.id !== appointment.id);
  return (
    <section className="grid gap-2">
      <h3 className="font-semibold">Earlier visits</h3>
      {!visits ? <QueryState query={query} /> : visits.length === 0 ? <p className="text-muted">None.</p> : visits.map((v) => (
        <article key={v.id} className="rounded-lg bg-soft px-4 py-3">
          <p><b>{clock.longDay(v.startsAt)}</b>, {v.doctorName}</p>
          {v.reason && <p>{v.reason}</p>}
          {v.prescription && <p className="mt-1 whitespace-pre-line">{v.prescription}</p>}
          {v.privateNotes && <p className="mt-1 whitespace-pre-line text-muted">Notes: {v.privateNotes}</p>}
        </article>
      ))}
    </section>
  );
}
