import { getSession, setSession } from './session';

export class ApiError extends Error {
  readonly status: number;
  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

/** Calls the .NET API and turns every failure into an ApiError with a message people can read. */
export async function api<T = void>(path: string, method = 'GET', body?: unknown): Promise<T> {
  const token = getSession()?.token;
  let response: Response;
  try {
    response = await fetch(`/api/${path}`, {
      method,
      headers: {
        ...(token && { Authorization: `Bearer ${token}` }),
        ...(body !== undefined && { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, 'Cannot reach the server. Check the connection and try again.');
  }

  if (response.status === 401 && token) {
    setSession(null); // The app reacts by showing the sign-in page.
    throw new ApiError(401, 'Your session has ended. Sign in again.');
  }
  if (!response.ok) throw new ApiError(response.status, await errorMessage(response));
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

async function errorMessage(response: Response) {
  if (response.status === 429) return 'Too many attempts. Wait a minute and try again.';
  const problem = await response.json().catch(() => null) as { detail?: string; errors?: Record<string, string[]> } | null;
  if (problem?.errors) return Object.values(problem.errors).flat().join(' ');
  return problem?.detail ?? `The request failed (${response.status}).`;
}
