# Working on this repository

Jellyfin plugin (C#, `Jellyfin.Plugin.TaskGuard/`) that makes trickplay images, media segment scans, Intro Skipper's analysis, chapter images, Live TV refreshes and library scans wait while someone is watching. Targets **Jellyfin 12 / .NET 10 only**. See README.md.

## How it works

- `Wrapping.Wrap` puts a stand-in in front of a registered service and keeps the original under a key. If the service isn't there, nothing changes.
- `ViewerGate` decides whether work waits. All changes of state go through `Update`, under its lock. It fetches `ISessionManager` late, because that depends on `ITrickplayManager` through `IDtoService`: injecting it is a circular dependency.
- `HeldTrickplayManager` lets one video in at a time. Jellyfin's own queue has a lock inside, so videos already past the gate (a library scan can add hundreds) would run on while someone watches.
- Don't freeze ffmpeg (SIGSTOP): Jellyfin kills it when no new image appears in time. A video is cancelled and done again instead. Jellyfin swallows that cancellation, so check the token, not the exception.
- After a cancelled video with "save next to media", `RemoveLeftovers` deletes the folder holding only `.jellyfin-trickplay`. Otherwise Jellyfin takes it for finished images.
- `IntroSkipperProxy` finds `IFFmpegService` by name and wraps it with `DispatchProxy`. Plugins register in name order, so this plugin's name must sort after "Intro Skipper".
- `TaskStartHolder` holds tasks without a service to wrap by not returning from `ITaskManager.TaskExecuting`, which runs on the task's own thread before it. It must never throw (the task would stay "running" for good) and must notice a cancel within 2 seconds (server stop). Wrapping the tasks themselves doesn't work: Jellyfin finds them by their type.
- `InterruptedTasks` keeps the running tasks in `plugins/configurations/TaskGuard/running.json`, because Jellyfin records "Aborted" only after an orderly stop. It must subscribe before `TaskStartHolder`. A task that brings the server down again isn't started a third time; keep that check.
- `InterruptedTasks` also counts crashes per task (`Working` runs left in the file without an orderly stop, same boot) and keeps a task from running by cancelling it before it starts. The counting is done in `StartAsync`, before any startup task can crash Jellyfin again.
- `HeldChapterManager` only waits when `saveChapters` is true: that's the task. Without it, it's a new video being read.
- Not held on purpose: the keyframe extractor, as playback uses the same service.
- Called "Viewers Over Tasks" up to beta 0.1.0.106. `Plugin.KeepOldSettings` copies the settings from that name. The plugin id stayed the same, but Jellyfin only clears out old versions with the same name, so `OldNameRemover` deletes it.
- Titles on the page are only set with `textContent`.

## Testing

- `jellyfin/jellyfin:latest` in Docker with the DLL in `/config/plugins/TaskGuard_<v>/`, next to Intro Skipper built from its source. A viewer can be faked with `POST /Sessions/Playing`, `/Progress` and `/Stopped`; set `ResumeAfterMinutes` to 0 to go faster.
- Check: all three wait and carry on, cancelling a waiting task, stopping the server while work waits, paused videos, Let it run now, a switch turned off while waiting, a long video being stopped and done again, a scan of hundreds of videos with trickplay during scans (both modes), and running without Intro Skipper.
- Jellyfin deletes a video's trickplay images when the file's date changes, so copy test media with its dates.

## Test builds and releases

- Test builds go through the KyleRobi Beta catalog: ask the maintainer, then push the commit to `beta`. Open a PR only after they confirm it works. Builds are numbered `<latest release>.<100 + commit count>` (`0.1.0.<n>` before the first release).
- Releases happen after the PR is merged, from the latest `main`, only after asking the maintainer and getting a yes each time:
  `gh api -X POST repos/kylerobi/jellyfin-plugin-task-guard/actions/workflows/build.yml/dispatches -f ref=main -f 'inputs[release_version]=X.Y.Z' -f 'inputs[changelog]=What changed, for people updating'`
- After any beta or release, refresh the catalog: `gh api -X POST repos/kylerobi/jellyfin-plugin-repo/actions/workflows/update-catalog.yml/dispatches -f ref=main`.
- Never delete or recreate a release after the workflow ran, and never edit `manifest.json` by hand except to remove a broken entry or reword a changelog. A release's version can't be reused.
- Changelogs are for users, in plain words (`Changelog:` lines in commit messages; `Changelog: none` to skip).

## Tabs and Menus notice

The settings page starts with a notice that asks for the Tabs and Menus plugin (`needsTabsAndMenus`). Every plugin of the catalog has the same block; its source is `docs/needs-tabs-and-menus.html` in jellyfin-plugin-tabs-and-menus. Change it there first, then copy it.
