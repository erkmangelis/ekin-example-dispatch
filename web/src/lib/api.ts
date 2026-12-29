// Every call to the API goes through here: the signed-in person's token, and problem responses
// turned into errors. In the demo, each sample account has a token of its own.

import type { DemoAccount, DemoVisit, Role } from './types';

const DEMO_KEY = 'dispatch.demo';
const TOKEN_KEY = 'dispatch.token';

export class ApiError extends Error {
  constructor(message: string, readonly status: number, readonly code?: string, readonly errors?: Record<string, string[]>) {
    super(message);
  }
}

function read<T>(key: string): T | null {
  try {
    const raw = sessionStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

let visit: DemoVisit | null = read<DemoVisit>(DEMO_KEY);
if (visit && new Date(visit.expiresAt).getTime() < Date.now()) {
  visit = null;
  sessionStorage.removeItem(DEMO_KEY);
}

/** The demo visit of this tab. sessionStorage is per tab, so a new tab gets a new depot. */
export const demoVisit = () => visit;

/** Asks for a depot of its own once per tab; false when the server is not a demo (404). */
export async function startDemo(force = false): Promise<boolean> {
  if (visit && !force) return true;
  const response = await fetch('/v1/demo/visits', { method: 'POST' });
  if (response.status === 404) return false;
  if (!response.ok) throw await toError(response);
  visit = (await response.json()) as DemoVisit;
  sessionStorage.setItem(DEMO_KEY, JSON.stringify(visit));
  return true;
}

export const demoAccount = (role: Role): DemoAccount | undefined => visit?.accounts.find((account) => account.role === role && !account.bot);

export const botAccounts = (): DemoAccount[] => visit?.accounts.filter((account) => account.bot) ?? [];

/** The token outside the demo, from the provider's sign-in. */
export const signedInToken = () => sessionStorage.getItem(TOKEN_KEY);

export function setSignedInToken(token: string | null) {
  if (token) sessionStorage.setItem(TOKEN_KEY, token);
  else sessionStorage.removeItem(TOKEN_KEY);
}

/** Which account a call is made as: a role of the demo visit, a token of its own, or the signed-in person. */
export type As = Role | { token: string } | undefined;

function tokenFor(as: As): string | null {
  if (typeof as === 'object') return as.token;
  if (as && visit) return demoAccount(as)?.token ?? null;
  return signedInToken();
}

export async function api<T>(path: string, options: { method?: string; body?: unknown; as?: As; anonymous?: boolean } = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };
  const token = options.anonymous ? null : tokenFor(options.as);
  if (token) headers.Authorization = `Bearer ${token}`;
  if (options.body !== undefined) headers['Content-Type'] = 'application/json';
  const response = await fetch(path, {
    method: options.method ?? (options.body === undefined ? 'GET' : 'POST'),
    headers,
    body: options.body === undefined ? undefined : JSON.stringify(options.body),
  });
  if (!response.ok) throw await toError(response);
  if (response.status === 204 || response.status === 202 && response.headers.get('content-length') === '0') return undefined as T;
  const type = response.headers.get('content-type') ?? '';
  return (type.includes('json') ? await response.json() : undefined) as T;
}

/** Downloads a file the API makes (a manifest PDF or CSV) with the caller's token. */
export async function download(path: string, name: string, as?: As) {
  const token = tokenFor(as);
  const response = await fetch(path, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
  if (!response.ok) throw await toError(response);
  const url = URL.createObjectURL(await response.blob());
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
  URL.revokeObjectURL(url);
}

async function toError(response: Response): Promise<ApiError> {
  try {
    const problem = await response.json();
    const errors = problem.errors as Record<string, string[]> | undefined;
    const first = errors ? Object.values(errors)[0]?.[0] : undefined;
    return new ApiError(first ?? problem.detail ?? problem.title ?? response.statusText, response.status, problem.code, errors);
  } catch {
    return new ApiError(response.status === 429 ? 'Too many requests. Wait a moment.' : response.statusText || 'Something went wrong.', response.status);
  }
}
