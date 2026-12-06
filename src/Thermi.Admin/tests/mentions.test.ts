import { describe, expect, test } from 'vitest';
import { readMentions, type GitHubIssue, type HackerNewsHit } from '../worker/sources/mentions';
import { readStores, type AurAnswer, type GnomeAnswer } from '../worker/sources/stores';
import { recorded } from './answers';

describe('MentionsAndStoresAreReadFromTheirSites', () => {
  test('Hacker News, GitHub, the AUR and extensions.gnome.org', () => {
    const hits = recorded<{ hits: HackerNewsHit[] }>('hackernews').hits;
    const issues = recorded<{ items: GitHubIssue[] }>('github-issues').items;

    // Each mention is asked for under two names, so the same post comes back twice.
    const mentions = readMentions([...hits, ...hits], issues);
    const listed = readStores(recorded<AurAnswer>('aur-listed'), recorded<GnomeAnswer>('gnome-listed'), '2026-12-06');
    const missing = readStores(recorded<AurAnswer>('aur-missing'), null, '2026-12-06');

    const newest = mentions.latest.lists?.find((list) => list.title === 'Newest')?.items ?? [];
    expect(newest.map((item) => item.url)).toEqual([
      'https://github.com/a-maker/tamer-four/issues/125',
      'https://github.com/a-maker/widget-one/pull/1',
      'https://github.com/a-maker/shell-two/pull/8',
      'https://github.com/a-maker/editor-three/pull/2',
      'https://news.ycombinator.com/item?id=42885456',
      'https://news.ycombinator.com/item?id=42495070',
      'https://news.ycombinator.com/item?id=42495069',
      'https://news.ycombinator.com/item?id=41126716',
    ]);
    expect(newest[0]).toEqual({
      title: 'Prototype: LibreHardwareMonitor compiled with NativeAOT and called from Rust',
      url: 'https://github.com/a-maker/tamer-four/issues/125',
      detail: 'a-maker/tamer-four · 2026-12-05',
    });
    expect(newest[5]?.title).toBe('Comment on Modern hardware monitor with remote monitoring');
    expect(mentions.latest.lists?.find((list) => list.title === 'Search')?.items.map((item) => item.title)).toEqual(['Reddit', 'X', 'Bluesky']);
    expect(listed).toEqual({
      latest: {},
      counts: [
        { day: '2026-12-06', key: 'aur.votes', value: 372 },
        { day: '2026-12-06', key: 'aur.popularity', value: 3.459637 },
        { day: '2026-12-06', key: 'gnome.downloads', value: 131 },
      ],
    });
    expect(missing).toEqual({ latest: { note: 'Not listed on the AUR or extensions.gnome.org.' }, counts: [] });
  });
});
