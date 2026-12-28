<p align="center"><img src="src/VidArchiverGui.App/Assets/icon.png" width="128" alt="Vid Archiver GUI icon"></p>

<h1 align="center">Vid Archiver GUI</h1>

<p align="center">
  <a href="https://github.com/disibio/vid-archiver-gui/releases">Download</a> ·
  <a href="https://disibio.github.io/vid-archiver-gui/">Website</a> ·
  <a href="#building">Build from source</a>
</p>

<p align="center">
  <a href="https://github.com/disibio/vid-archiver-gui/releases/latest"><img src="https://img.shields.io/github/v/release/disibio/vid-archiver-gui" alt="Latest release"></a>
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9NDN8K16996C?mode=direct"><img src="docs/microsoft-store-badge.svg" width="161" height="44" alt="Download from the Microsoft Store"></a>
</p>

A desktop front end for [yt-dlp](https://github.com/yt-dlp/yt-dlp) for Windows, macOS and Linux. I built it because I liked [yt-dlg (the oleksis fork)](https://github.com/oleksis/youtube-dl-gui) but kept running into small things that annoyed me. The goal is to be dead simple to use.
This was an experiment with Claude Opus 5.5 and it went fairly well. Since I reviewed and edited the code I do not consider this to be "vibe coded" but almost all the code in one way or another was written by Claude. 

The main thing it adds is folder rules. You tell it where videos from a site, channel or playlist should go, and
every download gets filed into the right folder automatically.

____

![Downloads tab with four Blender open movies, each filed into a folder by a rule, one finished with its thumbnail, one downloading and two waiting](docs/screenshots/downloads-light.png)

It's a from-scratch rewrite in C# (.NET 10 and Avalonia), not a fork, and it doesn't include any code from yt-dlg.

## Download

Grab the latest build from [Releases](https://github.com/disibio/vid-archiver-gui/releases).

- **Windows:** get it from the [Microsoft Store](https://apps.microsoft.com/detail/9NDN8K16996C?mode=direct). It's signed and updates itself. Or download the
  standalone `.exe` in a `.zip` from Releases: `win-x64` for most PCs, `win-arm64` for ARM ones such as Snapdragon
  laptops (Settings > System > About shows which under **System type**). That one isn't code-signed, so SmartScreen
  may complain the first time. Click **More info**, then **Run anyway**. The zip version is portable: it keeps its settings in a `data`
  folder next to the `.exe`, so to update it, replace the `.exe` and keep that folder. Unzip it somewhere you can
  write to (not Program Files), or it keeps its settings in `%APPDATA%` instead.
- **Linux:** an `.AppImage` for x64 and arm64. Make it executable (`chmod +x Vid-Archiver-GUI-*.AppImage`) and run
  it. If it says FUSE is missing, run it with `--appimage-extract-and-run`. Or use the `.tar.gz`: unpack it and run
  `./install.sh` to add it to your application menu.
- **macOS 14 or newer:** a `.zip` for Apple Silicon and one for Intel. The app isn't notarized, so macOS blocks it
  the first time. On macOS 15 or newer, try to open it once, then go to **System Settings > Privacy & Security**,
  scroll down and click **Open Anyway**. On macOS 14, right-click the app and choose **Open** instead.

The first time you open it, the app offers to install yt-dlp, FFmpeg and deno for you.

The versions from Releases check once a day whether a newer version is out and, if so, show a link to it. They don't
download or install anything themselves. To turn the check off, click **Stop checking** on that notice or clear the
box in **Settings > Updates**. The Microsoft Store version doesn't check, because the Store keeps it up to date.
Packagers can turn the check off by putting an empty `no-update-check.txt` next to the program.

## Screenshots

| Folder rules | Presets |
|---|---|
| ![Folder rules tab](docs/screenshots/folder-rules.png) | ![Presets tab](docs/screenshots/presets.png) |
| **Settings** | **Dark theme** |
| ![Settings tab with the setup check](docs/screenshots/settings.png) | ![Downloads tab in the dark theme](docs/screenshots/downloads.png) |

## How it works

1. Paste one or more links on the Downloads tab and click **Add** (or press Ctrl+Enter).
2. When the link is next in line to download, the app asks yt-dlp what it is (`yt-dlp -J --flat-playlist`): which
   site, channel and playlist it belongs to. It looks up only a few links ahead of the downloads, never the whole list
   at once, so a long list doesn't get you blocked by sites like YouTube.
3. It goes through your folder rules from top to bottom, and the first one that matches picks the folder (and the
   preset, if you set one). If nothing matches, it uses your fallback folder. You can still change the folder by hand.
4. The download starts. yt-dlp runs with your preset's options plus `-P <folder>`. To start downloads yourself
   instead, turn off **Start on add** at the right of the toolbar, then click **Start** or **Start all** (which also
   tries failed downloads again).

If you set a folder by hand, you can click **Remember** to turn it into a rule for that channel.

**Pause** stops a download and keeps what's downloaded so far, and **Resume** carries on from there, even after you
restart the app. A playlist's bar fills across the whole playlist, not just the current video.

When a download is done, **Open folder** opens its folder with the file selected. If your preset saves or embeds the
thumbnail (as the built-in presets do), it's shown next to the download. It's read from the downloaded file, not
fetched from the site.

Every download shows the link it came from. Use **Copy URL**, or right-click to copy the link, title or folder, or
to add it again.

To deal with several downloads at once, select them with Ctrl-click, Shift-click or Ctrl+A (Cmd on a Mac), then
right-click one of them: **Start selected**, **Pause selected**, **Cancel selected**, **Preset for selected** and
**Remove selected** act on all of them. The buttons on a download still act on that one only.

### Keyboard

Tab moves through the Downloads tab, including each download's own buttons. With a download selected, **Enter**
starts or resumes it, **Delete** removes it (asking first if it's still downloading), and **Shift+F10** or the menu key
opens its right-click menu. With several selected, **Enter** and **Delete** act on all of them. Hold **Alt** to see
which letter presses each button above the list.

## Folder rules

A rule has one or more conditions, and you choose whether all of them or any of them need to match. You can match on:

| Field | Example |
|---|---|
| Site | `ArchiveOrg`, `Wikimedia` (the name yt-dlp uses for the site; its channels and playlists use the same name) |
| Domain | `archive.org`, `commons.wikimedia.org` |
| Channel | `My Favourite Creator` |
| ChannelId | the site's ID for the channel |
| Playlist | `Lo-fi Beats` |
| Title, Url | anything |

Each condition can be Equals, Contains, StartsWith or Regex. None of them care about upper or lower case.

Folder paths can include tokens that get filled in per video:

- `{site}`, `{domain}` and `{playlist}` are built in. So are `{yyyy}` and `{mm}` (the year and month you download
  it) and `{upload_yyyy}` and `{upload_mm}` (the year and month it was uploaded). A playlist or channel link usually
  has no upload date, so use a fallback such as `{upload_yyyy|yyyy}`.
- You can also use any field from yt-dlp's info JSON by name, like `{channel}`, `{channel_id}`, `{uploader}`,
  `{uploader_id}`, `{upload_date}`, `{title}`, `{id}` or `{extractor_key}`.
- `{channel|channel_id|uploader}` uses the first one that has a value (`{(a|b)}` works too). Put text in quotes to
  use it as-is, e.g. `{playlist|"Singles"}`.
- If none of them have a value, the folder is called `Unknown`.
- Values are written the way yt-dlp writes file names, so the folders match ones it made: characters a folder name
  can't have become look-alikes (`A | B` becomes `A ｜ B`). With **Use only plain ASCII in folder and file names** on
  in Settings > Downloads, they're written as `--restrict-filenames` writes them instead (`Café | Live` becomes
  `Cafe_Live`).

For example, `E:\ARCHIVE\{site}\{channel|channel_id|uploader|uploader_id}` gives each channel its own folder
under its site.

Not sure what a link will match? Use **Test a URL** on the rules tab to see its fields and which folder it would go to.

To back up your rules or move them to another computer, use **Export…** and **Import…** above the list. The file has
every rule plus the fallback folder. When you import, you can replace your rules or add the new ones below them.
Presets and cookies are matched by name, so a rule whose preset or cookie source doesn't exist on the other computer
falls back to whatever is picked when a link is added.

## Presets

A preset is a set of normal yt-dlp options ([full list](https://github.com/yt-dlp/yt-dlp#usage-and-options)), so you
can paste in the command you already use. Quotes group text, backslashes stay as they are (so Windows paths work),
you can split options over several lines, and lines starting with `#` are comments.

### What the app adds

The app adds a few options of its own to every download. The full command, including these, is shown at the top of
each download's log, with user names and passwords hidden.

| Option | When | Why | Can a preset change it? |
|---|---|---|---|
| `--ignore-errors` | While **Keep downloading when subtitles, comments or the thumbnail can't be fetched** is on in Settings > Downloads (it is by default) | If an extra like subtitles can't be downloaded (for example "HTTP Error 429: Too Many Requests"), the video is still saved and the log shows a warning, instead of the whole download failing | Yes: add `--abort-on-error`, or turn the setting off |
| `--restrict-filenames` | Only with **Use only plain ASCII in folder and file names** on in Settings > Downloads | File names in plain ASCII, like the folders | Yes: add `--no-restrict-filenames`, or turn the setting off |
| `--sleep-requests`, `--sleep-interval`, `--max-sleep-interval`, `--sleep-subtitles`, `--retry-sleep`, `--extractor-retries` | Only with [Download gently](#download-gently) on | Fewer throttles and bot checks | Yes: a preset's own values win |
| `--proxy <address>` | Only when you fill in [Proxy](#proxy) in Settings | Sends lookups and downloads through that proxy | Yes: a preset's own `--proxy` wins |
| `--cookies-from-browser` or `--cookies` | Only when you pick [cookies](#cookies) | Logging in | No: your pick replaces the preset's cookie options |
| `-P <folder>` (yt-dlp) or `-o <folder>/...` (youtube-dl) | Always | Saves to the folder from your folder rules | No: the app's folder wins, and a relative `-o` ends up inside it |
| `--ffmpeg-location` | When the app installed ffmpeg, or you chose one in Settings | Uses that ffmpeg for merging and embedding | No: the app's ffmpeg wins |
| `--js-runtimes deno:<path>` | yt-dlp, when the app installed Deno | YouTube needs a JavaScript runtime | It adds to any `--js-runtimes` in the preset |
| `--newline`, `--encoding utf-8` | Always | Lets the app read the progress and non-English titles | No |
| `--ignore-config` | Always | A yt-dlp config file of your own (such as `%APPDATA%\yt-dlp\config.txt` or `~/.config/yt-dlp/config`) could otherwise save files somewhere your folder rules didn't pick, or hide the progress | A preset can still load one with `--config-locations <file>` |
| `--progress-template ...` | yt-dlp | Shows the progress bar | No |
| `--print-to-file after_move:filepath <temp file>` | yt-dlp | Tells the app which files were saved (for the thumbnail and **Open folder**) | No |

Everything else is up to you. Options are read left to right and the last one wins, so it's harmless if a preset
repeats one of these.

To look up a link, the app runs `-J --flat-playlist --playlist-items 1 --no-warnings --encoding utf-8 --ignore-config`, plus the
preset's login options (like `--cookies-from-browser`, `--cookies` and `--proxy`) and your [proxy](#proxy). With
[Download gently](#download-gently) on, it also adds `--sleep-requests 1`. It downloads nothing.

Presets can be exported and imported with **Export…** and **Import…** on the Presets tab, the same way as folder
rules. If you're moving to another computer, import your presets before your rules, since rules find their preset by
name. When you replace your presets, an imported preset with the same name as one of yours takes its place, so rules
using it keep working. Paths inside a preset's options (such as `--download-archive`) are copied as they are, so check
them on the new computer. A preset can make yt-dlp run other programs or change files (with `--exec`, for example), so
only import presets from people you trust. If a file has presets like that, the app names them before importing anything.

## When a download fails

The app looks at the error and handles it depending on what went wrong. This applies both when looking up a link
and when downloading it.

| Problem | What the app does |
|---|---|
| Network trouble (timeouts, dropped connections, 5xx server errors) | Tries again with the same downloader after 15 seconds, then after 60 |
| The site changed and yt-dlp can't read it ("Unable to extract", nsig/signature errors, missing formats), or the site refuses the download ("HTTP Error 403") | Tries your other downloaders of the same type in order (e.g. stable, then nightly, then master, then your forks), installing them first if needed. Whichever one works is remembered for that video. You can turn this off in Settings > Downloaders. |
| Needs a login (bot check, age limit, members-only) | Stops and suggests picking cookies. It never adds cookies on its own. |
| Can't read the browser's cookies | Stops and suggests closing the browser, using Firefox, or using a cookies.txt |
| Rate-limited (429, "try again later") | Stops and suggests waiting and turning on Download gently. Downloads from the same site that haven't started are paused, since they'd be refused too, and a playlist stops there. Ones already downloading, and other sites', carry on. Click **Start all** when you want to try again |
| Video is gone (private, removed, blocked in your country, unsupported link) | Stops, since nothing else would help. In a playlist, the other videos are still downloaded, and it shows as done with a note saying how many couldn't be |

## Download gently

Turn this on in **Settings > Downloads**. Every download waits 1 second before each request, 5 to 15 seconds between
videos and 3 seconds before each subtitle file, and waits longer after each failed retry (up to a minute). Looking up a
link waits 1 second before each request too. It's slower, but sites are much less likely to throttle you or start asking
you to sign in. It's worth using when archiving a whole channel, ideally with only one download running at a time. If a
preset has its own `--sleep-*` or `--retry-sleep` options, those win for downloads.

## Cookies

Some videos need you to be logged in: members-only videos, age-restricted ones, or when a site wants you to prove
you're not a bot. Pick cookies from the **Cookies** list on the Downloads tab (for new links) or on a single video,
then start it again.

- The list has **No cookies** (the default), every browser found on your computer (Firefox, Waterfox, LibreWolf,
  Floorp, Zen, Chrome, Edge, Brave, Chromium, Vivaldi, Opera, Whale, Safari), and any cookies.txt files or browser
  profiles you add in **Settings > Cookies**. For another Firefox-based browser, add a browser profile with the value
  `firefox:` followed by the path of its profiles folder.
- If a folder rule uses a browser that isn't on this computer (for example, rules imported from another one), the
  list shows it as "not found on this computer" until you pick something else.
- A folder rule can pick cookies too, so a members-only channel can always use Firefox, for example.
- Whatever you pick replaces any cookie options in the preset. If you pick **No cookies**, the preset's own options
  still apply.
- Firefox works best. On Windows, Chrome-based browsers usually can't be read while they're open, and newer versions
  encrypt their cookies, so export a cookies.txt instead. youtube-dl only supports cookies.txt files.
- Cookies link your downloads to your account, and heavy archiving with them can get that account rate-limited. Only
  use them where you need to.

## Proxy

**Settings > Proxy** sends every lookup and download through a proxy server, for example the SOCKS5 proxy that comes
with some VPN plans (`socks5://user:password@host:1080`), or one your network requires (`http://host:8080`). Leave it
empty to connect directly. A preset can still use its own `--proxy`, which wins over the setting, so you can route only
some sites through a proxy. A user name and password in the address are saved in the settings file as plain text, but
hidden in the download log.

## Downloaders

You can have several downloaders set up in Settings. One is the default, and each preset can use a different one.
That also means a folder rule can send a site through, say, the nightly build by picking a preset that uses it.

| Downloader | Where it comes from |
|---|---|
| yt-dlp (stable, nightly, master) | Installed and updated by the app from `yt-dlp/yt-dlp`, `yt-dlp-nightly-builds` and `yt-dlp-master-builds` |
| youtube-dl (nightly) | Installed and updated by the app from `ytdl-org/ytdl-nightly` |
| Custom | Any program you point it at (a fork, a pip install, etc.), marked *yt-dlp compatible* or *youtube-dl compatible* |

The default downloader is installed the first time you run the app, and the ones the app installed are checked for
updates once a day. Options aren't the same between downloaders, so write each preset for the one it uses.

When the app updates a downloader, it keeps the old version. If a new release breaks something, select it and click
**Roll back to...**. The daily check then skips that release until a newer one comes out. **Check for update**
installs it anyway, and clicking **Roll back** again undoes the rollback.

## First-run setup

The **Setup check** at the top of the Settings tab runs `yt-dlp -v` to see what's actually available, and checks
your folders. If something is missing you'll see a banner, and **Fix now** installs it. Everything the app installs
goes into its own data folder and is checked against the publisher's SHA-256 checksums. It's kept up to date too: deno is
checked once a day along with the downloaders, and FFmpeg is downloaded again every two months. To turn that off, clear
the box in **Settings > Downloaders**.

| What | Why it's needed | Windows | macOS | Linux |
|---|---|---|---|---|
| yt-dlp | Does the downloading | Automatic | Automatic | Automatic |
| deno | Some sites need it to get past JavaScript checks (only yt-dlp uses it by default) | One click | One click | One click |
| FFmpeg | Merging video and audio, and embedding things into files | One click | `brew install ffmpeg` (with a Copy button) | One click (needs `tar`), or the apt/dnf/pacman/zypper command |
| Archive folder | `--download-archive` needs the folder to exist. The app creates its own default folder; for a folder you chose, you pick **Create folder** or **Choose folder…** | One click | One click | One click |

If you've already installed any of these yourself (on your PATH, through Homebrew, or in `~/.local/bin`), the app
uses those, unless it has installed its own copy. It offers to if your deno is too old for yt-dlp.

## Supported systems

Windows 10 and 11, macOS 14 or newer (Apple Silicon and Intel), and 64-bit Linux (x64 or arm64, glibc). These come
from what .NET 10 supports. I've tested Linux on Ubuntu 22.04 under WSLg, including setup and a full download.
On a Mac I've tested building, packaging and starting it on Apple Silicon with macOS 26 (the Intel build under
Rosetta).

Settings are stored in:

- Windows: `%APPDATA%\VidArchiverGui\settings.json`
- macOS: `~/Library/Application Support/VidArchiverGui`
- Linux: `~/.config/VidArchiverGui`

The Microsoft Store version keeps them in its own package folder (Settings > App data shows where). If there's a
file called `portable.txt` next to the program, as in the Windows zip, it keeps its data in a `data` folder there
instead.

Only one copy of the app can use the same settings at a time; opening it again just says it's already open. To run
two at once, each with its own settings and downloads, unzip the Windows zip into two folders.

## Building

```
dotnet build VidArchiverGui.slnx
dotnet test
dotnet run --project src/VidArchiverGui.App
```

The packaged builds are self-contained, so people don't need .NET installed.

| Target | Command | Output |
|---|---|---|
| Windows | `run.bat publish`, or `powershell -ExecutionPolicy Bypass -File packaging\package-windows.ps1` for the release zip | `publish/win-x64/VidArchiverGui.exe` plus license files; the script makes `publish/windows/Vid-Archiver-GUI-<version>-win-x64-portable.zip` and `…-win-arm64-portable.zip` |
| Linux | `packaging/package-linux.sh` (on Linux, or in WSL using the Windows `dotnet.exe`) | `publish/linux/*.AppImage` and `publish/linux/*.tar.gz` for x64 and arm64 (appimagetool is downloaded on first use). Unpack a `.tar.gz` and run `./install.sh` to add a menu entry, or `./install.sh --remove` to uninstall. |
| Microsoft Store | `powershell -ExecutionPolicy Bypass -File packaging\package-msix.ps1` (needs the Windows SDK; fill in `packaging/msix/store-identity.json` from Partner Center first, and add `-Sign` for a local test install) | `publish/msix/*.msixbundle` for x64 and arm64. Listing text is in `packaging/msix/store-listing.md`. |
| macOS | `packaging/package-macos.sh`, run on a Mac (Apple Silicon needs the ad-hoc signature it applies) | `publish/macos/Vid-Archiver-GUI-<version>-macOS-Apple-Silicon.zip` and `…-macOS-Intel.zip`, each with `Vid Archiver GUI.app`. Upload both to the release. |
| Flatpak (Flathub) | `packaging/flatpak/io.github.disibio.vid-archiver-gui.yml`, built with `flatpak run org.flatpak.Builder` (see the comments at the top; run `packaging/flatpak/update-nuget-sources.sh` after changing NuGet packages) | The Flathub package, with ffmpeg and deno bundled |

Releases can also be built by GitHub Actions (`.github/workflows/release.yml`): push a tag such as `v1.0.1` that matches `<Version>` in `Directory.Build.props`, and all of the above except the Store package is built on GitHub's Windows, Linux and Mac machines and attached to a draft release, with `SHA256SUMS.txt`.

### Project layout

- `src/VidArchiverGui.Core`: all the logic with no UI. Models, the rules engine, path tokens, argument parsing,
  running yt-dlp and reading its output, and installing and updating tools.
- `src/VidArchiverGui.App`: the Avalonia UI (MVVM with CommunityToolkit.Mvvm).
- `tests/VidArchiverGui.Core.Tests`: unit tests for Core.
- `tests/VidArchiverGui.App.Tests`: tests for the view models and the Downloads tab, run in a headless window.
  Downloads there use `tests/FakeYtDlp`, a stand-in for yt-dlp that needs no network (it also works as a custom
  downloader, for trying the app by hand). Set `VIDARCHIVERGUI_TEST_SCREENSHOTS=<folder>` to get pictures of the tab.

### Screenshot mode

Debug builds can render every tab to PNG files without opening a window and then exit, which is handy for checking UI changes. Set
`VIDARCHIVERGUI_SNAPSHOT_DIR=<folder>`, and optionally `VIDARCHIVERGUI_SNAPSHOT_URLS=url1;url2` to add some links first.
`VIDARCHIVERGUI_SNAPSHOT_START=<n>` downloads the first n of those links for real before taking the pictures,
`VIDARCHIVERGUI_SNAPSHOT_DURING=<n>` takes them while the nth link is part way through downloading instead, and
`VIDARCHIVERGUI_SNAPSHOT_THEME=Dark,Light` takes them in both themes. The Downloads screenshots in `docs/screenshots`
were made with `_DURING=2` and four of Blender's open movies from video.blender.org, one download at a time, from a
portable copy with demo settings so nothing personal shows.

To simulate a first run, also set `VIDARCHIVERGUI_SNAPSHOT_SETUP=1` (with a `portable.txt` next to the app so it
starts with a clean data folder). It captures the setup banner and presses **Fix now**. Add
`VIDARCHIVERGUI_SNAPSHOT_DOWNLOAD=<url>` (and optionally `VIDARCHIVERGUI_SNAPSHOT_PRESET=<name prefix>`) to do a
real download too.

## License

Apache License 2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE). Copyright 2026 The Vid Archiver GUI contributors.

Third-party components and their licenses are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and on
the app's About tab. yt-dlp, youtube-dl and FFmpeg aren't bundled with the app. It downloads them from their official
releases, checks them against the published checksums, and they stay under their own licenses. If the dependencies
change, regenerate THIRD-PARTY-NOTICES.txt from the packages' license files.
