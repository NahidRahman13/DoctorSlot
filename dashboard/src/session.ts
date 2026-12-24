import { useSyncExternalStore } from 'react';
import type { Session } from './types';

// The session lives outside React because api() needs the token too. Components read it with useSession().
const KEY = 'doctorslot.dashboard';
const listeners = new Set<() => void>();
let current = read();

function read(): Session | null {
  try {
    return JSON.parse(sessionStorage.getItem(KEY) ?? 'null') as Session | null;
  } catch {
    return null;
  }
}

export function getSession() {
  return current && new Date(current.expiresAt) > new Date() ? current : null;
}

export function setSession(session: Session | null) {
  current = session;
  if (session) sessionStorage.setItem(KEY, JSON.stringify(session));
  else sessionStorage.removeItem(KEY);
  listeners.forEach((notify) => notify());
}

function subscribe(notify: () => void) {
  listeners.add(notify);
  return () => { listeners.delete(notify); };
}

export const useSession = () => useSyncExternalStore(subscribe, getSession);
