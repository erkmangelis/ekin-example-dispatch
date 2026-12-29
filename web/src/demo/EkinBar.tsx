import { useState, useSyncExternalStore } from 'react';
import { demoVisit } from '../lib/api';
import { Dialog } from '../ui/Dialog';
import { Bot, Copy, External, Info, Refresh } from '../ui/Icons';
import { useToast } from '../ui/Toast';
import { Bots } from './bots';
import './ekin.css';

// Everything in this file is about the demo, not about dispatch. It is the only part of the page
// in Ekin's colours; the app itself has its own look.

const REPO = 'https://github.com/erkmangelis/ekin-example-dispatch';
const COMMAND = 'ek new Dispatch --auth oidc --db postgres --architecture modular --messaging rabbitmq --worker --geo --fulltext meilisearch --webhooks --notifications --grpc --documents --cache redis --monitoring --aspire --helm --agents claude';
const CONFIGURATOR = 'https://getekin.dev/new/?name=Dispatch&auth=oidc&db=postgres&architecture=modular&messaging=rabbitmq&worker=true&geo=true&fulltext=meilisearch&webhooks=true&notifications=true&grpc=true&documents=true&cache=redis&monitoring=true&aspire=true&helm=true&agents=claude';

const OPTIONS: [string, string][] = [
  ['--architecture modular', 'Two modules, Fleet and Parcels, that only talk through each other\'s contracts and events. A test fails the build if one reaches into the other.'],
  ['--messaging rabbitmq', 'Every parcel change is an integration event, saved in the same transaction as the change (outbox) and handled once (inbox). A saga watches each assignment and tells the dispatcher when nobody picks the parcel up.'],
  ['--geo', 'Depots, drivers and drop-offs are PostGIS points. "Nearest drivers" is a distance query in metres; every driver keeps a two-day trail.'],
  ['--fulltext meilisearch', 'The dispatcher finds parcels by code, recipient, street or shop, with typos forgiven, always within their own depot.'],
  ['--grpc', 'Drivers\' phones can stream positions over gRPC on its own port; the page uses the REST twin, as browsers cannot speak gRPC.'],
  ['--auth oidc', 'A hosted provider owns the accounts; the company adds people by email, and an account links itself on its first sign-in. The demo stands in for the provider.'],
  ['--notifications', 'A driver gets each new stop; the dispatcher hears about overdue pickups and shifts that end with parcels on board.'],
  ['--webhooks', 'A shop subscribes its store to its own parcels\' events, signed the Standard Webhooks way.'],
  ['--documents', 'Every driver\'s manifest as a PDF and a CSV, with formula cells defused.'],
  ['--cache redis', 'The tracking page reads through the shared cache, and every change of the parcel drops its entry.'],
  ['--worker', 'Hangfire jobs (trail trimming, erasing a trail on request) run in their own process.'],
  ['--monitoring, --aspire, --helm', 'Prometheus metrics and dashboards, a local AppHost, and a Helm chart CI installs on a kind cluster.'],
];

export function EkinBar() {
  const [hidden, setHidden] = useState(() => sessionStorage.getItem('dispatch.bar') === 'hidden');
  const [panel, setPanel] = useState<'about' | 'bots' | null>(null);
  const visit = demoVisit();

  const hide = (value: boolean) => {
    setHidden(value);
    sessionStorage.setItem('dispatch.bar', value ? 'hidden' : 'shown');
  };

  if (!visit) return null;

  return (
    <>
      {hidden ? (
        <button type="button" className="ekin-pill" onClick={() => hide(false)} aria-label="Show the Ekin example bar">
          <img src="/ekin-mark.svg" alt="" width="18" height="18" /> Ekin example
        </button>
      ) : (
        <div className="ekin-bar" role="region" aria-label="About this example">
          <div className="ekin-bar-inner">
            <img src="/ekin-mark.svg" alt="" width="22" height="22" />
            <p className="ekin-bar-text">
              <strong>Example app made with Ekin.</strong>{' '}
              <span className="ekin-bar-sub">A depot of your own: be the dispatcher, a driver or a shop with the tabs below. Close the tab and it starts fresh.</span>
            </p>
            <div className="ekin-bar-actions">
              <button type="button" className="ekin-btn" onClick={() => setPanel('bots')}>
                <Bot /> <span>Drivers</span>
              </button>
              <button type="button" className="ekin-btn strong" onClick={() => setPanel('about')}>
                <Info /> <span>How it's built</span>
              </button>
              <button type="button" className="ekin-btn icon" onClick={() => hide(true)} aria-label="Hide this bar">×</button>
            </div>
          </div>
        </div>
      )}
      {panel === 'about' && <About onClose={() => setPanel(null)} />}
      {panel === 'bots' && <BotsPanel onClose={() => setPanel(null)} />}
    </>
  );
}

function About({ onClose }: { onClose: () => void }) {
  const toast = useToast();
  const visit = demoVisit();
  return (
    <Dialog title="How this app is built" onClose={onClose} drawer>
      <div className="stack ekin-about" style={{ '--gap': '22px' } as React.CSSProperties}>
        <p>
          Same-day courier dispatch for a small delivery company: shops book parcels, a dispatcher gives them to drivers, drivers report
          where they are, and recipients follow their parcel on a map. It was generated with <strong>Ekin 1.5.0</strong>, then the fleet and
          parcels modules, the dispatch board, the driver's phone, the tracking page and this demo were written on top.
        </p>

        <section className="stack">
          <h3>The command</h3>
          <div className="ekin-code">
            <code>{COMMAND}</code>
            <button type="button" className="btn ghost icon-btn" aria-label="Copy the command" onClick={() => navigator.clipboard.writeText(COMMAND).then(() => toast('Command copied'))}>
              <Copy />
            </button>
          </div>
        </section>

        <section className="stack">
          <h3>Why these options</h3>
          <dl className="ekin-options">
            {OPTIONS.map(([option, why]) => (
              <div key={option}>
                <dt><code>{option}</code></dt>
                <dd>{why}</dd>
              </div>
            ))}
          </dl>
        </section>

        <section className="stack">
          <h3>Try it yourself</h3>
          <div className="stack" style={{ '--gap': '8px' } as React.CSSProperties}>
            <a className="btn primary" href={CONFIGURATOR} target="_blank" rel="noopener noreferrer">Open this setup in the configurator <External /></a>
            <a className="btn" href={REPO} target="_blank" rel="noopener noreferrer">Source code <External /></a>
            <a className="btn" href={`${REPO}/blob/main/docs/findings.md`} target="_blank" rel="noopener noreferrer">What fit, and what didn't <External /></a>
          </div>
        </section>

        <section className="stack small muted">
          <h3>Demo only</h3>
          <p>
            Each tab gets a depot of its own with the sample company, removed {visit ? `at ${new Date(visit.expiresAt).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit' })}` : 'after two hours'}.
            Instead of a hosted sign-in provider, the demo signs tokens itself, and the API checks them exactly as it would a real provider's.
            Five drivers are played by this page while it is open. None of this is part of the app itself.
          </p>
          <button type="button" className="btn small" onClick={() => { sessionStorage.clear(); location.assign('/'); }}>
            <Refresh /> Start again with fresh data
          </button>
        </section>
      </div>
    </Dialog>
  );
}

function BotsPanel({ onClose }: { onClose: () => void }) {
  const snapshot = useSyncExternalStore(Bots.subscribe, () => `${Bots.paused}|${Bots.states().map((s) => `${s.stops}:${s.error}`).join('|')}`);
  void snapshot;
  return (
    <Dialog title="Simulated drivers" onClose={onClose} drawer>
      <div className="stack" style={{ '--gap': '16px' } as React.CSSProperties}>
        <p className="small muted">
          This page plays five of the six drivers. Every few seconds each reports its position to <code>POST /v1/driver/position</code> with
          its own token, drives to its next stop, and picks up or delivers when it gets there. Give them parcels on the Dispatch tab and watch.
          The sixth driver, Sam Jansen, is yours on the Driver tab.
        </p>
        <ul className="ekin-devices">
          {Bots.states().map((state) => (
            <li key={state.name}>
              <div className="row spread">
                <strong>{state.name}</strong>
                <span className="faint small">{state.error ? state.error : `${state.stops} open stops`}</span>
              </div>
            </li>
          ))}
        </ul>
        <button type="button" className="btn" onClick={() => Bots.setPaused(!Bots.paused)}>{Bots.paused ? 'Let them drive' : 'Pause them'}</button>
      </div>
    </Dialog>
  );
}
