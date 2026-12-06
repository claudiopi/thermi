import { accessKeys, allowed, type Keys } from './access';
import type { Env, Source } from './env';
import { runHour } from './runs';
import { github } from './sources/github';
import { landing } from './sources/landing';
import { mentions } from './sources/mentions';
import { stores } from './sources/stores';
import { updates } from './sources/updates';
import { Store } from './store';
import { summarize, summaryFrom } from './summary';

export const sources: Source[] = [github, landing, updates, mentions, stores];

// Only the owner's browser keeps anything; the page's own files are named by their hash, so they never change.
const noCache = 'private, no-store';
const security: Record<string, string> = {
  'Content-Security-Policy': "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'",
  'Referrer-Policy': 'no-referrer',
  'X-Content-Type-Options': 'nosniff',
};

function withHeaders(answer: Response, cache: string): Response {
  const headers = new Headers(answer.headers);
  headers.set('Cache-Control', cache);
  for (const [name, value] of Object.entries(security)) {
    headers.set(name, value);
  }
  return new Response(answer.body, { status: answer.status, headers });
}

export async function answer(request: Request, env: Env, keys: Keys, now: Date): Promise<Response> {
  if (!(await allowed(request, { team: env.ACCESS_TEAM, audience: env.ACCESS_AUD }, keys, now))) {
    return withHeaders(new Response('Forbidden', { status: 403 }), noCache);
  }
  const path = new URL(request.url).pathname;
  if (path === '/api/summary') {
    const store = new Store(env.DB);
    const [runs, counts] = await Promise.all([store.runs(), store.since(summaryFrom(now))]);
    return withHeaders(Response.json(summarize(now, runs, counts)), noCache);
  }
  const file = await env.ASSETS.fetch(request);
  return withHeaders(file, path.startsWith('/assets/') && file.ok ? 'private, max-age=31536000, immutable' : noCache);
}

export default {
  fetch: (request, env) => {
    const now = new Date();
    return answer(request, env, accessKeys(env.ACCESS_TEAM, fetch, now), now);
  },
  scheduled: (_controller, env, context) => {
    // Workers' fetch throws when called as a method of another object, as each source calls context.fetch.
    const unbound: typeof fetch = (input, init) => fetch(input, init);
    context.waitUntil(runHour(sources, new Store(env.DB), { env, now: new Date(), fetch: unbound }));
  },
} satisfies ExportedHandler<Env>;
