-- Each source's counts by day, and its last run: when it last worked, what it showed then, and the day it was counted.
CREATE TABLE counts (
  day TEXT NOT NULL,
  source TEXT NOT NULL,
  key TEXT NOT NULL,
  value REAL NOT NULL,
  PRIMARY KEY (source, key, day)
);

CREATE TABLE runs (
  source TEXT PRIMARY KEY,
  last_try TEXT NOT NULL,
  last_ok TEXT,
  error TEXT,
  counted_day TEXT,
  latest TEXT
);
