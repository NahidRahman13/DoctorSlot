import { api, clinic, closeDialog, html, loadClinic, role, session, setHtml } from './core.js';
import { appointmentsPage, doctorPage, homePage } from './patient.js';
import { deskPage } from './desk.js';
import { adminPage } from './admin.js';

const top = document.getElementById('top');
const page = document.getElementById('page');
const START = { Doctor: '/desk', Admin: '/admin' }; // Where each role lands after signing in.

// Address after the # -> page. The bracketed parts are passed to the page.
const routes = [
  [/^\/?$/, 'Doctors', homePage],
  [/^\/doctor\/(\d+)$/, 'Doctor', doctorPage],
  [/^\/appointments$/, 'My appointments', appointmentsPage, 'Patient'],
  [/^\/desk(?:\/(\w+))?$/, 'My desk', deskPage, 'Doctor'],
  [/^\/admin(?:\/(\w+))?$/, 'Admin', adminPage, 'Admin'],
  [/^\/(login|register)$/, 'Sign in', accountPage],
];

const path = () => location.hash.slice(1).split('?')[0] || '/';

function drawHeader() {
  const link = (address, label) =>
    html`<a href="#${address}" ${(address === '/' ? path() === '/' : path().startsWith(address)) && html`aria-current="page"`}>${label}</a>`;
  setHtml(top, html`<div class="bar">
    <a class="wordmark" href="#/"><img src="/favicon.svg" alt="">${clinic.name}</a>
    <nav aria-label="Main">${link('/', 'Doctors')}
      ${role() === 'Patient' && link('/appointments', 'My appointments')}
      ${role() === 'Doctor' && link('/desk', 'My desk')}
      ${role() === 'Admin' && link('/admin', 'Admin')}
      ${role() ? html`<button class="link" id="sign-out">Sign out</button>` : link('/login', 'Sign in')}
    </nav></div>`);
  const signOut = top.querySelector('#sign-out');
  if (signOut) signOut.onclick = () => { session.clear(); if (path() === '/') show(); else location.hash = '/'; };
}

/** Sign in and register share one form. `next` brings people back to where they were. */
function accountPage(main, mode) {
  const next = new URLSearchParams(location.hash.split('?')[1]).get('next');
  const query = next ? `?next=${encodeURIComponent(next)}` : '';
  const register = mode === 'register';
  setHtml(main, html`<form class="narrow stack">
    <h1>${register ? 'Create a patient account' : 'Sign in'}</h1>
    ${register && html`<label class="field">Full name<input name="fullName" autocomplete="name" required minlength="2" maxlength="100"></label>
      <label class="field">Mobile number<input name="phone" type="tel" autocomplete="tel" required placeholder="01712345678"
        pattern="(\\+?88)?01[3-9][0-9]{8}" title="A Bangladeshi mobile number, such as 01712345678"></label>`}
    <label class="field">Email<input name="email" type="email" autocomplete="email" required maxlength="200"></label>
    <label class="field">Password${register && ' (8 or more characters)'}<input name="password" type="password" required maxlength="100"
      autocomplete="${register ? 'new-password' : 'current-password'}" ${register && html`minlength="8"`}></label>
    <div class="error" role="alert"></div>
    <button class="primary">${register ? 'Create account' : 'Sign in'}</button>
    <p class="muted">${register ? html`Already have an account? <a href="#/login${query}">Sign in</a>`
      : html`New patient? <a href="#/register${query}">Create an account</a>`}</p></form>`);
  const form = main.querySelector('form');
  form.onsubmit = async (event) => {
    event.preventDefault();
    const button = form.querySelector('button');
    button.disabled = true;
    try {
      session.set(await api(`auth/${mode}`, { method: 'POST', body: Object.fromEntries(new FormData(form)) }));
      location.hash = next?.startsWith('/') ? next : START[role()] ?? '/';
    } catch (error) {
      form.querySelector('.error').textContent = error.message;
      button.disabled = false;
    }
  };
}

async function show() {
  closeDialog();
  drawHeader();
  const current = path();
  const route = routes.find(([pattern]) => pattern.test(current));
  if (!route) return setHtml(page, html`<p class="empty">This page does not exist.<br><a class="button" href="#/">See our doctors</a></p>`);

  const [pattern, title, draw, access] = route;
  if (access && !role()) {
    location.replace(`#/login?next=${encodeURIComponent(current)}`);
    return;
  }
  if (access && role() !== access) return setHtml(page, html`<p class="empty">Your account cannot open this page.</p>`);

  document.title = `${title} | ${clinic.name}`;
  // A new element per visit: a slow, older page can then never draw over a newer one.
  const main = document.createElement('div');
  page.replaceChildren(main);
  window.scrollTo(0, 0);
  try {
    await draw(main, ...pattern.exec(current).slice(1));
  } catch (error) {
    setHtml(main, html`<p class="error">${error.message}</p>`);
  }
}

window.addEventListener('hashchange', show);
window.addEventListener('signed-out', () => { location.hash = `/login?next=${encodeURIComponent(path())}`; });
try {
  await loadClinic();
  await show();
} catch (error) {
  setHtml(page, html`<p class="error">${error.message}</p>`);
}
