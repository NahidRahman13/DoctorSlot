import {
  api, dateLabel, dayAndTime, field, html, latestOnly, money, openDialog, setHtml, statusTag, time, toast, today,
} from './core.js';
import { cancelDialog, dayPicker } from './desk.js';

const TABS = { appointments: 'Appointments', doctors: 'Doctors', emails: 'Emails' };

export async function adminPage(main, tab = 'appointments') {
  if (!TABS[tab]) tab = 'appointments';
  setHtml(main, html`<nav class="tabs" aria-label="Admin">${Object.entries(TABS).map(([key, label]) =>
    html`<a href="#/admin/${key}" ${key === tab && html`aria-current="page"`}>${label}</a>`)}</nav><div></div>`);
  await { appointments, doctors, emails }[tab](main.lastElementChild);
}

async function appointments(main) {
  setHtml(main, html`<div class="head"><h1></h1><div id="picker"></div></div><div class="panel"></div>`);
  const panel = main.querySelector('.panel');
  let date;
  let list = [];
  const load = latestOnly((value) => { date = value; return api(`admin/appointments?date=${value}`); }, (result) => {
    list = result;
    main.querySelector('h1').textContent = date === today() ? 'Today' : dateLabel(date);
    setHtml(panel, list.length ? html`<div class="scroll"><table>
      <thead><tr><th>Time</th><th>Doctor</th><th>Patient</th><th>Phone</th><th class="num">Fee</th><th>Status</th><th></th></tr></thead>
      <tbody>${list.map((a) => html`<tr><td><b>${time(a.startsAt)}</b></td><td>${a.doctorName}</td><td>${a.patientName}</td><td>${a.patientPhone}</td>
        <td class="num">${money(a.fee)}</td><td>${statusTag(a.status)}</td>
        <td class="num">${a.canChange && html`<button class="link" data-id="${a.id}">Cancel</button>`}</td></tr>`)}</tbody></table></div>`
      : html`<p class="empty">No appointments on this day.</p>`);
  });
  panel.onclick = (event) => {
    const { id } = event.target.dataset;
    if (id) cancelDialog(list.find((a) => a.id === Number(id)), () => load(date));
  };
  await dayPicker(main.querySelector('#picker'), load);
}

async function doctors(main) {
  let list = [];
  setHtml(main, html`<div class="head"><h1>Doctors</h1><button class="primary">Add doctor</button></div><div class="panel"></div>`);
  const panel = main.querySelector('.panel');

  async function load() {
    list = await api('admin/doctors');
    setHtml(panel, list.length ? html`<div class="scroll"><table>
      <thead><tr><th>Name</th><th>Specialty</th><th>Email</th><th class="num">Fee</th><th class="num">Coming up</th><th></th></tr></thead>
      <tbody>${list.map((d) => html`<tr><td><b>${d.name}</b> ${!d.isAccepting && html`<span class="tag warn">Not accepting</span>`}</td>
        <td>${d.specialty}</td><td>${d.email}</td><td class="num">${money(d.fee)}</td><td class="num">${d.upcoming}</td>
        <td class="num"><button class="link" data-id="${d.id}">Edit</button></td></tr>`)}</tbody></table></div>`
      : html`<p class="empty">No doctors yet.</p>`);
  }

  const edit = (d) => openDialog({
    title: d ? `Edit ${d.name}` : 'Add doctor',
    submit: 'Save doctor',
    body: html`${field('Name', 'name', html`value="${d?.name}" required minlength="2" maxlength="100" placeholder="Dr. "`)}
      <div class="pair">${field('Specialty', 'specialty', html`value="${d?.specialty}" required minlength="2" maxlength="100"`)}
        ${field('Fee', 'fee', html`type="number" min="0" max="100000" step="0.01" required value="${d?.fee}"`)}</div>
      ${field('Qualifications', 'qualifications', html`value="${d?.qualifications}" required minlength="2" maxlength="300"`)}
      <label class="field">About (optional)<textarea name="about" maxlength="2000">${d?.about}</textarea></label>
      ${d ? html`<label class="check"><input type="checkbox" name="isAccepting" ${d.isAccepting && html`checked`}> Accepting new appointments</label>`
        : html`<div class="pair">${field('Email', 'email', html`type="email" required maxlength="200" autocomplete="off"`)}
          ${field('First password', 'password', html`type="password" required minlength="8" maxlength="100" autocomplete="new-password"`)}</div>
          <p class="muted small">The doctor signs in and sets the weekly hours. Until then there is nothing to book.</p>`}`,
    async onSubmit(v) {
      const body = { ...v, fee: Number(v.fee), isAccepting: v.isAccepting === 'on' };
      await api(d ? `admin/doctors/${d.id}` : 'admin/doctors', { method: d ? 'PUT' : 'POST', body });
      toast('Doctor saved');
      await load();
    },
  });
  main.querySelector('.head button').onclick = () => edit();
  panel.onclick = (event) => { const { id } = event.target.dataset; if (id) edit(list.find((d) => d.id === Number(id))); };
  await load();
}

async function emails(main) {
  setHtml(main, html`<div class="head"><h1>Last 100 emails</h1></div><div class="panel"></div>`);
  const panel = main.querySelector('.panel');
  async function load() {
    const list = await api('admin/emails');
    setHtml(panel, list.length ? html`<div class="scroll"><table>
      <thead><tr><th>Created</th><th>To</th><th>Subject</th><th>Status</th><th></th></tr></thead>
      <tbody>${list.map((e) => html`<tr><td>${dayAndTime(e.createdAt)}</td><td>${e.to}</td><td>${e.subject}</td>
        <td>${e.sentAt ? html`<span class="tag good">Sent</span>` : e.gaveUp ? html`<span class="tag bad">Failed</span>`
          : html`<span class="tag warn">${e.attempts ? `Will retry (${e.attempts} failed)` : 'Waiting'}</span>`}
          ${e.lastError && html`<br><span class="muted small">${e.lastError}</span>`}</td>
        <td class="num">${e.gaveUp && html`<button class="link" data-id="${e.id}">Try again</button>`}</td></tr>`)}</tbody></table></div>`
      : html`<p class="empty">No emails yet.</p>`);
  }
  panel.onclick = async (event) => {
    const { id } = event.target.dataset;
    if (!id) return;
    try { await api(`admin/emails/${id}/retry`, { method: 'POST' }); await load(); } catch (error) { toast(error.message, true); }
  };
  await load();
}
