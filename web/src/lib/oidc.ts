// Sign-in outside the demo: the authorization code flow with PKCE against the hosted provider that
// owns the accounts. The page gets an access token for the API and keeps it for this tab only.
// Set VITE_OIDC_AUTHORITY and VITE_OIDC_CLIENT_ID when building for a real provider; the defaults
// are the development Keycloak of compose.yaml (docker compose --profile sso up -d keycloak).

import { setSignedInToken } from './api';

const authority = (import.meta.env.VITE_OIDC_AUTHORITY as string | undefined) ?? 'http://localhost:8081/realms/dispatch';
const clientId = (import.meta.env.VITE_OIDC_CLIENT_ID as string | undefined) ?? 'dispatch-web';
const CALLBACK = '/signin-callback';
const STATE_KEY = 'dispatch.signin';

interface Metadata { authorization_endpoint: string; token_endpoint: string; end_session_endpoint?: string }

const metadata = async (): Promise<Metadata> => {
  const response = await fetch(`${authority}/.well-known/openid-configuration`);
  if (!response.ok) throw new Error('The sign-in provider did not answer.');
  return (await response.json()) as Metadata;
};

const base64Url = (bytes: ArrayBuffer | Uint8Array) =>
  btoa(String.fromCharCode(...new Uint8Array(bytes))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');

export async function signIn() {
  const { authorization_endpoint } = await metadata();
  const verifier = base64Url(crypto.getRandomValues(new Uint8Array(32)));
  const state = base64Url(crypto.getRandomValues(new Uint8Array(16)));
  sessionStorage.setItem(STATE_KEY, JSON.stringify({ verifier, state }));
  const challenge = base64Url(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier)));
  const url = new URL(authorization_endpoint);
  url.search = new URLSearchParams({
    client_id: clientId,
    response_type: 'code',
    scope: 'openid email profile',
    redirect_uri: location.origin + CALLBACK,
    code_challenge: challenge,
    code_challenge_method: 'S256',
    state,
  }).toString();
  location.assign(url.toString());
}

/** Finishes the sign-in on the callback page; true when a token was stored. */
export async function completeSignIn(): Promise<boolean> {
  if (location.pathname !== CALLBACK) return false;
  const params = new URLSearchParams(location.search);
  const saved = JSON.parse(sessionStorage.getItem(STATE_KEY) ?? 'null') as { verifier: string; state: string } | null;
  sessionStorage.removeItem(STATE_KEY);
  history.replaceState(null, '', '/');
  if (!saved || params.get('state') !== saved.state || !params.get('code')) return false;
  const { token_endpoint } = await metadata();
  const response = await fetch(token_endpoint, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({
      grant_type: 'authorization_code',
      client_id: clientId,
      code: params.get('code')!,
      redirect_uri: location.origin + CALLBACK,
      code_verifier: saved.verifier,
    }),
  });
  if (!response.ok) return false;
  setSignedInToken(((await response.json()) as { access_token: string }).access_token);
  return true;
}

export function signOut() {
  setSignedInToken(null);
  location.assign('/');
}
