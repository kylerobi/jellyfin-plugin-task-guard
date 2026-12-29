# Viewers Over Tasks for Jellyfin

Makes heavy background work wait while people are watching, so it doesn't compete with their video for the processor, graphics card and disks.

What waits, each with its own switch:

- **Trickplay images** (the previews on the seek bar)
- **Media segment scan** (intros, credits and so on, from any segment provider)
- **Intro Skipper's own analysis**, if that plugin is installed

The work pauses between two videos and carries on from there. It doesn't start over.

Requires **Jellyfin 12**.

## How it behaves

- Someone is watching when any session is playing a video. A paused video counts for 10 minutes. Music doesn't count.
- Work carries on once nobody has watched for 2 minutes, which covers the gap between two episodes. The same wait applies after Jellyfin starts.
- A trickplay video that is already being worked on gets one minute to finish after someone starts watching. Then it's stopped, and its images are made later from the start. Jellyfin can take about 20 seconds to stop it, and logs "Error creating trickplay images" for it. You can turn this off.
- **Dashboard → Viewers Over Tasks** shows what is waiting. **Let it run now** lets everything run although someone is watching, until the next time nobody is.
- A waiting task shows as running in Scheduled Tasks, and can be stopped there. If a task has a time limit, waiting counts towards it.

## Good to know

- If someone is always watching, the work never gets a turn. Use **Let it run now** then.
- If library scans make trickplay images in "Blocking" mode, those images don't wait, because new videos would stay out of the library until then.
- Browsing the library without playing anything doesn't pause the work.
- Library scans, chapter images and other tasks aren't held.

## Screenshot

From a stock Jellyfin 12.4 web client with no custom CSS.

![Viewers Over Tasks page showing the work that is waiting](docs/screenshots/page.png)

## Install

1. In Jellyfin, open **Dashboard → Plugins → Repositories** and add:
   - Name: `KyleRobi Beta`
   - URL: `https://raw.githubusercontent.com/kylerobi/jellyfin-plugin-repo/main/manifest-beta.json`
2. Install **Viewers Over Tasks** from the catalog and restart Jellyfin.

## Security

The plugin's page and endpoints need an administrator. It makes no requests to other servers.

## Building

```sh
./build.sh            # with Docker
# or, with the .NET 10 SDK:
dotnet publish Jellyfin.Plugin.ViewersOverTasks/Jellyfin.Plugin.ViewersOverTasks.csproj -c Release -o dist
```
