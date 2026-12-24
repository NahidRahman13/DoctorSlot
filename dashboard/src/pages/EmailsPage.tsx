import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api';
import { useClinic } from '../clinic';
import type { QueuedEmail } from '../types';
import { Button, Empty, QueryState, Tag, useToast } from '../ui';

const KEY = ['emails'];

function EmailStatus({ email }: { email: QueuedEmail }) {
  if (email.sentAt) return <Tag tone="good">Sent</Tag>;
  if (email.gaveUp) return <Tag tone="bad">Failed</Tag>;
  return <Tag tone="warn">{email.attempts ? `Will retry (${email.attempts} failed)` : 'Waiting'}</Tag>;
}

export function EmailsPage() {
  const { clock } = useClinic();
  const toast = useToast();
  const client = useQueryClient();
  const query = useQuery({ queryKey: KEY, queryFn: () => api<QueuedEmail[]>('admin/emails'), refetchInterval: 15_000 });
  const retry = useMutation({
    mutationFn: (id: number) => api(`admin/emails/${id}/retry`, 'POST'),
    onError: (error) => toast(error.message, true),
    onSettled: () => client.invalidateQueries({ queryKey: KEY }),
  });
  return (
    <>
      <h1 className="mb-5">Last 100 emails</h1>
      {!query.data ? <QueryState query={query} /> : (
        <div className="relative overflow-x-auto rounded-lg border border-line">
          {query.data.length === 0 ? <Empty>No emails yet.</Empty> : (
            <table className="w-full">
              <thead><tr><th>Created</th><th>To</th><th>Subject</th><th>Status</th><th><span className="sr-only">Actions</span></th></tr></thead>
              <tbody>
                {query.data.map((e) => (
                  <tr key={e.id}>
                    <td className="whitespace-nowrap">{clock.dayAndTime(e.createdAt)}</td>
                    <td>{e.to}</td>
                    <td>{e.subject}</td>
                    <td><EmailStatus email={e} />{e.lastError && <p className="text-sm text-muted">{e.lastError}</p>}</td>
                    <td className="text-right">{e.gaveUp && <Button disabled={retry.isPending} onClick={() => retry.mutate(e.id)}>Try again</Button>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </div>
      )}
    </>
  );
}
