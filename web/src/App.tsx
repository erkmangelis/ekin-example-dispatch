import { useEffect, useState } from 'react';
import { api, demoVisit, signedInToken, startDemo } from './lib/api';
import { completeSignIn } from './lib/oidc';
import { navigate, usePath } from './lib/router';
import type { CompanyMe, Role } from './lib/types';
import { DispatchPage } from './app/DispatchPage';
import { DriverPage } from './app/DriverPage';
import { Shell } from './app/Shell';
import { ShopPage } from './app/ShopPage';
import { SignIn } from './app/SignIn';
import { TrackPage } from './app/TrackPage';
import { Bots } from './demo/bots';

type State = { kind: 'loading' } | { kind: 'signed-out' } | { kind: 'error'; message: string } | { kind: 'ready'; roles: Role[]; name: string | null };

const ORDER: Role[] = ['dispatcher', 'driver', 'shop'];

export function App() {
  const path = usePath();
  const [state, setState] = useState<State>({ kind: 'loading' });
  const tracking = path.startsWith('/track/');

  useEffect(() => {
    if (tracking) return;
    let live = true;
    (async () => {
      try {
        await completeSignIn();
        if (await startDemo()) {
          Bots.start();
          live && setState({ kind: 'ready', roles: ORDER, name: null });
          return;
        }
        if (!signedInToken()) { live && setState({ kind: 'signed-out' }); return; }
        const me = await api<CompanyMe>('/v1/me/company');
        const roles = ORDER.filter((role) => me.roles.some((item) => item.role === role));
        live && setState({ kind: 'ready', roles, name: me.name ?? me.email });
      } catch (error) {
        live && setState({ kind: 'error', message: error instanceof Error ? error.message : 'Something went wrong.' });
      }
    })();
    return () => { live = false; };
  }, [tracking]);

  const ready = state.kind === 'ready' ? state : null;
  const current = ready ? (ORDER.find((item) => path === `/${item === 'dispatcher' ? 'dispatch' : item}` && ready.roles.includes(item)) ?? ready.roles[0]) : undefined;
  useEffect(() => {
    if (current && path !== `/${current === 'dispatcher' ? 'dispatch' : current}`) navigate(`/${current === 'dispatcher' ? 'dispatch' : current}`, true);
  }, [current, path]);

  if (tracking) return <TrackPage code={decodeURIComponent(path.slice('/track/'.length))} />;
  if (state.kind === 'loading') return <div className="splash"><div className="spinner" aria-label="Loading" /></div>;
  if (state.kind === 'signed-out') return <SignIn />;
  if (state.kind === 'error') return <SignIn error={state.message} />;

  const role = current;
  if (!role) return <Shell roles={[]} name={state.name}><div className="empty page"><strong>You are signed in, but not part of the company yet</strong>Ask an admin to add your email to a depot as a dispatcher or driver, or as a shop.</div></Shell>;
  return (
    <Shell roles={state.roles} role={role} name={state.name ?? (demoVisit() ? undefined : null)}>
      {role === 'dispatcher' && <DispatchPage />}
      {role === 'driver' && <DriverPage />}
      {role === 'shop' && <ShopPage />}
    </Shell>
  );
}
