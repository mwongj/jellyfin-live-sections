# Live Sections

![Live Sections](assets/live-sections-logo.jpeg)

A Jellyfin plugin that turns Live TV channel groups into home rows for [Moonfin](https://github.com/Moonfin-Client/Moonfin-Core).

- **Events**, such as NFL or NBA games: the row shows only while something is on or starting soon, and hides when nothing is.
- **Always-on channels**, such as news or weather: the row shows what's on now, all day or only during the hours you choose.

A section can combine any number of channel groups. Selecting a card starts the channel.

## Requirements

- Jellyfin 12.4 or newer in the 12.x line
- An M3U tuner whose channels have a `group-title`, and guide data
- Moonfin on your devices, and its server plugin (Moonbase) if you want to set up everyone's home screen at once

## Install

1. In Jellyfin, open **Dashboard → Plugins → Manage Repositories** and add `https://raw.githubusercontent.com/mwongj/jellyfin-live-sections/main/manifest.json`.
2. Install **Live Sections** and restart Jellyfin.
3. Open **Live Sections** in the dashboard menu, add your sections, and save. **Preview** shows what a section contains now or at any time you pick.

Each section creates an empty collection of the same name. Leave it empty: the plugin supplies its contents.

## Show the rows in Moonfin

**For one user:** in Moonfin's home screen settings, turn on **Collections Rows**, then enable the section under home sections.

**For everyone:** in the Moonbase settings, open **User defaults**.

1. Set **Collections Rows** to on. It is off by default, and no section shows without it.
2. Add the sections to the home layout.
3. New users get this automatically. Applying it to existing users replaces the home layout they have now, so try it on one user first.

## Settings

Sections and their parts are collapsible. Point at a **?** in the settings page to see what a setting does.

| Setting | What it does |
| --- | --- |
| Channel groups | The groups in your playlist that the row draws from |
| Group not in the list? | Adds a group by name when it isn't in the playlist right now, such as a game group between events |
| Show this row | **When events air**, **Always**, or **During set hours** |
| Show events starting within | How early an upcoming event appears. It is marked "Upcoming:" and sorted after live ones |
| When an event runs past its guide end time | Keep it until its channel leaves the playlist, or remove it on time |
| Hours | Time ranges with days of the week. A range can run past midnight |
| Mark programs that are on now as LIVE | Shows a red LIVE label on the card in Moonfin. Needs Moonbase. People can turn it off with Moonfin's **Poster Labels** setting |
| Include channels that have no guide data | Shows such channels by name |
| Ignore programs whose title matches | A regular expression for placeholder programs, such as `^(No event\|Game complete)` |
| Time zone (General settings) | Applies to the hours of every section, for every user |
| Download the guide on every guide refresh (General settings) | Jellyfin otherwise reuses its copy for up to an hour, so new events can appear late |

A program with artwork is shown as itself. Without artwork, its channel's image is shown under the program's title.

## Good to know

- **Rows change only when Moonfin reloads them:** at launch, on the Home button, on pull-to-refresh, or after 10 minutes in the background. An ended game can stay visible until then.
- **Channels come and go only when Jellyfin refreshes the guide,** which is once a day by default. For events, run **Refresh Guide** more often under **Dashboard → Scheduled Tasks**, or trigger it when your playlist changes.
- Moonfin keeps labels while it is open. An event that goes from upcoming to live gets its LIVE label the next time the app looks up labels, or when it is reopened.
- Users need Live TV access, and parental and tag restrictions on channels apply.
- If Jellyfin restarts during an event that has run more than an hour over, the event can drop out of its row.

## Develop

Needs the .NET 10 SDK and Node.js.

```sh
dotnet test tests/Jellyfin.Plugin.LiveSections.Tests
dotnet build src/Jellyfin.Plugin.LiveSections -c Release
node tests/integration/run.mjs
```

The last command tests against disposable Jellyfin 12.4 containers. To use a portable Jellyfin instead of Docker, set `JELLYFIN_BIN` to its executable.

To release, push a tag such as `v1.0.0.0`. The workflow tests it, publishes the ZIP and updates `manifest.json`.

## License

GPL-3.0
