# DoctorSlot

Appointment booking for a clinic: free times, booking, reminders by email and visit notes.

The API is built with ASP.NET Core 10, Entity Framework Core, SQLite and Hangfire. Clinic staff work in a dashboard built with React, TypeScript, TanStack Query and Tailwind CSS. The patient website is plain JavaScript served by the same app.

![A doctor's free times](docs/week.jpg)
![Moving an appointment in the React dashboard](docs/dashboard.jpg)

## Features

- **Patients:** find a doctor by specialty, book a free time, move or cancel it, read prescriptions
- **Doctors:** the day's list, a week calendar to move appointments, prescription and private notes, a patient's earlier visits, weekly hours, days off
- **Admin:** doctors, all appointments of a day, email status with retry
- **Email:** confirmation, change, cancellation and a reminder 24 hours before

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet run --project src/DoctorSlot --launch-profile http
```

Open http://localhost:5215. The first run creates the database and fills it with fictional demo data.

| Demo account | Password |
|---|---|
| patient@doctorslot.test | Demo@12345 |
| farhana@doctorslot.test (doctor) | Demo@12345 |
| admin@doctorslot.test | Demo@12345 |

### React dashboard

You also need [Node.js](https://nodejs.org) 22. Keep the app above running and open a second terminal:

```
cd dashboard
npm install
npm run dev
```

Open http://localhost:5173/dashboard/ and sign in as the doctor or the admin. The Vite server passes API calls on to the .NET app. In Docker, the dashboard is built in and served at `/dashboard/`.

### Good to know

In Development, emails are not sent. They are written as text files to `src/DoctorSlot/sent-emails` within a minute. API documentation is at `/swagger`, and the background jobs are at `/jobs`. To start over, stop the app and delete `src/DoctorSlot/doctorslot.db`.

### Tests

```
dotnet test
```

The integration tests run the real API against a temporary SQLite database. The dashboard has its own tests: run `npm test` in `dashboard`.

### Docker

Copy `.env.example` to `.env`, fill it in, then:

```
docker compose up --build
```

Open http://localhost:8080 and sign in with the admin account from `.env`. Put it behind HTTPS before using it on a network.

## Design decisions

**Two patients cannot book the same time.** The check and the save run in one write transaction, and SQLite allows a single writer at a time. A unique index on doctor and start time is the last line of defence. The test `Only_one_of_many_patients_gets_the_same_slot` lets ten patients compete for one slot.

**The dashboard recovers when somebody else is faster.** A doctor may be moving an appointment while a patient books the same time on the website. The server refuses with 409. The dashboard then shows the reason, loads appointments and free times again, and stays ready for another choice. See [`CalendarPage`](dashboard/src/pages/CalendarPage.tsx) and its test in [`app.test.tsx`](dashboard/src/test/app.test.tsx).

**The address holds the state of the calendar.** Week, doctor and the appointment being moved are in the URL, so reload and the back button work.

**Free times are calculated, not stored.** They follow from the weekly hours, days off and existing appointments, so a doctor can change the schedule without cleaning up old slots. Overlap is compared by time range, because an appointment may have been booked when slots had another length. See [`SlotCalculator`](src/DoctorSlot/Booking/SlotCalculator.cs).

**Times are stored in UTC, hours in clinic time.** "Monday, 9:00" means 9:00 at the clinic. All conversion goes through [`ClinicClock`](src/DoctorSlot/Common/Clinic.cs), and hours skipped by daylight saving are never offered.

**A booking never waits for the mail server.** The email is saved in the same transaction as the booking and sent by a background job, with up to five attempts. See [`EmailJobs`](src/DoctorSlot/Emails/EmailJobs.cs).

**Jobs can run twice without harm.** Each reminder and email is claimed in the database first. What is left to do also lives there, so Hangfire only needs memory storage and a restart loses nothing.

**A day off does not silently cancel patients.** The doctor has to agree first. Then each patient gets an email with the reason.

**Medical notes stay private.** Private notes never leave the API for a patient or an admin. Doctors can read the history only of patients who have an appointment with them. Someone else's appointment answers 404, as if it did not exist.

## Structure

The API is one project, grouped by feature:

```
src/DoctorSlot/Booking    Free times, booking, moving, cancelling
src/DoctorSlot/Doctors    Public directory and the doctor's desk
src/DoctorSlot/Admin      Doctors, daily overview, email status
src/DoctorSlot/Emails     Queue, background jobs, SMTP
src/DoctorSlot/Auth       Accounts, tokens, roles
src/DoctorSlot/Data       Entities, EF Core, migrations, demo data
tests/DoctorSlot.Tests    Unit and integration tests
dashboard/src             React dashboard: pages, queries, shared interface pieces, tests
```

```mermaid
erDiagram
    User ||--o| Doctor : "signs in as"
    Doctor ||--o{ WorkingHours : "works"
    Doctor ||--o{ DayOff : "takes"
    Doctor ||--o{ Appointment : "sees"
    User ||--o{ Appointment : "books"
```

## Configuration

Set these in `appsettings.json` or as environment variables (`Clinic__TimeZone`, for example).

| Setting | Meaning |
|---|---|
| `Clinic:Name`, `Address`, `TimeZone` | Shown on the website and in emails |
| `Clinic:BookingDays` | How far ahead patients can book |
| `Clinic:ChangeDeadlineHours` | Until when patients can move or cancel |
| `Clinic:ReminderHours` | When the reminder is sent |
| `Clinic:MaxUpcomingPerPatient` | Limit of open appointments per patient |
| `Email:Provider` | `Smtp`, or `Folder` to write files instead |
| `Email:Host`, `Port`, `UserName`, `Password`, `From` | Mail server |
| `Jwt:Key` | Signing key, 32 bytes or more. Required outside Development |
| `Seed:AdminEmail`, `Seed:AdminPassword` | First admin account, used only when there is no admin |

## Limits

- SQLite suits one server. On another database, booking would need a serializable transaction or a lock per doctor.
- An email can arrive twice if the app stops between sending it and saving that it was sent.
- The older plain JavaScript staff pages are still part of the website, next to the React dashboard.
- No online payment, SMS, password reset or email address check.
- This is a portfolio project. Real patient data would need encryption, an access log and a legal review.
- Behind a reverse proxy, forwarded headers must be configured, or the sign-in rate limit treats all visitors as one.

## License

[MIT](LICENSE)
