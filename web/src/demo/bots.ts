// The demo's five bot drivers: the page drives them while it is open, through the real driver
// endpoints with each driver's own token, so the dispatch board, the tracking page and the
// notifications all move as they would with a real fleet. Nothing here is part of the app.

import { api, botAccounts, type As } from '../lib/api';
import { step, TICK_MS } from '../lib/drive';
import type { DriverDay, Point } from '../lib/types';

interface Bot { as: As; name: string; at: Point | null; day: DriverDay | null; ticks: number; error: string | null }

const listeners = new Set<() => void>();
let bots: Bot[] = [];
let timer: number | null = null;
let paused = sessionStorage.getItem('dispatch.bots') === 'paused';

async function tick() {
  await Promise.all(bots.map(async (bot) => {
    try {
      // The day (the stops) every other tick is plenty; positions every tick.
      if (!bot.day || bot.ticks % 2 === 0) bot.day = await api<DriverDay>('/v1/driver', { as: bot.as });
      if (!bot.day.driver.onShift) return;
      bot.at ??= bot.day.driver.position ?? bot.day.depot.location;
      bot.at = await step(bot.as, bot.day, bot.at, true);
      bot.ticks++;
      bot.error = null;
    } catch (error) {
      bot.error = error instanceof Error ? error.message : 'failed';
      bot.day = null;
    }
  }));
  listeners.forEach((listener) => listener());
}

export const Bots = {
  start() {
    if (timer !== null) return;
    bots = botAccounts().map((account) => ({ as: { token: account.token }, name: account.name, at: null, day: null, ticks: 0, error: null }));
    if (!paused) timer = window.setInterval(tick, TICK_MS);
  },
  get paused() { return paused; },
  setPaused(value: boolean) {
    paused = value;
    sessionStorage.setItem('dispatch.bots', value ? 'paused' : 'running');
    if (value && timer !== null) { window.clearInterval(timer); timer = null; }
    if (!value && timer === null && bots.length > 0) timer = window.setInterval(tick, TICK_MS);
    listeners.forEach((listener) => listener());
  },
  states: () => bots.map((bot) => ({ name: bot.name, stops: bot.day?.stops.filter((s) => s.status === 'Assigned' || s.status === 'PickedUp').length ?? 0, error: bot.error })),
  subscribe(listener: () => void) {
    listeners.add(listener);
    return () => { listeners.delete(listener); };
  },
};
