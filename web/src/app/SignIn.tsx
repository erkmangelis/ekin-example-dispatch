import { useState } from 'react';
import { signIn } from '../lib/oidc';

export function SignIn({ error }: { error?: string }) {
  const [busy, setBusy] = useState(false);
  const [problem, setProblem] = useState(error);
  return (
    <div className="signin">
      <div className="signin-card">
        <img src="/favicon.svg" alt="" width="44" height="44" />
        <h1>Dispatch</h1>
        <p className="muted">Book parcels, give them to drivers and follow them to the door.</p>
        {problem && <p className="alert danger" role="alert">{problem}</p>}
        <button type="button" className="btn primary wide" disabled={busy} onClick={() => { setBusy(true); signIn().catch((e: Error) => { setProblem(e.message); setBusy(false); }); }}>
          Sign in
        </button>
        <p className="faint small">Your company's sign-in page opens. Dispatch never sees your password.</p>
      </div>
    </div>
  );
}
