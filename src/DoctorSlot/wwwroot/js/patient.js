import {
  addDays, api, clinic, dateLabel, dayAndTime, html, latestOnly, longDay, money, openDialog, role, setHtml, statusTag, time, toast, today, day,
} from './core.js';

// ---- Doctors ----

export async function homePage(main) {
  const doctors = await api('doctors');
  const specialties = [...new Set(doctors.map((d) => d.specialty))].sort();
  setHtml(main, html`<h1>Book a doctor's appointment</h1>
    <p class="muted">Choose a free time and get your confirmation by email. You pay at the clinic.</p>
    <div class="choices" role="group" aria-label="Specialty">
      <button aria-pressed="true" data-specialty="">All</button>
      ${specialties.map((s) => html`<button aria-pressed="false" data-specialty="${s}">${s}</button>`)}</div>
    <div id="list"></div>`);

  const draw = (specialty) => setHtml(main.querySelector('#list'), doctors.length ? doctors
    .filter((d) => !specialty || d.specialty === specialty)
    .map((d) => html`<article class="doctor">
      <div><h2>${d.name}</h2><p>${d.specialty} <span class="muted">· ${d.qualifications}</span></p><p class="muted">${d.about}</p></div>
      <div class="next"><span class="small">${d.nextFree ? html`<span class="muted">Next free</span><b>${dayAndTime(d.nextFree)}</b>`
        : html`<span class="muted">No free time in the next ${clinic.bookingDays} days</span>`}</span>
        <a class="button primary" href="#/doctor/${d.id}">See times · ${money(d.fee)}</a></div></article>`)
    : html`<p class="empty">No doctors are taking appointments right now.</p>`);

  main.querySelector('.choices').onclick = (event) => {
    const button = event.target.closest('button');
    if (!button) return;
    for (const b of main.querySelectorAll('.choices button')) b.setAttribute('aria-pressed', b === button);
    draw(button.dataset.specialty);
  };
  draw('');
}

// ---- One doctor's week ----

export async function doctorPage(main, id) {
  // With ?move=, choosing a time moves that appointment instead of booking a new one.
  const moveId = Number(new URLSearchParams(location.hash.split('?')[1]).get('move')) || null;
  const [doctor, moving] = await Promise.all([api(`doctors/${id}`), moveId && api(`appointments/${moveId}`)]);
  document.title = `${doctor.name} | ${clinic.name}`;
  let from = today();
  const last = addDays(today(), clinic.bookingDays);

  setHtml(main, html`
    ${moving && html`<p class="notice">Choose a new time for your appointment on ${dayAndTime(moving.startsAt)}.</p>`}
    <div class="head"><div><h1>${doctor.name}</h1><p>${doctor.specialty} <span class="muted">· ${doctor.qualifications}</span></p></div>
      <p><b>${money(doctor.fee)}</b> <span class="muted">for ${doctor.slotMinutes} minutes</span></p></div>
    <p>${doctor.about}</p>
    <div class="head gap"><h2 id="range"></h2><div class="actions"><button id="back">Earlier</button><button id="next">Later</button></div></div>
    <div class="week"></div>`);
  const week = main.querySelector('.week');
  const [back, next] = [main.querySelector('#back'), main.querySelector('#next')];

  const load = latestOnly(() => api(`doctors/${id}/slots?from=${from}&days=7`), (days) => {
    main.querySelector('#range').textContent =
      `${dateLabel(from, { day: 'numeric', month: 'long' })} to ${dateLabel(days.at(-1)?.date ?? from, { day: 'numeric', month: 'long' })}`;
    back.disabled = from <= today();
    next.disabled = addDays(from, 7) > last;
    setHtml(week, days.map((d) => html`<section>
      <h3>${dateLabel(d.date, { weekday: 'short' })}<small>${dateLabel(d.date, { day: 'numeric', month: 'short' })}</small></h3>
      <div>${d.slots.length ? d.slots.map((s) => html`<button data-slot="${s}">${time(s)}</button>`) : html`<p>No free time</p>`}</div></section>`));
  });

  const turn = (days) => { from = addDays(from, days); load(); };
  back.onclick = () => turn(-7);
  next.onclick = () => turn(7);

  week.onclick = (event) => {
    const { slot } = event.target.dataset;
    if (!slot) return;
    if (!role()) { location.hash = `/login?next=${encodeURIComponent(`/doctor/${id}`)}`; return; }
    if (role() !== 'Patient') { toast('Sign in with a patient account to book.', true); return; }
    openDialog({
      title: moving ? 'Move your appointment?' : 'Confirm your appointment',
      submit: moving ? 'Move appointment' : 'Book appointment',
      body: html`<p><b>${longDay(slot)}, ${time(slot)}</b><br>${doctor.name}, ${doctor.specialty}<br>${money(doctor.fee)}, paid at the clinic</p>
        ${!moving && html`<label class="field">What is it about? (optional)<textarea name="reason" maxlength="500"></textarea></label>`}
        <p class="muted small">You can change it until ${clinic.changeDeadlineHours} hours before.</p>`,
      async onSubmit(values) {
        try {
          if (moving) await api(`appointments/${moving.id}/move`, { method: 'POST', body: { startsAt: slot } });
          else await api('appointments', { method: 'POST', body: { doctorId: doctor.id, startsAt: slot, reason: values.reason } });
        } catch (error) {
          load(); // Someone else may have taken the time: show what is free now.
          throw error;
        }
        toast(moving ? 'Appointment moved' : 'Appointment booked. A confirmation is on its way to your inbox.');
        location.hash = '/appointments';
      },
    });
  };
  await load();
}

// ---- My appointments ----

export async function appointmentsPage(main) {
  async function load() {
    const [upcoming, past] = await Promise.all([api('appointments'), api('appointments?past=true')]);
    const row = (a, buttons) => html`<div class="visit">
      <div class="when"><b>${time(a.startsAt)}</b>${day(a.startsAt)}</div>
      <div><b>${a.doctorName}</b> <span class="muted">· ${a.specialty}</span>${a.reason && html`<br><span class="muted">${a.reason}</span>`}
        ${a.cancelReason && html`<br><span class="muted">Cancelled because: ${a.cancelReason}</span>`}</div>
      <div class="actions">${buttons}</div></div>`;
    setHtml(main, html`<div class="head"><h1>My appointments</h1><a class="button primary" href="#/">Book another</a></div>
      <section><h2>Coming up</h2><div class="panel">${upcoming.length ? upcoming.map((a) => row(a, a.canChange
        ? html`<a class="button" href="#/doctor/${a.doctorId}?move=${a.id}">Move</a><button class="danger" data-cancel="${a.id}">Cancel</button>`
        : html`<span class="muted small">Too late to change online</span>`))
        : html`<p class="empty">You have no coming appointments.</p>`}</div></section>
      <section><h2>Earlier</h2><div class="panel">${past.length ? past.map((a) => row(a, html`${statusTag(a.status)}
        ${a.prescription && html`<button data-prescription="${a.id}">Prescription</button>`}`))
        : html`<p class="empty">Finished and cancelled appointments appear here.</p>`}</div></section>`);

    main.onclick = (event) => {
      const { cancel, prescription } = event.target.dataset;
      const a = [...upcoming, ...past].find((x) => x.id === Number(cancel ?? prescription));
      if (!a) return;
      if (prescription) {
        openDialog({ title: `Prescription, ${longDay(a.startsAt)}`, body: html`<p>${a.doctorName}</p><p class="quote pre">${a.prescription}</p>` });
        return;
      }
      openDialog({
        title: 'Cancel this appointment?',
        submit: 'Cancel appointment',
        dismiss: 'Keep appointment',
        body: html`<p><b>${longDay(a.startsAt)}, ${time(a.startsAt)}</b><br>${a.doctorName}</p><p>The time becomes free for other patients.</p>`,
        async onSubmit() {
          await api(`appointments/${a.id}/cancel`, { method: 'POST', body: {} });
          toast('Appointment cancelled');
          await load();
        },
      });
    };
  }
  await load();
}
