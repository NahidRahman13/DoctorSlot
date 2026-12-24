import {
  createContext, useCallback, useContext, useEffect, useId, useRef, useState,
  type ButtonHTMLAttributes, type FormEvent, type ReactNode,
} from 'react';
import type { AppointmentStatus } from './types';

// ---- Buttons and tags ----

const BUTTONS = {
  primary: 'bg-accent border-accent text-white hover:bg-accent-dark',
  plain: 'bg-white border-[#aeb0c8] hover:border-accent',
  danger: 'bg-white border-[#aeb0c8] text-bad hover:border-bad',
  link: 'border-transparent text-accent hover:underline px-2!',
};

export const buttonClass = (kind: keyof typeof BUTTONS = 'plain') =>
  `inline-flex min-h-10 items-center justify-center rounded-lg border px-4 font-semibold whitespace-nowrap disabled:opacity-50 ${BUTTONS[kind]}`;

export function Button({ kind, className = '', ...props }: ButtonHTMLAttributes<HTMLButtonElement> & { kind?: keyof typeof BUTTONS }) {
  return <button type="button" className={`${buttonClass(kind)} ${className}`} {...props} />;
}

const TAGS = {
  info: 'bg-accent-soft text-accent-dark',
  good: 'bg-good-soft text-good',
  warn: 'bg-warn-soft text-warn',
  bad: 'bg-bad-soft text-bad',
};

export function Tag({ tone, children }: { tone: keyof typeof TAGS; children: ReactNode }) {
  return <span className={`inline-block rounded px-2 py-0.5 text-sm font-semibold whitespace-nowrap ${TAGS[tone]}`}>{children}</span>;
}

const STATUS: Record<AppointmentStatus, [string, keyof typeof TAGS]> = {
  Booked: ['Booked', 'info'], Completed: ['Completed', 'good'], NoShow: ['Did not come', 'warn'], Cancelled: ['Cancelled', 'bad'],
};

export const StatusTag = ({ status }: { status: AppointmentStatus }) => <Tag tone={STATUS[status][1]}>{STATUS[status][0]}</Tag>;

// ---- Loading, error and empty states ----

export const ErrorText = ({ error }: { error: Error | null | undefined }) =>
  error ? <p role="alert" className="rounded-lg bg-bad-soft px-3 py-2 font-semibold text-bad">{error.message}</p> : null;

export const Empty = ({ children }: { children: ReactNode }) => <p className="px-4 py-10 text-center text-muted">{children}</p>;

/** What to show while there is no data yet. */
export function QueryState({ query }: { query: { error: Error | null; refetch: () => unknown } }) {
  if (!query.error) return <p role="status" className="px-4 py-10 text-center text-muted">Loading…</p>;
  return (
    <div className="grid justify-items-start gap-3 p-4">
      <ErrorText error={query.error} />
      <Button onClick={() => void query.refetch()}>Try again</Button>
    </div>
  );
}

// ---- Forms ----

export function Field({ label, children }: { label: string; children: ReactNode }) {
  return <label className="grid content-start gap-1 text-sm font-semibold *:text-base *:font-normal">{label}{children}</label>;
}

/** Reads a form's text fields by name. */
export const formValues = (event: FormEvent<HTMLFormElement>) => {
  event.preventDefault();
  return Object.fromEntries(new FormData(event.currentTarget)) as Record<string, string | undefined>;
};

// ---- Dialog ----

/** The browser's own <dialog>: it keeps the focus inside, closes on Escape and hides the page from screen readers. */
export function Dialog({ title, onClose, children }: { title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  useEffect(() => {
    const dialog = ref.current!;
    dialog.showModal();
    return () => dialog.close();
  }, []);
  return (
    <dialog ref={ref} aria-labelledby={titleId} onCancel={(event) => { event.preventDefault(); onClose(); }}
      className="max-h-[calc(100dvh-32px)] w-[min(620px,calc(100vw-24px))] rounded-xl p-6">
      <div className="grid gap-4">
        <h2 id={titleId}>{title}</h2>
        {children}
      </div>
    </dialog>
  );
}

// ---- Short messages in the corner ----

interface Toast { id: number; text: string; bad: boolean }
const ToastContext = createContext<(text: string, bad?: boolean) => void>(() => {});
export const useToast = () => useContext(ToastContext);

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([]);
  const nextId = useRef(0);
  const show = useCallback((text: string, bad = false) => {
    const id = nextId.current++;
    setToasts((all) => [...all, { id, text, bad }]);
    setTimeout(() => setToasts((all) => all.filter((t) => t.id !== id)), bad ? 6000 : 3500);
  }, []);
  return (
    <ToastContext value={show}>
      {children}
      <div role="status" className="fixed right-5 bottom-5 z-20 grid gap-2">
        {toasts.map((t) => (
          <p key={t.id} className={`max-w-sm rounded-lg px-4 py-3 text-white ${t.bad ? 'bg-bad' : 'bg-ink'}`}>{t.text}</p>
        ))}
      </div>
    </ToastContext>
  );
}
