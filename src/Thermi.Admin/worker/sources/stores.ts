import { dayOf } from '../days';
import type { Collected, Context, Count, Source } from '../env';
import { getJson } from './http';

const aurPackage = 'thermi-bin';
const gnomeExtension = 'thermi@claudiopi.github.io';

export interface AurAnswer {
  results: { Name: string; NumVotes: number; Popularity: number }[];
}

export interface GnomeAnswer {
  downloads: number;
}

/** Each store's counts today, or that it does not list thermi. */
export function readStores(aur: AurAnswer, gnome: GnomeAnswer | null, day: string): Collected {
  const listed = aur.results.find((each) => each.Name === aurPackage);
  const counts: Count[] = [
    ...(listed ? [{ day, key: 'aur.votes', value: listed.NumVotes }, { day, key: 'aur.popularity', value: listed.Popularity }] : []),
    ...(gnome ? [{ day, key: 'gnome.downloads', value: gnome.downloads }] : []),
  ];
  const missing = [...(listed ? [] : ['the AUR']), ...(gnome ? [] : ['extensions.gnome.org'])];
  return { latest: missing.length > 0 ? { note: `Not listed on ${missing.join(' or ')}.` } : {}, counts };
}

async function collect(context: Context): Promise<Collected> {
  const [aur, gnome] = await Promise.all([
    getJson<AurAnswer>(context, `https://aur.archlinux.org/rpc/v5/info?arg[]=${aurPackage}`),
    // extensions.gnome.org answers 404 for an extension it does not list.
    context
      .fetch(`https://extensions.gnome.org/extension-info/?uuid=${encodeURIComponent(gnomeExtension)}`, { headers: { 'User-Agent': 'thermi-admin' } })
      .then(async (answer) => {
        if (answer.status === 404) {
          return null;
        }
        if (!answer.ok) {
          throw new Error(`extensions.gnome.org answered ${answer.status}`);
        }
        return (await answer.json()) as GnomeAnswer;
      }),
  ]);
  return readStores(aur, gnome, dayOf(context.now));
}

export const stores: Source = { id: 'stores', collect };
