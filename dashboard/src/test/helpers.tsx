import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render } from '@testing-library/react';
import { MemoryRouter } from 'react-router';
import { vi } from 'vitest';
import { App } from '../App';
import { setSession } from '../session';
import type { Appointment, Role } from '../types';

export const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status });

type Handler = (body: unknown, query: URLSearchParams) => unknown;

/** Stands in for the .NET API. Keys look like "GET desk/day". A handler returns data or a whole Response. */
export function fakeApi(handlers: Record<string, Handler>) {
  const all: Record<string, Handler> = { 'GET clinic': () => ({ name: 'Test Clinic', timeZone: 'Asia/Dhaka' }), ...handlers };
  const calls: { key: string; body: unknown }[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation(async (input, init) => {
    const url = new URL(String(input), 'http://localhost');
    const key = `${init?.method ?? 'GET'} ${url.pathname.replace('/api/', '')}`;
    const body: unknown = init?.body ? JSON.parse(String(init.body)) : undefined;
    calls.push({ key, body });
    const result = all[key] ? all[key](body, url.searchParams) : json({ detail: `Nothing answers ${key}` }, 404);
    return result instanceof Response ? result : json(result);
  });
  return calls;
}

export function signInAs(role: Role) {
  setSession({
    token: 'test', expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
    user: { id: 1, fullName: 'Test Person', email: 'person@example.test', role },
  });
}

export function renderApp(address: string) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[address]}><App /></MemoryRouter>
    </QueryClientProvider>,
  );
}

export const appointment = (values: Partial<Appointment> = {}): Appointment => ({
  id: 7, doctorId: 3, doctorName: 'Dr. Test', specialty: 'Medicine', patientId: 9, patientName: 'Rina Akter',
  patientPhone: '01712345678', startsAt: '2030-01-07T03:00:00Z', endsAt: '2030-01-07T03:30:00Z', status: 'Booked',
  reason: 'Headache', fee: 500, cancelReason: '', prescription: '', privateNotes: '', ...values,
});
