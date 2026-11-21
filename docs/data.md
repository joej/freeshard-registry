# Open data

Player counts and uptime reported by servers registered with the Freeshard Server Registry
(https://registry.eveofdarkness.org/). Public domain: CC0 1.0 (see LICENSE). You may copy, change and republish it
without asking. Citing "Freeshard Server Registry, registry.eveofdarkness.org" is appreciated, not required.

## What "connected" means

`connected` is each server's own count of connected clients, sent in its heartbeats about every five minutes. It
includes characters at the login screen, staff and players running several clients. The registry does not check it.

## Files

| Path | Contents |
|---|---|
| `hourly/YYYY/YYYY-MM.csv.gz` | One row per series and hour |
| `daily/YYYY.csv.gz` | One row per series and day (UTC) |
| `weekly/YYYY.csv.gz` | One row per series and ISO week (Monday start), by the year the week starts in |
| `monthly/all.csv.gz` | One row per series and month |
| `totals/<period>/...` | The same periods summed over every server, private ones included |
| `series.csv` | What each series is |
| `events.csv` | Series starting and ending, and servers going up, down or away |
| `registry-outages.csv` | When the registry itself was down. Periods that overlap one are marked `registry_outage` |
| `ERRATA.csv` | Corrections to closed files. Closed files are never edited |
| `MANIFEST.csv` | Every file with its SHA-256, row count and when it was generated |
| `schema.json` | Column definitions |

All times are UTC, ISO 8601. Every figure is computed from the raw heartbeats, so medians and percentiles are
exact.

A file is **closed** once its period has ended and its figures can no longer change (a day after the month for
hourly files, a few days to two months for the others). A closed file is written once; its checksum in MANIFEST
never changes. Open files (the current month and year, and `monthly/all`) are rebuilt every night.

## Series and privacy

Rows are keyed by `series_id`:

- `srv_…`: a public or unlisted server, the same id as on the registry's site.
- `anon_…`: a private server. The id is random. Name, country, region, website and address are never published.

When a server switches between private and named, its series ends and a new one starts. Nothing in the data links
the two. Deleting a server blanks its name in `series.csv`; rows already published stay.

The data has nothing about players, no addresses and no websites.

## Where it is

- https://registry.eveofdarkness.org/data/registry/ (the only published copy; browse it, or fetch `MANIFEST.csv`
  first and download what changed)
- The Internet Archive's Wayback Machine, each month when it closes

For live status rather than history, use the read API: [api-v1.md](api-v1.md).
