// Shared helpers: API calls, session, safe HTML, formatting and dialogs.

// ---- Session ----

const SESSION_KEY = 'doctorslot.session';

export const session = {
  get() {
    try {
      const value = JSON.parse(sessionStorage.getItem(SESSION_KEY));
      return value && new Date(value.expiresAt) > new Date() ? value : null;
    } catch { return null; }
  },
  set(value) { sessionStorage.setItem(SESSION_KEY, JSON.stringify(value)); },
  clear() { sessionStorage.removeItem(SESSION_KEY); },
};

export const role = () => session.get()?.user.role;

// ---- API ----

export async function api(path, { method = 'GET', body } = {}) {
  const headers = {};
  const token = session.get()?.token;
  if (token) headers.Authorization = `Bearer ${token}`;
  if (body !== undefined) headers['Content-Type'] = 'application/json';

  let response;
  try {
    response = await fetch(`/api/${path}`, {
      method, headers, body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new Error('Cannot reach the server. Check the connection and try again.');
  }

  if (response.status === 401 && token) {
    session.clear();
    window.dispatchEvent(new Event('signed-out'));
    throw new Error('Your session has ended. Sign in again.');
  }
  if (!response.ok) throw new Error(await errorMessage(response));
  const text = await response.text();
  return text ? JSON.parse(text) : null;
}

async function errorMessage(response) {
  if (response.status === 429) return 'Too many attempts. Wait a minute and try again.';
  if (response.status === 403) return 'Your role does not allow this.';
  const problem = await response.json().catch(() => null);
  if (problem?.errors) return Object.values(problem.errors).flat().join(' ');
  return problem?.detail ?? `The request failed (${response.status}).`;
}

// ---- Safe HTML: every value is escaped unless it is itself the result of html`` ----

class SafeHtml {
  constructor(text) { this.text = text; }
  toString() { return this.text; }
}

const ESCAPES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };

function render(value) {
  if (value instanceof SafeHtml) return value.text;
  if (Array.isArray(value)) return value.map(render).join('');
  if (value === null || value === undefined || value === false) return '';
  return String(value).replace(/[&<>"']/g, (c) => ESCAPES[c]);
}

export const html = (strings, ...values) =>
  new SafeHtml(strings.reduce((out, part, i) => out + render(values[i - 1]) + part));

export const setHtml = (element, content) => { element.innerHTML = render(content); };

// ---- Formatting ----

const moneyFormat = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
export const money = (value) => `৳${moneyFormat.format(value)}`;

/** Name, time zone and booking rules, loaded once at the start. */
export let clinic;
export const loadClinic = async () => { clinic = await api('clinic'); };

// Appointments happen at the clinic, so every time is shown in its time zone, wherever the visitor is.
const format = (value, options) => new Date(value).toLocaleString('en-GB', { timeZone: clinic.timeZone, ...options });
export const time = (value) => format(value, { hour: 'numeric', minute: '2-digit', hour12: true });
export const day = (value) => format(value, { weekday: 'short', day: 'numeric', month: 'short' });
export const longDay = (value) => format(value, { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
export const dayAndTime = (value) => `${day(value)}, ${time(value)}`;

// Calendar days are plain yyyy-MM-dd texts. Noon UTC keeps them on the same day in the arithmetic.
export const today = () => new Date().toLocaleDateString('en-CA', { timeZone: clinic.timeZone });
export const addDays = (date, days) => new Date(Date.parse(`${date}T12:00Z`) + days * 864e5).toISOString().slice(0, 10);
export const dateLabel = (date, options = { weekday: 'long', day: 'numeric', month: 'long' }) =>
  new Date(`${date}T12:00Z`).toLocaleDateString('en-GB', { timeZone: 'UTC', ...options });

const STATUS = { Booked: ['Booked', ''], Completed: ['Completed', 'good'], NoShow: ['Did not come', 'warn'], Cancelled: ['Cancelled', 'bad'] };
export const statusTag = (status) => html`<span class="tag ${STATUS[status][1]}">${STATUS[status][0]}</span>`;

// ---- Interface pieces ----

export function toast(message, bad = false) {
  const element = document.createElement('div');
  element.className = bad ? 'toast bad' : 'toast';
  element.textContent = message;
  document.getElementById('toasts').append(element);
  setTimeout(() => element.remove(), bad ? 6000 : 3500);
}

const dialog = document.getElementById('dialog');

export const closeDialog = () => dialog.close();

/**
 * Shows a dialog. With onSubmit it is a form: the values are passed in, the dialog closes on success
 * and the error is shown inside it on failure.
 */
export function openDialog({ title, body, submit, onSubmit, dismiss = 'Cancel', wide = false }) {
  dialog.className = wide ? 'wide' : '';
  setHtml(dialog, html`
    <form class="dialog-form">
      <h2>${title}</h2>
      ${body}
      <div class="error" role="alert"></div>
      <footer>
        <button type="button" data-close>${onSubmit ? dismiss : 'Close'}</button>
        ${onSubmit && html`<button class="primary">${submit}</button>`}
      </footer>
    </form>`);
  const form = dialog.querySelector('form');
  form.querySelector('[data-close]').onclick = closeDialog;
  form.onsubmit = async (event) => {
    event.preventDefault();
    if (!onSubmit) return closeDialog();
    const button = form.querySelector('button.primary');
    if (button.disabled) return;
    button.disabled = true;
    try {
      await onSubmit(Object.fromEntries(new FormData(form)), form);
      closeDialog();
    } catch (error) {
      form.querySelector('.error').textContent = error.message;
      button.disabled = false;
    }
  };
  if (!dialog.open) dialog.showModal();
  return form;
}

export const field = (label, name, attributes = html``) =>
  html`<label class="field">${label}<input name="${name}" ${attributes}></label>`;

/** Wraps a loader so that a slow, older response can never overwrite a newer one. */
export function latestOnly(load, show) {
  let current = 0;
  return async (...args) => {
    const mine = ++current;
    try {
      const result = await load(...args);
      if (mine === current) show(result);
    } catch (error) {
      if (mine === current) toast(error.message, true);
    }
  };
}
