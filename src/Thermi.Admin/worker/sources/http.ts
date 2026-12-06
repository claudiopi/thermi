import type { Context } from '../env';

/** A GET whose answer must be a 200 of JSON; anything else fails the source that asked. */
export async function getJson<T>(context: Context, url: string, headers: Record<string, string> = {}): Promise<T> {
  const answer = await context.fetch(url, { headers: { 'User-Agent': 'thermi-admin', Accept: 'application/json', ...headers } });
  if (!answer.ok) {
    throw new Error(`${new URL(url).host} answered ${answer.status}`);
  }
  return (await answer.json()) as T;
}

/** Whether a GET finds the file, without failing the source when it does not. */
export async function exists(context: Context, url: string): Promise<boolean> {
  const answer = await context.fetch(url, { method: 'HEAD', headers: { 'User-Agent': 'thermi-admin' } });
  return answer.ok;
}

/** A query of Cloudflare's analytics, with the token that reads them alone. */
export async function analytics<T>(context: Context, query: string, variables: Record<string, unknown>): Promise<T> {
  const answer = await context.fetch('https://api.cloudflare.com/client/v4/graphql', {
    method: 'POST',
    headers: { Authorization: `Bearer ${context.env.CF_ANALYTICS_TOKEN}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({ query, variables }),
  });
  const body = (await answer.json()) as { data: T | null; errors: { message: string }[] | null };
  if (!answer.ok || body.errors?.length || body.data === null) {
    throw new Error(`Cloudflare's analytics answered ${answer.status}: ${body.errors?.[0]?.message ?? 'no data'}`);
  }
  return body.data;
}
