import { useEffect } from 'react';
import { Navigate, NavLink, Outlet, Route, Routes } from 'react-router';
import { useQueryClient } from '@tanstack/react-query';
import { ClinicProvider, useClinic } from './clinic';
import { CalendarPage } from './pages/CalendarPage';
import { DayPage } from './pages/DayPage';
import { DoctorsPage } from './pages/DoctorsPage';
import { EmailsPage } from './pages/EmailsPage';
import { HoursPage } from './pages/HoursPage';
import { LoginPage } from './pages/LoginPage';
import { setSession, useSession } from './session';
import { Button, ToastProvider } from './ui';

const LINKS = {
  Doctor: [['/day', 'Day list'], ['/calendar', 'Calendar'], ['/hours', 'Hours and days off']],
  Admin: [['/day', 'Day list'], ['/calendar', 'Calendar'], ['/doctors', 'Doctors'], ['/emails', 'Emails']],
};

export function App() {
  return (
    <ToastProvider>
      <ClinicProvider>
        <Pages />
      </ClinicProvider>
    </ToastProvider>
  );
}

function Pages() {
  const session = useSession();
  const client = useQueryClient();
  // Never show one person's cached data to the next one on the same computer.
  useEffect(() => { if (!session) client.removeQueries({ predicate: (q) => q.queryKey[0] !== 'clinic' }); }, [session, client]);

  if (!session) return <LoginPage />;
  const { role } = session.user;
  if (role === 'Patient') return <PatientNotice />;

  // Only the pages of this role exist. The API checks the role again on every request.
  return (
    <Routes>
      <Route element={<Layout role={role} name={session.user.fullName} />}>
        <Route path="day" element={<DayPage />} />
        <Route path="calendar" element={<CalendarPage />} />
        {role === 'Doctor' && <Route path="hours" element={<HoursPage />} />}
        {role === 'Admin' && <Route path="doctors" element={<DoctorsPage />} />}
        {role === 'Admin' && <Route path="emails" element={<EmailsPage />} />}
        <Route path="*" element={<Navigate to="/day" replace />} />
      </Route>
    </Routes>
  );
}

function Layout({ role, name }: { role: 'Doctor' | 'Admin'; name: string }) {
  const { clinic } = useClinic();
  return (
    <div className="min-h-dvh lg:grid lg:grid-cols-[240px_minmax(0,1fr)]">
      <header className="flex flex-wrap items-center gap-x-6 gap-y-2 border-line bg-soft px-5 py-4 max-lg:border-b lg:flex-col lg:flex-nowrap lg:items-stretch lg:border-r lg:py-6 lg:sticky lg:top-0 lg:h-dvh">
        <p className="flex items-center gap-2.5 font-extrabold tracking-tight lg:mb-4">
          <img src={`${import.meta.env.BASE_URL}favicon.svg`} alt="" className="size-7" />{clinic.name}
        </p>
        <nav aria-label="Main" className="flex gap-1 max-lg:order-last max-lg:w-full max-lg:overflow-x-auto lg:flex-col">
          {LINKS[role].map(([to, label]) => (
            <NavLink key={to} to={to} className={({ isActive }) =>
              `rounded-lg px-3 py-2 font-semibold whitespace-nowrap ${isActive ? 'bg-accent text-white' : 'hover:bg-accent-soft'}`}>{label}</NavLink>
          ))}
        </nav>
        <div className="max-lg:ml-auto lg:mt-auto">
          <p className="text-sm text-muted max-sm:hidden">{name}</p>
          <Button kind="link" className="-ml-2" onClick={() => setSession(null)}>Sign out</Button>
        </div>
      </header>
      <main className="min-w-0 px-5 py-6 lg:px-8"><Outlet /></main>
    </div>
  );
}

function PatientNotice() {
  return (
    <main className="mx-auto grid max-w-md justify-items-start gap-4 px-5 py-16">
      <h1>This dashboard is for clinic staff</h1>
      <p>Your account is a patient account. Book and change appointments on the clinic's website.</p>
      <Button onClick={() => setSession(null)}>Sign out</Button>
    </main>
  );
}
