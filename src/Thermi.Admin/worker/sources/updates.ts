import { addDays, dayOf } from '../days';
import type { Collected, Context, Count, Source } from '../env';
import { analytics, exists } from './http';

const server = 'https://updates.thermi.app';

// Only GETs from outside answered 200 under v1/: scanners asking for files the server never had get 404s, and the
// Worker's own checks of the channels come from Cloudflare, not an eyeball. The zone's requests give a path and a count,
// never an address or a user agent.
const query = `query($zone: String!, $day: Date!) { viewer { zones(filter: {zoneTag: $zone}) {
  httpRequestsAdaptiveGroups(limit: 1000, filter: {date: $day, clientRequestHTTPHost: "updates.thermi.app", edgeResponseStatus: 200,
    requestSource: "eyeball", clientRequestHTTPMethodName: "GET", clientRequestPath_like: "/v1/%"}) { count dimensions { clientRequestPath } } } } }`;

export interface UpdatesAnswer {
  viewer: { zones: { httpRequestsAdaptiveGroups: { count: number; dimensions: { clientRequestPath: string } }[] }[] };
}

/** What a path of the update server is: a channel's manifest, or a version's file, of Windows or the Mac. */
function kindOf(path: string): { key: string; version?: string } | null {
  const manifest = /^\/v1\/(macos\/)?(stable|beta)\.json$/.exec(path);
  if (manifest) {
    return { key: `checks.${manifest[1] ? 'macos' : 'windows'}` };
  }
  // A version's zips, and the machine MSIs a per-user install fetches to install for everyone; not the LGPL sources beside them.
  const file = /^\/v1\/(macos\/)?(?:zips\/([^/]+)\/[^/]+\.zip|msis\/([^/]+)\/[^/]+\.msi)$/.exec(path);
  const version = file?.[2] ?? file?.[3];
  return file && version ? { key: `downloads.${file[1] ? 'macos' : 'windows'}`, version } : null;
}

/** A day's checks of each platform's channels, and its downloads by version and platform. */
export function readUpdates(answer: UpdatesAnswer, day: string, channelsOn: boolean): Collected {
  const totals = new Map<string, number>([
    ['checks.windows', 0],
    ['checks.macos', 0],
  ]);
  const versions = new Map<string, { windows: number; macos: number }>();
  for (const group of answer.viewer.zones[0]?.httpRequestsAdaptiveGroups ?? []) {
    const kind = kindOf(group.dimensions.clientRequestPath);
    if (kind?.version === undefined) {
      if (kind) {
        totals.set(kind.key, (totals.get(kind.key) ?? 0) + group.count);
      }
      continue;
    }
    const row = versions.get(kind.version) ?? { windows: 0, macos: 0 };
    row[kind.key === 'downloads.macos' ? 'macos' : 'windows'] += group.count;
    versions.set(kind.version, row);
  }
  const counts: Count[] = [...totals].map(([key, value]) => ({ day, key, value }));
  const rows = [...versions].sort(([a], [b]) => b.localeCompare(a, 'en', { numeric: true })).map(([version, row]) => [version, row.windows, row.macos]);
  return {
    latest: {
      ...(channelsOn ? {} : { note: 'No update channel is on.' }),
      tables: [{ title: `Downloads on ${day}`, columns: ['Version', 'Windows', 'macOS'], rows }],
    },
    counts,
  };
}

async function collect(context: Context): Promise<Collected> {
  const day = addDays(dayOf(context.now), -1);
  const [answer, windows, macos] = await Promise.all([
    analytics<UpdatesAnswer>(context, query, { zone: context.env.ZONE_ID, day }),
    exists(context, `${server}/v1/stable.json`),
    exists(context, `${server}/v1/macos/stable.json`),
  ]);
  return readUpdates(answer, day, windows || macos);
}

export const updates: Source = { id: 'updates', collect };
