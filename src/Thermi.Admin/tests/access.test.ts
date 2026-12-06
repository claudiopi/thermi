import { readFileSync } from 'node:fs';
import { describe, expect, test } from 'vitest';
import type { Env } from '../worker/env';
import { answer } from '../worker/index';
import { testDatabase } from './d1';

const team = 'owner.cloudflareaccess.com';
const audience = 'the-dashboards-audience';
const now = new Date('2026-12-06T12:00:00Z');
const seconds = now.getTime() / 1000;

const algorithm = { name: 'RSASSA-PKCS1-v1_5', modulusLength: 2048, publicExponent: new Uint8Array([1, 0, 1]), hash: 'SHA-256' };
const accessKey = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
const strangerKey = await crypto.subtle.generateKey(algorithm, true, ['sign', 'verify']);
const published = [{ ...(await crypto.subtle.exportKey('jwk', accessKey.publicKey)), kid: 'access' }];

const base64 = (bytes: Uint8Array) => btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const part = (value: object) => base64(new TextEncoder().encode(JSON.stringify(value)));

async function token(key: CryptoKey, claims: object): Promise<string> {
  const signed = `${part({ alg: 'RS256', kid: 'access' })}.${part(claims)}`;
  const signature = new Uint8Array(await crypto.subtle.sign(algorithm, key, new TextEncoder().encode(signed)));
  return `${signed}.${base64(signature)}`;
}

const valid = { aud: [audience], iss: `https://${team}`, exp: seconds + 3600, nbf: seconds - 60 };

const env = {
  DB: testDatabase(),
  ASSETS: { fetch: async () => new Response('<!doctype html><title>thermi</title>', { headers: { 'Content-Type': 'text/html' } }) },
  ACCESS_TEAM: team,
  ACCESS_AUD: audience,
} as unknown as Env;

const rows: { kind: string; token: () => Promise<string | null>; answered: boolean }[] = [
  { kind: 'no token', token: async () => null, answered: false },
  { kind: 'signed by another key', token: () => token(strangerKey.privateKey, valid), answered: false },
  { kind: 'for another application', token: () => token(accessKey.privateKey, { ...valid, aud: ['another-application'] }), answered: false },
  { kind: 'expired', token: () => token(accessKey.privateKey, { ...valid, exp: seconds - 1 }), answered: false },
  { kind: 'not valid yet', token: () => token(accessKey.privateKey, { ...valid, nbf: seconds + 60 }), answered: false },
  { kind: 'from another team', token: () => token(accessKey.privateKey, { ...valid, iss: 'https://another.cloudflareaccess.com' }), answered: false },
  { kind: 'valid', token: () => token(accessKey.privateKey, valid), answered: true },
];

describe('OnlyTheOwnerOpensTheDashboard', () => {
  for (const row of rows) {
    test(`a token ${row.kind}`, async () => {
      const given = await row.token();
      // Access hands the token to the Worker in its header, and the browser's later requests carry it as a cookie.
      const page: Record<string, string> = given === null ? {} : { 'Cf-Access-Jwt-Assertion': given };
      const data: Record<string, string> = given === null ? {} : { Cookie: `theme=dark; CF_Authorization=${given}` };

      const answers = await Promise.all(
        (
          [
            ['/', page],
            ['/api/summary', data],
          ] as const
        ).map(([path, headers]) => answer(new Request(`https://admin.thermi.app${path}`, { headers }), env, async () => published, now)),
      );

      for (const each of answers) {
        expect(each.status).toBe(row.answered ? 200 : 403);
        expect(each.headers.get('Cache-Control')).toBe('private, no-store');
        expect(each.headers.get('Content-Security-Policy')).toMatch(/^default-src 'self';/);
      }
    });
  }

  test('the Worker has no other address', () => {
    const config = JSON.parse(readFileSync(new URL('../wrangler.jsonc', import.meta.url), 'utf8').replace(/^\s*\/\/.*$/gm, '')) as Record<string, unknown>;

    expect(config).toMatchObject({ workers_dev: false, preview_urls: false, routes: [{ pattern: 'admin.thermi.app', custom_domain: true }] });
  });
});
