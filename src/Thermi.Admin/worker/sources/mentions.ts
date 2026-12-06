import { dayOf } from '../days';
import type { Collected, Context, Source } from '../env';
import type { LinkItem } from '../contract';
import { getJson } from './http';

const names = ['thermi.app', 'claudiopi/thermi'];
const shown = 30;

export interface HackerNewsHit {
  objectID: string;
  created_at: string;
  title?: string | null;
  story_title?: string | null;
}

export interface GitHubIssue {
  title: string;
  html_url: string;
  created_at: string;
  repository_url: string;
}

// Their APIs need an app of the owner's or a paid plan, so these are links to their own searches.
const searches: LinkItem[] = [
  { title: 'Reddit', url: 'https://www.reddit.com/search/?q=thermi&sort=new', detail: '' },
  { title: 'X', url: 'https://x.com/search?q=thermi.app&f=live', detail: '' },
  { title: 'Bluesky', url: 'https://bsky.app/search?q=thermi.app', detail: '' },
];

/** The posts and comments that name thermi, newest first, with none of thermi's own repository and none twice. */
export function readMentions(hackerNews: HackerNewsHit[], issues: GitHubIssue[]): Collected {
  const mentions = new Map<string, LinkItem & { at: string }>();
  for (const hit of hackerNews) {
    const url = `https://news.ycombinator.com/item?id=${hit.objectID}`;
    const title = hit.title ?? `Comment on ${hit.story_title ?? 'a story'}`;
    mentions.set(url, { title, url, detail: `Hacker News · ${dayOf(hit.created_at)}`, at: hit.created_at });
  }
  for (const issue of issues.filter((each) => !each.repository_url.endsWith('/repos/claudiopi/thermi'))) {
    const where = issue.repository_url.replace('https://api.github.com/repos/', '');
    mentions.set(issue.html_url, { title: issue.title, url: issue.html_url, detail: `${where} · ${dayOf(issue.created_at)}`, at: issue.created_at });
  }
  const items = [...mentions.values()]
    .sort((a, b) => b.at.localeCompare(a.at))
    .slice(0, shown)
    .map(({ at: _at, ...item }) => item);
  return {
    latest: { values: { mentions: mentions.size }, lists: [{ title: 'Newest', items }, { title: 'Search', items: searches }] },
    counts: [],
  };
}

async function collect(context: Context): Promise<Collected> {
  const token = context.env.GITHUB_TOKEN;
  const headers: Record<string, string> = token ? { Authorization: `Bearer ${token}` } : {};
  const answers = await Promise.all(
    names.map((name) =>
      Promise.all([
        getJson<{ hits: HackerNewsHit[] }>(
          context,
          `https://hn.algolia.com/api/v1/search_by_date?tags=(story,comment)&hitsPerPage=${shown}&query=${encodeURIComponent(`"${name}"`)}`,
        ),
        getJson<{ items: GitHubIssue[] }>(
          context,
          `https://api.github.com/search/issues?sort=created&order=desc&per_page=${shown}&q=${encodeURIComponent(`"${name}" -repo:claudiopi/thermi`)}`,
          headers,
        ),
      ]),
    ),
  );
  return readMentions(
    answers.flatMap(([hackerNews]) => hackerNews.hits),
    answers.flatMap(([, issues]) => issues.items),
  );
}

export const mentions: Source = { id: 'mentions', collect };
