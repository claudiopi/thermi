// Cloudflare Access signs in the owner before a request reaches the Worker; the Worker still checks Access's token on
// every request, so a route that skips Access, or one added by mistake, answers nothing.

export interface AccessApp {
  team: string;
  audience: string;
}

/** Access's public keys, as its certs endpoint gives them. */
export type Keys = () => Promise<JsonWebKey[]>;

interface Claims {
  aud?: string | string[];
  iss?: string;
  exp?: number;
  nbf?: number;
}

// Access rotates its keys every six weeks and serves the next beside the current, so an hour's copy is always good.
const keysFor = 60 * 60 * 1000;
let kept: { team: string; until: number; keys: JsonWebKey[] } | null = null;

export function accessKeys(team: string, fetcher: typeof fetch, now: Date): Keys {
  return async () => {
    if (kept?.team === team && kept.until > now.getTime()) {
      return kept.keys;
    }
    const answer = await fetcher(`https://${team}/cdn-cgi/access/certs`);
    if (!answer.ok) {
      throw new Error(`Access's keys answered ${answer.status}`);
    }
    const keys = ((await answer.json()) as { keys: JsonWebKey[] }).keys;
    kept = { team, until: now.getTime() + keysFor, keys };
    return keys;
  };
}

function tokenOf(request: Request): string | null {
  const header = request.headers.get('Cf-Access-Jwt-Assertion');
  if (header) {
    return header;
  }
  const cookie = request.headers.get('Cookie') ?? '';
  return /(?:^|;\s*)CF_Authorization=([^;]+)/.exec(cookie)?.[1] ?? null;
}

function decode(part: string): Uint8Array<ArrayBuffer> {
  const base64 = part.replace(/-/g, '+').replace(/_/g, '/');
  return Uint8Array.from(atob(base64 + '='.repeat((4 - (base64.length % 4)) % 4)), (char) => char.charCodeAt(0));
}

function json<T>(part: string): T {
  return JSON.parse(new TextDecoder().decode(decode(part))) as T;
}

async function signedBy(keys: JsonWebKey[], kid: string, signed: string, signature: string): Promise<boolean> {
  const key = keys.find((each) => (each as { kid?: string }).kid === kid);
  if (key === undefined) {
    return false;
  }
  const algorithm = { name: 'RSASSA-PKCS1-v1_5', hash: 'SHA-256' };
  const imported = await crypto.subtle.importKey('jwk', key, algorithm, false, ['verify']);
  return crypto.subtle.verify(algorithm, imported, decode(signature), new TextEncoder().encode(signed));
}

/** Whether the request carries a token Access signed for this application, valid now. */
export async function allowed(request: Request, app: AccessApp, keys: Keys, now: Date): Promise<boolean> {
  const parts = tokenOf(request)?.split('.') ?? [];
  const [header, payload, signature] = parts;
  // A secret left unset would match a token that lacks the claim: refuse everything instead.
  if (!app.team || !app.audience || parts.length !== 3 || header === undefined || payload === undefined || signature === undefined) {
    return false;
  }
  try {
    const head = json<{ alg?: string; kid?: string }>(header);
    if (head.alg !== 'RS256' || head.kid === undefined || !(await signedBy(await keys(), head.kid, `${header}.${payload}`, signature))) {
      return false;
    }
    const claims = json<Claims>(payload);
    const seconds = now.getTime() / 1000;
    const audiences = Array.isArray(claims.aud) ? claims.aud : [claims.aud];
    return (
      audiences.includes(app.audience) &&
      claims.iss === `https://${app.team}` &&
      claims.exp !== undefined &&
      claims.exp > seconds &&
      (claims.nbf === undefined || claims.nbf <= seconds)
    );
  } catch {
    return false;
  }
}
