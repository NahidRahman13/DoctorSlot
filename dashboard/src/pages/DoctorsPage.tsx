import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { api } from '../api';
import { useDoctors } from '../queries';
import { money } from '../time';
import type { AdminDoctor } from '../types';
import { Button, Dialog, Empty, ErrorText, Field, formValues, QueryState, Tag, useToast } from '../ui';

export function DoctorsPage() {
  const query = useDoctors();
  const [editing, setEditing] = useState<AdminDoctor | 'new' | null>(null);
  return (
    <>
      <div className="mb-5 flex flex-wrap items-end justify-between gap-3">
        <h1>Doctors</h1>
        <Button kind="primary" onClick={() => setEditing('new')}>Add doctor</Button>
      </div>
      {!query.data ? <QueryState query={query} /> : (
        <div className="relative overflow-x-auto rounded-lg border border-line">
          {query.data.length === 0 ? <Empty>No doctors yet.</Empty> : (
            <table className="w-full">
              <thead><tr><th>Name</th><th>Specialty</th><th>Email</th><th className="text-right!">Fee</th><th className="text-right!">Coming up</th><th><span className="sr-only">Actions</span></th></tr></thead>
              <tbody>
                {query.data.map((d) => (
                  <tr key={d.id}>
                    <td><b>{d.name}</b> {!d.isAccepting && <Tag tone="warn">Not accepting</Tag>}</td>
                    <td>{d.specialty}</td>
                    <td>{d.email}</td>
                    <td className="text-right tabular-nums">{money(d.fee)}</td>
                    <td className="text-right tabular-nums">{d.upcoming}</td>
                    <td className="text-right"><Button aria-label={`Edit ${d.name}`} onClick={() => setEditing(d)}>Edit</Button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}
      {editing && <DoctorDialog doctor={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function DoctorDialog({ doctor, onClose }: { doctor: AdminDoctor | null; onClose: () => void }) {
  const toast = useToast();
  const client = useQueryClient();
  const save = useMutation({
    mutationFn: (v: Record<string, string | undefined>) =>
      api(doctor ? `admin/doctors/${doctor.id}` : 'admin/doctors', doctor ? 'PUT' : 'POST',
        { ...v, fee: Number(v.fee), isAccepting: v.isAccepting === 'on' }),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ['doctors'] });
      toast('Doctor saved');
      onClose();
    },
  });
  return (
    <Dialog title={doctor ? `Edit ${doctor.name}` : 'Add doctor'} onClose={onClose}>
      <form className="grid gap-4" onSubmit={(event) => save.mutate(formValues(event))}>
        <Field label="Name"><input name="name" required minLength={2} maxLength={100} defaultValue={doctor?.name} placeholder="Dr." /></Field>
        <div className="grid gap-4 sm:grid-cols-2">
          <Field label="Specialty"><input name="specialty" required minLength={2} maxLength={100} defaultValue={doctor?.specialty} /></Field>
          <Field label="Fee"><input name="fee" type="number" required min={0} max={100000} step="0.01" defaultValue={doctor?.fee} /></Field>
        </div>
        <Field label="Qualifications"><input name="qualifications" required minLength={2} maxLength={300} defaultValue={doctor?.qualifications} /></Field>
        <Field label="About (optional)"><textarea name="about" rows={3} maxLength={2000} defaultValue={doctor?.about} /></Field>
        {doctor ? (
          <label className="flex items-center gap-2"><input type="checkbox" name="isAccepting" defaultChecked={doctor.isAccepting} className="size-4.5 accent-accent" /> Accepting new appointments</label>
        ) : (
          <>
            <div className="grid gap-4 sm:grid-cols-2">
              <Field label="Email"><input name="email" type="email" required maxLength={200} autoComplete="off" /></Field>
              <Field label="First password"><input name="password" type="password" required minLength={8} maxLength={100} autoComplete="new-password" /></Field>
            </div>
            <p className="text-sm text-muted">The doctor signs in and sets the weekly hours. Until then there is nothing to book.</p>
          </>
        )}
        <ErrorText error={save.error} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>Close</Button>
          <Button type="submit" kind="primary" disabled={save.isPending}>Save doctor</Button>
        </div>
      </form>
    </Dialog>
  );
}
