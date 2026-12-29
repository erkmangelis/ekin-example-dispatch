import type { ReactNode } from 'react';
import { demoAccount, demoVisit } from '../lib/api';
import { signOut } from '../lib/oidc';
import { linkHandler } from '../lib/router';
import type { Role } from '../lib/types';
import { EkinBar } from '../demo/EkinBar';
import { LogOut, Phone, Store, Truck } from '../ui/Icons';

const TABS: Record<Role, { path: string; label: string; icon: ReactNode; who: string }> = {
  dispatcher: { path: '/dispatch', label: 'Dispatch', icon: <Truck />, who: 'Dispatcher' },
  driver: { path: '/driver', label: 'Driver', icon: <Phone />, who: 'Driver' },
  shop: { path: '/shop', label: 'Shop', icon: <Store />, who: 'Shop' },
};

export function Shell({ roles, role, name, children }: { roles: Role[]; role?: Role; name?: string | null; children: ReactNode }) {
  const demo = demoVisit();
  const who = role && demo ? demoAccount(role)?.name : name;
  return (
    <div className="app">
      <EkinBar />
      <header className="topbar">
        <div className="topbar-inner">
          <a className="brand" href="/" onClick={linkHandler('/')}>
            <img src="/favicon.svg" alt="" width="26" height="26" />
            <span>Dispatch</span>
          </a>
          {roles.length > 1 && (
            <nav className="tabs" aria-label={demo ? 'Who you are' : 'Your places'}>
              {roles.map((item) => (
                <a key={item} href={TABS[item].path} onClick={linkHandler(TABS[item].path)} aria-current={item === role ? 'page' : undefined}>
                  {TABS[item].icon}<span>{TABS[item].label}</span>
                </a>
              ))}
            </nav>
          )}
          <div className="who">
            {who && <span className="who-name"><span className="faint">{role ? TABS[role].who : ''}</span> {who}</span>}
            {!demo && <button type="button" className="btn ghost small" onClick={signOut}><LogOut /> Sign out</button>}
          </div>
        </div>
      </header>
      <main>{children}</main>
    </div>
  );
}
