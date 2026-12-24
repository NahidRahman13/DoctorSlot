import { useMutation } from '@tanstack/react-query';
import { api } from '../api';
import { useClinic } from '../clinic';
import { setSession } from '../session';
import type { Session } from '../types';
import { Button, ErrorText, Field, formValues } from '../ui';

export function LoginPage() {
  const { clinic } = useClinic();
  const signIn = useMutation({
    mutationFn: (values: object) => api<Session>('auth/login', 'POST', values),
    onSuccess: setSession,
  });
  return (
    <main className="mx-auto max-w-sm px-5 py-16">
      <form className="grid gap-4" onSubmit={(event) => signIn.mutate(formValues(event))}>
        <h1>{clinic.name} dashboard</h1>
        <Field label="Email"><input name="email" type="email" autoComplete="email" required /></Field>
        <Field label="Password"><input name="password" type="password" autoComplete="current-password" required /></Field>
        <ErrorText error={signIn.error} />
        <Button type="submit" kind="primary" disabled={signIn.isPending}>Sign in</Button>
      </form>
    </main>
  );
}
