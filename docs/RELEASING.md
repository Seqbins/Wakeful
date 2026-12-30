# Releasing

## Before you tag a release

1. Make sure CI is green on `main`.
2. Try the exe from that CI run on a real Windows machine:
   - Toggle it, open Settings, capture a key and switch the mode.
   - Let a short **Activate for** run out. The *time is up* notification should show.
   - In both modes, run `powercfg /requests` in an admin PowerShell. `Wakeful.exe` should be listed
     under *DISPLAY* and *SYSTEM*, and be gone after you turn Wakeful off and after you exit it.
   - Set the interval to 3600, set Windows to turn the screen off after 1 minute, and watch the screen
     for 3 minutes without touching anything. It should never go black, not even for a moment. Turn
     Wakeful off, and the screen should turn off after a minute. Set it back afterwards.
   - Set the interval to 5, click a normal window and don't touch anything for 3 minutes. No
     notification should show, because the key presses count.
   - Click a window that runs as administrator, such as an admin PowerShell, and wait 3 minutes again.
     One *Key presses are blocked* notification should show after 2 minutes, and another one as soon
     as you move the mouse again.
   - Turn **Start with Windows** on, then turn Wakeful off under **Startup apps** in Task Manager.
     The menu and Settings should show *off in Task Manager*. Turn it back on afterwards.
   - Switch Windows between light and dark while Settings is open. The whole window should change,
     including the title bar.
   - Exit, and in dark mode leave the `--help` window open and start Wakeful. The cup should
     appear.
   - Click **Check for updates** in About, and exit. Then start your usual `Wakeful.exe` once, so
     that Windows starts that copy at sign-in and not the test one.

## Make a release

There are two ways to make a release.

**Push a tag.** The release is created for you, with generated notes:

```bash
git tag -a v1.2.3 -m "Wakeful 1.2.3"
git push origin v1.2.3
```

**Write it on GitHub.** Go to *Releases → Draft a new release*, type a new tag such as
`v1.2.3` targeting `main`, fill in the title and notes (see
[Release notes](#release-notes)), and publish. Don't attach a file: creating the tag starts the
workflow, which adds the exe to your release after a few minutes. Your title, notes and
pre-release setting are kept.

**Pre-releases** have a hyphen in the tag, such as `v1.3.0-beta.1`. A pushed tag is marked as a
pre-release for you. On GitHub, tick **Set as a pre-release** yourself: without it, the beta can
become the latest release, and **Check for updates** then offers it to everyone.

Release tags are protected by the **Protect release tags** ruleset (*Settings → Rules →
Rulesets*): a `v*` tag can be created but never moved or deleted, so a published version always
points to the same code. If a release ever has to be redone, publish a new patch version
instead, or switch the ruleset off just for that change and back on afterwards.

## Release notes

Title the release `Wakeful 1.2.3`, the tag's version without the `v`, and use this template:

```markdown
One sentence: what this release is about.

### What's new
- **Feature name:** what it does, in one or two sentences, written for users.

### Changed
- **What is different:** what it did before, what it does now, and what to do if you relied on it.

### Fixes
- **What was affected:** what went wrong, and how it behaves now.

### Under the hood
- Changes users don't see directly, such as the .NET version, the build or security.

### Updating
Exit Wakeful, replace `Wakeful.exe` with the new one and start it again. Your settings carry over.

**Download:** [Wakeful.exe](https://github.com/Seqbins/Wakeful/releases/latest/download/Wakeful.exe)
```

- Keep this order, and leave out a section that would be empty.
- Always end with **Updating** and **Download**, worded exactly as above.
- **Changed** is for something that works differently now and isn't a fix, such as a removed setting.
- A one-time topic can have its own section after **Fixes**, like *Verified builds* in 0.4.0.

## Versions

Versions follow [semantic versioning](https://semver.org/): a fix bumps the patch number
(`0.3.0` → `0.3.1`), a new or changed feature the minor number (`0.2.0` → `0.3.0`), and a change
that breaks the settings file or the command line the major number. The version comes only from
the tag: CI builds from branches are versioned `0.0.0-ci.N`, and builds made on your own PC
`0.0.0-dev` (set in `Directory.Build.props`, which never needs changing). Check for updates
calls both of those test builds.

## What CI does

The [Build workflow](../.github/workflows/build.yml) runs on every push and pull request. It
restores, builds, runs the tests, publishes the single-file `win-x64` exe, tries it in light and
dark mode and uploads it as a workflow artifact. One of the tests switches the Windows theme while
Wakeful's windows are open; it runs only in CI.

When a tag that starts with `v` is pushed, a second job creates a GitHub release for the tag. It
attaches `Wakeful.exe`, with release notes generated from the commit history. The file name
has no version in it, so updating means replacing one file, and
`https://github.com/Seqbins/Wakeful/releases/latest/download/Wakeful.exe` always points to the
newest release. The version is taken from the tag, so `v1.2.3` becomes `1.2.3`, and the
workflow checks that the exe reports that version. GitHub shows the SHA-256 digest of each
release file on the release page, so no separate checksum file is published. The release job also
creates a signed
[build attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations)
for the exe, which `gh attestation verify Wakeful.exe --repo Seqbins/Wakeful` checks.

## The .NET version in the exe

The SDK decides which .NET 10 runtime goes into the exe, and GitHub's build machines have newer
SDKs too, so `global.json` keeps the build on the newest .NET 10 SDK. A release build also stops
if the exe doesn't include the newest .NET 10, which can happen in the first hours after Microsoft
publishes one. The release then has no exe, and the download link doesn't work, until you re-run
the failed job a few hours later (*Actions → the run → Re-run failed jobs*). Your title and notes
stay as they are. To avoid this, wait a day after a .NET update before you release. They usually
come out on the second Tuesday of the month.

## Monthly checks

Once a month, Dependabot opens up to two pull requests: one for GitHub Actions and one for the
test projects' NuGet packages. Merge them when CI is green; they need no release of their own,
since they don't change Wakeful itself.

On the 20th of each month, the [.NET security check](../.github/workflows/dotnet-check.yml)
compares Microsoft's .NET 10 release list with the .NET version inside the latest released exe
(it downloads the exe, which adds one to its download count). Because the exe includes the .NET
runtime, a .NET security fix only reaches users through a new Wakeful release. While such fixes
are waiting, the check keeps one issue open, titled *Maintenance release suggested*, and lists
them. Publishing any release closes it on the next run, since CI always builds with the newest
.NET 10. GitHub pauses scheduled workflows after 60 days without activity in the repository;
merging Dependabot's pull requests counts as activity, and GitHub emails you if it does pause the
check.
