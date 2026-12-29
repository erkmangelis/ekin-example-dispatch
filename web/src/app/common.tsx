import { useEffect, useRef, useState } from 'react';
import { STATUS_SHORT, time } from '../lib/format';
import type { Status, TimelineEntry } from '../lib/types';

export function StatusBadge({ status }: { status: Status }) {
  return <span className={`badge status-${status}`}>{STATUS_SHORT[status]}</span>;
}

export function Timeline({ entries }: { entries: TimelineEntry[] }) {
  return (
    <ol className="timeline">
      {entries.map((entry, index) => (
        <li key={index} className={`status-${entry.status}`}>
          <span className="timeline-dot" aria-hidden="true" />
          <div>
            <strong>{STATUS_SHORT[entry.status]}</strong> <span className="faint small">{time(entry.at)}</span>
            {entry.detail && <div className="small muted">{entry.detail}</div>}
          </div>
        </li>
      ))}
    </ol>
  );
}

/** Calls load now and every `ms` while the page is visible; returns the latest value and a reload. */
export function usePolling<T>(load: () => Promise<T>, ms: number, deps: unknown[] = []): [T | null, () => void, string | null] {
  const [value, setValue] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const loader = useRef(load);
  loader.current = load;
  const [nonce, setNonce] = useState(0);

  useEffect(() => {
    let live = true;
    const run = () => {
      if (document.hidden) return;
      loader.current().then((result) => { if (live) { setValue(result); setError(null); } }, (e: Error) => live && setError(e.message));
    };
    run();
    const timer = window.setInterval(run, ms);
    return () => { live = false; window.clearInterval(timer); };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [ms, nonce, ...deps]);

  return [value, () => setNonce((n) => n + 1), error];
}

export const initials = (name: string) => name.split(/\s+/).map((part) => part[0]).filter(Boolean).join('').slice(0, 2).toUpperCase();

const decode = (text: string) => new DOMParser().parseFromString(text, 'text/html').documentElement.textContent ?? '';

/** A search snippet: the server escapes the text and marks the matches with <mark>; shown as text, never as HTML. */
export function Snippet({ html }: { html: string }) {
  const parts = html.split(/<mark>(.*?)<\/mark>/g);
  return <>{parts.map((part, index) => (index % 2 === 1 ? <mark key={index}>{decode(part)}</mark> : <span key={index}>{decode(part)}</span>))}</>;
}
