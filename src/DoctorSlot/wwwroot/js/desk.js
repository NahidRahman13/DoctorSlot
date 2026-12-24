import {
  addDays, api, dateLabel, field, html, latestOnly, longDay, openDialog, setHtml, statusTag, time, toast, today,
} from './core.js';

export async function deskPage(main, tab) {
  const schedule = tab === 'schedule';
  setHtml(main, html`<nav class="tabs" aria-label="My desk">
    <a href="#/desk" ${!schedule && html`aria-current="page"`}>Appointments</a>
    <a href="#/desk/schedule" ${schedule && html`aria-current="page"`}>Hours and days off</a></nav><div></div>`);
  await (schedule ? schedulePage : dayPage)(main.lastElementChild);
}

/** Date field with previous and next buttons, shared with the admin page. */
export function dayPicker(element, load) {
  let date = today();
  setHtml(element, html`<div class="actions"><button data-step="-1">Previous day</button>
    <input class="date" type="date" aria-label="Date"><button data-step="1">Next day</button></div>`);
  const input = element.querySelector('input');
  const change = (value) => { date = value; input.value = value; return load(date); };
  element.onclick = (event) => { const step = Number(event.target.dataset.step); if (step) change(addDays(date, step)); };
  input.onchange = () => (input.value ? change(input.value) : (input.value = date));
  return change(date);
}

// ---- The day's list ----

async function dayPage(main) {
  setHtml(main, html`<div class="head"><h1></h1><div id="picker"></div></div><div class="panel"></div>`);
  const panel = main.querySelector('.panel');
  let date;
  let list = [];
  const load = latestOnly((value) => { date = value; return api(`desk/day?date=${value}`); }, (result) => {
    list = result;
    const now = Date.now();
    const started = (a) => new Date(a.startsAt) <= now;
    main.querySelector('h1').textContent = date === today() ? 'Today' : dateLabel(date);
    setHtml(panel, list.length ? list.map((a) => html`
      <div class="visit ${started(a) && new Date(a.endsAt) > now && a.status === 'Booked' && 'now'}">
        <div class="when"><b>${time(a.startsAt)}</b><span class="muted">to ${time(a.endsAt)}</span></div>
        <div><b>${a.patientName}</b> <span class="muted">· ${a.patientPhone}</span><br><span class="muted">${a.reason || 'No reason given'}</span></div>
        <div class="actions">${a.status !== 'Booked' && statusTag(a.status)}
          ${started(a) ? html`<button class="${a.status === 'Booked' && 'primary'}" data-visit="${a.id}">${a.status === 'Completed' ? 'Edit notes' : 'Start visit'}</button>
            ${a.status === 'Booked' && html`<button data-noshow="${a.id}">Did not come</button>`}`
          : html`<button data-history="${a.id}">History</button><button class="danger" data-cancel="${a.id}">Cancel</button>`}</div></div>`)
      : html`<p class="empty">No appointments on this day.</p>`);
  });

  const historyOf = async (a) => {
    const visits = (await api(`desk/patients/${a.patientId}/history`)).filter((v) => v.id !== a.id);
    return visits.length ? visits.map((v) => html`<div class="quote stack"><p><b>${longDay(v.startsAt)}</b><br>${v.doctorName}${v.reason && `: ${v.reason}`}</p>
      ${v.prescription && html`<p class="pre">${v.prescription}</p>`}${v.privateNotes && html`<p class="pre muted">Notes: ${v.privateNotes}</p>`}</div>`)
      : html`<p class="muted">No earlier visits.</p>`;
  };

  const actions = {
    async visit(a) {
      const history = await historyOf(a);
      openDialog({
        title: `Visit: ${a.patientName}`,
        submit: 'Save visit',
        wide: true,
        body: html`${a.reason && html`<p>${a.reason}</p>`}
          <label class="field">Prescription and advice (the patient sees this)<textarea name="prescription" maxlength="4000" rows="5">${a.prescription}</textarea></label>
          <label class="field">Private notes (doctors only)<textarea name="privateNotes" maxlength="4000">${a.privateNotes}</textarea></label>
          <h3>Earlier visits</h3>${history}`,
        async onSubmit(values) {
          await api(`desk/appointments/${a.id}/complete`, { method: 'POST', body: values });
          toast('Visit saved');
          await load(date);
        },
      });
    },
    async history(a) {
      openDialog({ title: `Earlier visits: ${a.patientName}`, wide: true, body: await historyOf(a) });
    },
    async noshow(a) {
      await api(`desk/appointments/${a.id}/no-show`, { method: 'POST' });
      await load(date);
    },
    cancel: (a) => cancelDialog(a, () => load(date)),
  };
  panel.onclick = async (event) => {
    const [name, id] = Object.entries(event.target.dataset)[0] ?? [];
    if (!actions[name]) return;
    try { await actions[name](list.find((a) => a.id === Number(id))); } catch (error) { toast(error.message, true); }
  };
  await dayPicker(main.querySelector('#picker'), load);
}

/** Used by doctors and admins. */
export const cancelDialog = (a, done) => openDialog({
  title: `Cancel ${a.patientName}'s appointment?`,
  submit: 'Cancel appointment',
  dismiss: 'Keep appointment',
  body: html`<p>${longDay(a.startsAt)}, ${time(a.startsAt)}. The patient gets an email.</p>
    ${field('Reason (the patient sees this)', 'reason', html`maxlength="300"`)}`,
  async onSubmit(values) {
    await api(`appointments/${a.id}/cancel`, { method: 'POST', body: values });
    toast('Appointment cancelled');
    await done();
  },
});

// ---- Hours and days off ----

const WEEK = ['Saturday', 'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'];

async function schedulePage(main) {
  let saved = await api('desk/schedule');
  setHtml(main, html`<div class="two">
    <form><h1>Weekly hours</h1><p class="muted">Changes apply to new bookings. Booked appointments stay as they are.</p>
      <div id="week" class="gap"></div>
      <div class="actions gap"><label class="field">Minutes per patient<input name="slotMinutes" type="number" min="5" max="120" required value="${saved.slotMinutes}"></label></div>
      <div class="error gap" role="alert"></div>
      <p class="gap"><button class="primary">Save hours</button></p></form>
    <section><h2>Days off</h2><div id="days-off" class="stack"></div></section></div>`);
  const form = main.querySelector('form');
  const week = main.querySelector('#week');
  const daysOff = main.querySelector('#days-off');

  const sessionRow = (start = '', end = '') => html`<div class="session"><input type="time" required value="${start.slice(0, 5)}" aria-label="From">
    to <input type="time" required value="${end.slice(0, 5)}" aria-label="To"><button type="button" class="link" data-remove>Remove</button></div>`;
  setHtml(week, WEEK.map((name) => html`<div class="weekday" data-day="${name}"><b>${name}</b>
    <div>${saved.hours.filter((h) => h.day === name).map((h) => sessionRow(h.start, h.end))}</div>
    <button type="button" class="link" data-add>Add hours</button></div>`));
  week.onclick = (event) => {
    if (event.target.matches('[data-remove]')) event.target.closest('.session').remove();
    if (event.target.matches('[data-add]')) {
      const holder = document.createElement('div');
      setHtml(holder, sessionRow());
      event.target.closest('.weekday').querySelector('div').append(holder.firstElementChild);
    }
  };
  form.onsubmit = async (event) => {
    event.preventDefault();
    const error = form.querySelector('.error');
    error.textContent = '';
    const hours = [...week.querySelectorAll('.session')].map((row) => {
      const [start, end] = [...row.querySelectorAll('input')].map((i) => `${i.value}:00`);
      return { day: row.closest('.weekday').dataset.day, start, end };
    });
    try {
      saved = await api('desk/schedule', { method: 'PUT', body: { slotMinutes: Number(form.slotMinutes.value), hours } });
      toast('Hours saved');
    } catch (e) { error.textContent = e.message; }
  };

  const drawDaysOff = () => setHtml(daysOff, html`${saved.daysOff.length ? saved.daysOff.map((d) => html`<div class="actions">
      <span><b>${dateLabel(d.date)}</b>${d.reason && html`<br><span class="muted">${d.reason}</span>`}</span>
      <button class="link" data-id="${d.id}">Remove</button></div>`) : html`<p class="muted">No days off planned.</p>`}
    <div><button data-new>Add a day off</button></div>`);
  daysOff.onclick = async (event) => {
    const { id } = event.target.dataset;
    if (id) {
      try { saved = await api(`desk/days-off/${id}`, { method: 'DELETE' }); drawDaysOff(); } catch (error) { toast(error.message, true); }
    }
    if (event.target.matches('[data-new]')) {
      openDialog({
        title: 'Add a day off',
        submit: 'Add day off',
        body: html`${field('Date', 'date', html`type="date" required min="${today()}"`)}
          ${field('Reason (optional, patients see this)', 'reason', html`maxlength="200"`)}
          <label class="check"><input type="checkbox" name="cancelBooked"> Cancel appointments already booked on this day</label>`,
        async onSubmit(v) {
          saved = await api('desk/days-off', { method: 'POST', body: { date: v.date, reason: v.reason, cancelBooked: v.cancelBooked === 'on' } });
          toast('Day off added');
          drawDaysOff();
        },
      });
    }
  };
  drawDaysOff();
}
