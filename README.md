# Task Guard for Jellyfin

Keeps Jellyfin's background tasks from getting in the way:

- Heavy work waits while people are watching, so it doesn't compete with their video for the processor, graphics card and disks.
- A task that keeps crashing Jellyfin is kept from running.
- Tasks that a restart interrupted can start again (off by default).

## What waits

These pause between two videos and carry on from there, each with its own switch:

- **Trickplay images** (the previews on the seek bar)
- **Media segment scan** (intros, credits and so on, from any segment provider)
- **Intro Skipper's own analysis**, if that plugin is installed
- **Chapter images** (the Extract Chapter Images task)

These can't pause halfway, so they wait to start:

- **Live TV refreshes**: the TV guide, and refresh tasks that plugins add to the Live TV category
- **Library scan**: the Scan Media Library task (off by default)

Requires **Jellyfin 12**.

## How it behaves

- Someone is watching when any session is playing a video. A paused video counts for 10 minutes. Music doesn't count.
- Work carries on once nobody has watched for 2 minutes, which covers the gap between two episodes. The same wait applies after Jellyfin starts.
- A trickplay video that is already being worked on gets one minute to finish after someone starts watching. Then it's stopped, and its images are made later from the start. Jellyfin can take about 20 seconds to stop it, and logs "Error creating trickplay images" for it. You can turn this off.
- **Dashboard → Task Guard** shows what is waiting. **Let it run now** lets everything run although someone is watching, until the next time nobody is.
- A task that waits to start does so anyway after 6 hours (you can change this), so the guide and library stay up to date. One that is already running when someone starts watching finishes first.
- This also goes for tasks you start by hand. Use **Let it run now** if you don't want to wait.
- A waiting task shows as running in Scheduled Tasks, and can be stopped there. If a task has a time limit, a pause counts towards it, but waiting to start doesn't.

## Tasks that crash Jellyfin

If Jellyfin crashes twice in a row while the same task is running, that task no longer runs, on schedule or by hand. The Dashboard shows an alert, and the plugin's page lists the task with an **Allow again** button.

- The count starts over once the task finishes normally. You can change the number of crashes, or turn this off with 0.
- Stopping or restarting Jellyfin doesn't count, and neither does the whole computer going down (on Linux).
- Every task running at that moment is counted, because the plugin can't tell which one caused the crash. Killing the Jellyfin process looks like a crash too.
- A blocked task shows as cancelled in Scheduled Tasks. Jellyfin can't refuse to start a task, so the plugin starts it already cancelled.

## Interrupted tasks

Turn on **Start interrupted tasks again** to have tasks that were running when Jellyfin stopped or crashed start again after the restart. It's off by default.

- They start once nobody is watching, at least a minute after Jellyfin starts.
- A task starts from its beginning. Trickplay, media segment and chapter image tasks skip what they already finished; a library scan goes through everything again.
- Tasks you cancelled, and tasks that restart or shut down the server, aren't started again.
- If Jellyfin crashes during a task that was started again, or stops within 2 minutes of it, that task is left alone until its next scheduled run, so it can't cause a restart loop.

## Good to know

- If someone is always watching, the work that pauses never gets a turn. Use **Let it run now** then.
- If library scans make trickplay images in "Blocking" mode, those images don't wait, because new videos would stay out of the library until then.
- Browsing the library without playing anything doesn't pause the work.
- Holding the library scan delays new videos that only the scan finds. Folders with real-time monitoring aren't affected.
- Chapter images made while a new video is added don't wait. Other tasks aren't held.

## Screenshots

From a stock Jellyfin 12.4 web client with no custom CSS.

![Status tab: work that is waiting](docs/screenshots/page.png)

![While watching tab: what pauses and what waits to start](docs/screenshots/settings.png)

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add:
   - Name: `KyleRobi`
   - URL: `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest.json`
2. Install **Task Guard** from the catalog and restart Jellyfin.

**Tabs and Menus:** Task Guard is meant to run together with [Tabs and Menus](https://github.com/kylerobi/jellyfin-plugin-tabs-and-menus). If that plugin is missing, the settings page offers to install it; if you still have Custom Tabs, it offers to replace it and keeps your tabs and settings. Task Guard works without it too.

## Security

The plugin's page and endpoints need an administrator. It makes no requests to other servers.

## Building

```sh
./build.sh            # with Docker
# or, with the .NET 10 SDK:
dotnet publish Jellyfin.Plugin.TaskGuard/Jellyfin.Plugin.TaskGuard.csproj -c Release -o dist
```
