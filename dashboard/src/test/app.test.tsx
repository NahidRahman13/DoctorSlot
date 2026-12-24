import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { getSession } from '../session';
import { appointment, fakeApi, json, renderApp, signInAs } from './helpers';

const NINE = '2030-01-07T03:00:00Z'; // 9:00 in Dhaka, a Monday
const TEN = '2030-01-07T04:00:00Z';
const ELEVEN = '2030-01-07T05:00:00Z';

describe('signing in', () => {
  it('shows why it failed, then opens the day list', async () => {
    let attempts = 0;
    fakeApi({
      'POST auth/login': () => (++attempts === 1 ? json({ detail: 'Wrong email or password.' }, 401)
        : { token: 't', expiresAt: '2099-01-01T00:00:00Z', user: { id: 1, fullName: 'Dr. Test', email: 'd@example.test', role: 'Doctor' } }),
      'GET desk/day': () => [],
    });
    renderApp('/');
    await userEvent.type(await screen.findByLabelText('Email'), 'd@example.test');
    await userEvent.type(screen.getByLabelText('Password'), 'secret-123');
    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Wrong email or password.');

    await userEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByText('No appointments on this day.')).toBeInTheDocument();
  });

  it('returns to the sign-in page when the session has ended on the server', async () => {
    signInAs('Doctor');
    fakeApi({ 'GET desk/day': () => new Response(null, { status: 401 }) });
    renderApp('/day');
    expect(await screen.findByRole('button', { name: 'Sign in' })).toBeInTheDocument();
    expect(getSession()).toBeNull();
  });
});

describe('roles', () => {
  it('sends a doctor who opens an admin page to the day list', async () => {
    signInAs('Doctor');
    const calls = fakeApi({ 'GET desk/day': () => [] });
    renderApp('/doctors');
    expect(await screen.findByRole('heading', { name: 'Today' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Doctors' })).not.toBeInTheDocument();
    expect(calls.some((c) => c.key.includes('admin'))).toBe(false);
  });

  it('keeps patients out', async () => {
    signInAs('Patient');
    fakeApi({});
    renderApp('/day');
    expect(await screen.findByText('This dashboard is for clinic staff')).toBeInTheDocument();
  });
});

describe('moving an appointment', () => {
  it('explains when somebody else was faster, refreshes the free times and lets the doctor choose again', async () => {
    signInAs('Doctor');
    let free = [TEN, ELEVEN];
    let current = appointment({ startsAt: NINE });
    fakeApi({
      'GET desk/day': () => [current],
      'GET appointments/7': () => current,
      'GET doctors/3/slots': () => [{ date: '2030-01-07', slots: free }],
      'POST appointments/7/move': (body) => {
        const { startsAt } = body as { startsAt: string };
        if (startsAt === TEN) {
          free = [ELEVEN]; // A patient booked 10:00 while the calendar was open.
          return json({ detail: 'This time is no longer free. Choose another one.' }, 409);
        }
        current = appointment({ startsAt, endsAt: '2030-01-07T05:30:00Z' });
        return current;
      },
    });
    renderApp('/calendar?from=2030-01-07&move=7');

    await userEvent.click(await screen.findByRole('button', { name: 'Move to Monday 7 January, 10:00 am' }));
    expect(await screen.findByText('This time is no longer free. Choose another one.')).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByRole('button', { name: /10:00 am/ })).not.toBeInTheDocument());

    await userEvent.click(screen.getByRole('button', { name: 'Move to Monday 7 January, 11:00 am' }));
    expect(await screen.findByText(/Appointment moved/)).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: '11:00 am, Rina Akter' })).toBeEnabled();
    expect(screen.queryByRole('button', { name: /^Move to/ })).not.toBeInTheDocument();
  });

  it('starts from the appointment and shows the free times of that week', async () => {
    signInAs('Doctor');
    fakeApi({
      'GET desk/day': () => [appointment()],
      'GET appointments/7': () => appointment(),
      'GET desk/patients/9/history': () => [],
      'GET doctors/3/slots': () => [{ date: '2030-01-07', slots: [TEN] }],
    });
    renderApp('/day?date=2030-01-07');
    await userEvent.click(await screen.findByRole('button', { name: 'Open' }));
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Move' }));
    expect(await screen.findByText(/Choose a new time for Rina Akter/)).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: /^Move to/ })).toBeInTheDocument();
  });
});

describe('a visit', () => {
  it('saves the prescription and private notes', async () => {
    signInAs('Doctor');
    const started = new Date(Date.now() - 300_000).toISOString();
    const calls = fakeApi({
      'GET desk/day': () => [appointment({ startsAt: started, endsAt: new Date(Date.now() + 900_000).toISOString() })],
      'GET desk/patients/9/history': () => [],
      'POST desk/appointments/7/complete': () => appointment({ status: 'Completed' }),
    });
    renderApp('/day');
    await userEvent.click(await screen.findByRole('button', { name: 'Open' }));
    await userEvent.type(screen.getByLabelText(/Prescription/), 'Rest');
    await userEvent.type(screen.getByLabelText(/Private notes/), 'Call back');
    await userEvent.click(screen.getByRole('button', { name: 'Save visit' }));
    expect(await screen.findByText('Visit saved')).toBeInTheDocument();
    expect(calls.find((c) => c.key.endsWith('complete'))?.body).toEqual({ prescription: 'Rest', privateNotes: 'Call back' });
  });
});

describe('days off', () => {
  it('asks for consent before booked patients are cancelled', async () => {
    signInAs('Doctor');
    const schedule = { slotMinutes: 30, hours: [], daysOff: [] };
    fakeApi({
      'GET desk/schedule': () => schedule,
      'POST desk/days-off': (body) => ((body as { cancelBooked: boolean }).cancelBooked
        ? { ...schedule, daysOff: [{ id: 1, date: '2030-01-07', reason: 'Conference' }] }
        : json({ detail: '2 patients are booked on this day. Agree to cancel the appointments first.' }, 409)),
    });
    renderApp('/hours');
    await userEvent.click(await screen.findByRole('button', { name: 'Add a day off' }));
    await userEvent.type(screen.getByLabelText('Date'), '2030-01-07');
    await userEvent.click(screen.getByRole('button', { name: 'Add day off' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('2 patients are booked');

    await userEvent.click(screen.getByRole('checkbox'));
    await userEvent.click(screen.getByRole('button', { name: 'Add day off' }));
    expect(await screen.findByText('Monday 7 January')).toBeInTheDocument();
  });
});
