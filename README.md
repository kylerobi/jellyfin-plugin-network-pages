# Network Pages

A Jellyfin plugin that gives each TV network and streaming platform its own page: Netflix, HBO Max, AMC and so on.

- **Left menu:** one item that opens to show all networks and the five most popular ones (or a list below a heading). You choose how many and in which order.
- **Header:** a tab next to Home and Favorites that shows all networks, through [Tabs and Menus](https://github.com/kylerobi/jellyfin-plugin-tabs-and-menus) or [Custom Tabs](https://github.com/IAmParadox27/jellyfin-plugin-custom-tabs). Off until you turn it on.
- **A page for each network:** what's featured (swipe through it on a phone or tablet), new and popular there, then everything you have from it. A bar at the top switches to another network.
- **All networks on one page:** with a header of featured titles from up to ten networks, one of each. Every day it's the turn of other networks and titles.
- **Every section opens:** Featured, New, Popular and your library each have a page of their own with more titles. Filter them by shows or movies, category, period and whether you have them, and sort them.
- **Categories:** Comedy, Drama, Horror and more on each page, sorted by popularity, date or rating.
- **Requests:** titles you don't have are marked with a plus. Pick one to read about it and request it (movies, or the seasons you choose) through Seerr, without leaving the page.
- **Home screen:** with [KefinTweaks](https://github.com/ranaldsgift/KefinTweaks) or [Jellyfin Enhanced](https://github.com/n00bcodr/Jellyfin-Enhanced), a row that opens these pages takes the place of their own row of networks. You can turn it off for each. With [Home Screen Sections](https://github.com/IAmParadox27/jellyfin-plugin-home-sections), **Networks** is one of the sections you can add.
- **Your look:** the network's colour or your theme's, posters or wide pictures, your own names, colours and logos, and the order of the networks and the rows.

![A network's page](docs/screenshots/1-network-page.png)
![New and popular](docs/screenshots/2-new-and-popular.png)
![Everything new, with filters](docs/screenshots/6-new.png)
![Requesting seasons](docs/screenshots/3-request.png)
![A category](docs/screenshots/5-category.png)
![All networks](docs/screenshots/4-all-networks.png)

In the left menu:

<img src="docs/screenshots/7-left-menu.png" alt="The networks in the left menu" width="420">

As a tab in the header:

![All networks in a tab of the header](docs/screenshots/10-header-tab.jpg)

On the home screen, in place of KefinTweaks' network row:

![The networks on the home screen](docs/screenshots/9-home-screen.png)

## Requirements

- Jellyfin 12.
- Optional: [Seerr](https://github.com/seerr-team/seerr), for requests and for the lists of TV networks.
- Optional: a free [Streaming Availability](https://developers.movieofthenight.com/) API key, for what each platform really added and its own top list.

Without either, the pages show titles from your library only.

**Tabs and Menus:** Network Pages is meant to run together with [Tabs and Menus](https://github.com/kylerobi/jellyfin-plugin-tabs-and-menus), which gives the networks their own section in the left menu, inside **Libraries** until you move it, and keeps this plugin's settings under one item in the Dashboard's menu. If that plugin is missing, the settings page offers to install it; if you still have Custom Tabs, it offers to replace it and keeps your tabs and settings. Network Pages works without it too.

## Install

1. In Jellyfin, open **Dashboard → Plugins → Manage Repositories** and add `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest.json`.
2. Install **Network Pages** from the catalog and restart Jellyfin.
3. Open **Dashboard → Plugins → Network Pages**. On the **Connections** tab, choose where the Seerr address and key come from (another plugin that has them, or type them), enter the Streaming Availability key, and press the test buttons.
4. Reload Jellyfin in the browser.

## Settings

![The settings page](docs/screenshots/8-settings.png)

| Tab | What you set there |
| --- | --- |
| Pages | Which rows a page has and their order, the colours, posters or wide pictures, whether titles outside the library are shown, and whether people can request them. With KefinTweaks or Jellyfin Enhanced, also whether their network rows on the home screen are replaced. With Home Screen Sections, a button to its settings |
| Networks | Which networks have a page, their order, and each one's name, colour and logo |
| Menu and header | Whether the networks are in the menu, the heading, how many, and whether they open from one entry. With Tabs and Menus installed, a button opens the place where you move them. Also the tab in the header |
| Connections | Seerr, the Streaming Availability key and its monthly limit, and the country, each with a test button where it helps |

### A tab in the header

Tick **Show networks as a tab in the header** on the **Menu and header** tab and save. The tab is then one of the tabs in Tabs and Menus or Custom Tabs, where you change its name, icon and place. Deleting it there is the same as clearing the box here.

### A section in Home Screen Sections

Open Home Screen Sections in the Dashboard, turn on **Networks** under **Section Settings**, and save. It has the heading of the left menu, and picks up a new heading after Jellyfin restarts.

## Where the titles come from

| Row | With a Streaming Availability key | With Seerr only | With neither |
| --- | --- | --- | --- |
| New (only what is already out) | What the platform added lately, with dates and new seasons | Newest releases on that platform or network | Newest in your library |
| Popular | The platform's own top list (Netflix, Prime Video, Disney+, Apple TV+, HBO Max, Crunchyroll) | Most popular on TMDB for that platform or network | Best rated in your library |
| Featured | The biggest of the new and popular titles | The same | Picked from your library |

No platform publishes what it features on its own front page, so **Featured** is a pick from the other two rows. The header of the All Networks page takes its titles from there. For it, networks nobody opened lately are fetched in the background, within the monthly limit. You can turn it off under **Pages**.

A section's own page goes further than its row. **New** has everything the platform added in the last month, or anything by release date. **Popular** and **Featured** start with the same list as the row and go on with TMDB's most popular titles there (for Featured, from the last two years).

**Categories** and the networks' **logos** come from TMDB through Seerr. A network without a logo there gets its app's icon, if it has one, and otherwise its name. Without Seerr, categories only list your library and a network without a logo in your library shows its name.

Answers are kept on the server and refreshed about once a day. The month of new titles is only fetched for platforms whose New page someone opens, and only while there are enough requests left for the rest of the month. The plugin counts its requests to Streaming Availability and stops before your plan's monthly limit.

## Privacy and security

- API keys stay on the server. They never reach the browser of someone who isn't an administrator, and never the log.
- Only signed-in people can open the pages, and each person only sees library titles they have access to.
- Requests are made as the person's own Seerr user, so their limits and your approval rules apply. People without a Seerr account can't request.
- People with a parental rating limit, blocked or allowed tags, or blocked unrated items never see titles that aren't in the library. Not having access to every library doesn't count as a limit, so give children's accounts a rating limit.
- The plugin asks Streaming Availability and Seerr about networks and titles only. It sends them nothing about who is watching. Pictures of titles you don't have are loaded by the browser from TMDB or Streaming Availability.

## Good to know

- The pages work in Jellyfin's web client and in apps that use it. Apps with their own screens, such as most TV apps, don't show them.
- About 60 well-known networks and platforms are listed from the start, once Seerr or a Streaming Availability key is set up. You can switch that off, so only networks you have shows from are listed.
- Any other network appears once your library has enough shows from it (you choose how many). Each one can also be shown or hidden by hand.
- Networks come from the studio of each show, so libraries without metadata have none.

## Compatibility

- **Required:** Jellyfin 12 or newer. No other plugin.
- **Works best with:** Tabs and Menus 2.3.0 or newer. Before 2.3.0, an edited left menu starts with the networks below Home instead of inside Libraries. Before 2.2.0, a heading you change here doesn't reach a left menu that was edited there.
- **Tested with:** Jellyfin 12.4 in Docker, in the new and the classic layout and on a phone screen, alone and together with Tabs and Menus, Jellyfin Enhanced and KefinTweaks, with a library of 1,600 shows and 3,000 movies. The header tab with Tabs and Menus 2.2.0 and with Custom Tabs, and the home screen section with Home Screen Sections 3.0, both built from their source for Jellyfin 12. Seerr and Streaming Availability were stand-ins in these tests.
- **Not tested:** right-to-left languages, and TV apps that show Jellyfin's web client.

## Troubleshooting

- **A row says "New releases" instead of "New on ...":** Streaming Availability has no answer for that network, or none yet. The row then uses release dates from Seerr. After an error the plugin tries again within a few hours; Jellyfin's log says what went wrong.
- **Only titles from the library:** press the test buttons on the Connections tab. People with a parental rating limit always see library titles only.
- **Someone can't request:** they need their own user in Seerr, linked to their Jellyfin account.
- **A show you have is marked as missing:** titles are matched by their TMDB id, so it needs metadata from TMDB.
- **Start over:** **Fetch titles again** on the Connections tab makes every page fetch its titles again. That uses Streaming Availability requests.

## Updating and uninstalling

Jellyfin updates the plugin like any other. After uninstalling it, the links, the header tab and the pages are gone once the browser is reloaded; your library isn't touched. Settings, logos you uploaded and stored lists stay in the `NetworkPages` folder and `Jellyfin.Plugin.NetworkPages.xml` in Jellyfin's plugin configuration folder until you delete them.

Streaming data by the [Streaming Availability API by Movie of the Night](https://www.movieofthenight.com/about/api). Title data from [TMDB](https://www.themoviedb.org), streaming services from [JustWatch](https://www.justwatch.com). This plugin isn't endorsed or certified by TMDB, or connected with any of the networks.
