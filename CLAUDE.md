# Working on this repository

Jellyfin plugin (C#, `Jellyfin.Plugin.NetworkPages/`) with a page for each TV network and streaming platform, links in the left menu and requests through Seerr. Targets **Jellyfin 12 / .NET 10 only**. See README.md.

## How it works

- Pages live on Jellyfin's own list route (`#/list?studioId=..&network=<key>`, or `type=nextup` when there is no studio; `networks=all` for all). `client.js` hides Jellyfin's list (`html.np-open`) and draws `<main id="np">` in the body, so back and the header keep working. Never change elements of Jellyfin's own page.
- `NetworkList` groups the library's studios into networks (`Known` holds names, aliases and colours). `PageSource` keeps each network's lists on disk, fetches one network once however many people ask, and serves the old list while it refreshes. A failed fetch must never count as fresh.
- `StreamingApi` (3 calls per platform per refresh) counts calls in a file and stops below the monthly limit. `SeerrSource`/`SeerrClient` take the key from this plugin's settings or from another plugin that has it.
- **Requests must carry the person's own Seerr user** (`X-API-User`). Without it Seerr requests as the owner. No matching user means no request.
- People with a rating limit or blocked content get library titles only, decided on the server.
- Library matching needs `ItemFields.ProviderIds` in `DtoOptions`; studio counts need `ItemCounts`.
- Everything from outside goes in with `textContent`; colours and logo addresses are checked on the server.
- `Category` maps each category to TMDB's genres (different for shows and movies) and to the library's genre names. `PageSource.BrowseAsync` keeps browsed pages in memory. Networks that aren't streaming services only have shows.
- **Section pages** (`&np-section=new|popular|featured|library` in the address, `sectionPage` in client.js, `Networks/{key}/Sections/{section}`): the choices are in the address as `np-` parameters, because Jellyfin's list reads `type` itself. Changing one uses `history.replaceState`, and `shown` is set first so nothing is drawn twice. A next page can repeat titles; the browser leaves them out.
- `PageSource.AddedAsync` keeps a month of what a platform added: up to 6 requests the first time someone opens it, then only what is newer, and only when `StreamingApi.CanSpare` says the month can take it. Titles carry their genres from either service (`Category.Has`).
- **Header of All Networks** (`allFeatured` in client.js, `GET NetworkPages/Featured`): `PageSource.AllAsync` answers with what is there and fetches the rest in the background, a few networks at a time and one gathering for everybody. Streaming services are only fetched while `CanSpare` allows it. `PageSource.Mix` picks one title per network by day. The header also stands in the header's tab, where `root` is null, and asks nothing until the tab is seen. Each `hero` has its own timer, and `swipe` moves its slides with the finger (pointer events; `touch-action: pan-y` leaves scrolling to the browser). It keeps touches from Jellyfin, whose home page changes tabs on a swipe.
- `LogoSource` looks logos up once through Seerr, in the background, and keeps only their addresses. It tries the network's ids on TMDB (`Known`'s `TmdbNetwork`, then `LogoIds`), its shows, the streaming services' app icons (shown in colour, `icon` in the answer) and TMDB's companies of the right country, and logs the networks that end up without. Raise `Round` when it searches more places. The browser loads them from TMDB. Don't put logos in this repository: they are the networks' trademarks.
- The settings page has tabs: Pages, Networks, Menu and header, Connections. Put a new setting on the tab it belongs to, inside a card. A wrong value opens its own tab on Save, so give fields `min`/`max`/`maxlength` or check them in the submit handler with `openTab`.
- **Home screen rows** (`homeRows` in client.js): one `.np-home` row right after KefinTweaks' `popularTVStudios` (older: `popularTVNetworks`), and after the networks row in Jellyfin Enhanced's Recommendations, which has no id and is recognized by its tiles (`WELL_KNOWN`). The originals are only hidden by the stylesheet, never changed. It runs straight from a MutationObserver, so it must change nothing when nothing differs. KefinTweaks' other studio rows also hold film companies: they stay, and `openFromCard` sends a click on a network to its page.
- **Header tab** (`HeaderTab.cs`): an entry in the settings of Tabs and Menus or of the original Custom Tabs (same assembly name; it only has `ContentHtml` and `Title`). Whether it's on is only kept there, so never store it here too. `headerTab` in client.js draws in its `.networkPagesTab`; the text in that element shows only while the pages are turned off, because client.css isn't loaded then.
- **Home Screen Sections** (`NetworkSection.cs`): registered by reflection at every start, as that plugin forgets it. The id is the class of the section's element, which client.css hides and `homeRows` puts our row after. `GetResults` answers for apps that draw the section themselves.
- Menu links carry `data-menu-section="Networks"`: the Tabs and Menus plugin puts them in a foldable section. Their picture is `img.np-mi` inside `.MuiListItemIcon-root`. Keep all three.
- In `configPage.html`, make Jellyfin's elements with `document.createElement(tag, 'is-name')`, and use the page's own `send()` rather than `ApiClient.ajax`, which breaks uploads and hides error messages.

## Test builds before pull requests

The maintainer tests every change on their own server **before** a PR is opened, through the beta catalog (no zip files):
1. Commit on the working branch and push. **Don't open a PR yet.**
2. Ask the maintainer, then push the same commit to `beta`. The workflow publishes `beta-<version>` and adds it to `manifest-beta.json` (KyleRobi Beta catalog). Tell them the version and what to test.
3. Open the PR only after they confirm it works.

Test builds are numbered `<latest release>.<100 + commit count>` (`0.1.0.<n>` before the first release).

## Testing

- Docker `jellyfin/jellyfin:latest` with the DLL in `/config/plugins/NetworkPages_<v>/`, and small stand-ins for Seerr and Streaming Availability. `NETWORKPAGES_TEST_STREAMING_URL` replaces the latter's address.
- Check both layouts (`localStorage.layout` = `desktop` and `desktop-legacy`), a phone, a Jellyfin with a base URL, someone with a rating limit, someone without a Seerr account, and each source being down.

## Releases

- v0.x are betas; v1.0.0 is the first production release.
- Releases happen after the PR is merged, from the latest `main`, with the **Publish release** button, only after asking the maintainer and getting a yes each time:
  `gh api -X POST repos/kylerobi/jellyfin-plugin-network-pages/actions/workflows/build.yml/dispatches -f ref=main -f 'inputs[release_version]=X.Y.Z' -f 'inputs[changelog]=What changed, for people updating'`
- Never delete or recreate a release after the workflow ran; never edit `manifest.json` by hand except to remove a broken entry or reword a changelog. A release's version can't be reused.
- After any beta or release, refresh the catalog: `gh api -X POST repos/kylerobi/jellyfin-plugin-repo/actions/workflows/update-catalog.yml/dispatches -f ref=main`.
- Changelogs are for users, in plain words (`Changelog:` lines in commit messages; `Changelog: none` to skip).

## Tabs and Menus notice

The settings page starts with a notice that asks for the Tabs and Menus plugin (`needsTabsAndMenus`). Every plugin of the catalog has the same block; its source is `docs/needs-tabs-and-menus.html` in jellyfin-plugin-tabs-and-menus. Change it there first, then copy it. A production release needs Tabs and Menus 2.1.0 or newer in the main catalog first, or its button finds nothing to install. Tabs and Menus lists this plugin's settings under its Dashboard item by the manifest's `owner`, so keep that.

The left menu's settings (`ShowInMenu`, `MenuTitle`, `MenuCount`, `MenuNested`) are always on this plugin's own page. Tabs and Menus only sets where the networks are in the menu and the order of the entries; the Left menu tab links there when it's installed (`findTabsAndMenus`).

The networks are nested under one item (`MenuNested`, `nest` in client.js), closed until someone opens it. It's below the libraries when Tabs and Menus is installed (`menuInLibraries`), otherwise below Home and Favorites. For Tabs and Menus' own version of it, the links carry `data-menu-section` (always `Networks`), `data-menu-title` (the heading), `data-menu-nested`, `data-menu-icon`, `data-menu-folded` and `data-menu-inside` (starts inside its Libraries section, from 2.3.0), and the item itself `data-menu-heading`. Folded links must not be `display: none`, or Tabs and Menus leaves them out.
