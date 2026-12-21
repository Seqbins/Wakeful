# Releasing

The [Build workflow](../.github/workflows/build.yml) runs on every push and pull request. It
restores, builds, runs the tests, publishes the single-file `win-x64` exe and uploads that exe
as a workflow artifact.

When a tag that starts with `v` is pushed, a second job creates a GitHub release for the tag. It
attaches `Wakeful.exe`, with release notes generated from the commit history. The file name
has no version in it, so updating means replacing one file, and
`https://github.com/Seqbins/Wakeful/releases/latest/download/Wakeful.exe` always points to the
newest release. The version is taken from the tag, so `v1.2.3` becomes `1.2.3`, and the
workflow checks that the exe reports that version. A tag with a hyphen, such as
`v1.3.0-beta.1`, is marked as a pre-release, and **Check for updates** doesn't offer it. GitHub
shows the SHA-256 digest of each release file on the release page, so no separate checksum file
is published. The release job also creates a signed
[build attestation](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations)
for the exe, which `gh attestation verify Wakeful.exe --repo Seqbins/Wakeful` checks.

Versions follow [semantic versioning](https://semver.org/): a fix bumps the patch number
(`0.3.0` → `0.3.1`), a new feature the minor number (`0.2.0` → `0.3.0`), and a change that
breaks the settings file or the command line the major number. The version comes only from
the tag: CI builds from branches are versioned `0.0.0-ci.N`, and builds made on your own PC
`0.0.0-dev` (set in `Directory.Build.props`, which never needs changing). Check for updates
calls both of those test builds.

There are two ways to make a release.

**Push a tag.** The release is created for you, with generated notes:

```bash
git tag -a v0.1.0 -m "Wakeful 0.1.0"
git push origin v0.1.0
```

**Write it on GitHub.** Go to *Releases → Draft a new release*, type a new tag such as
`v0.1.0` targeting `main`, fill in the title and notes, and publish. Don't attach a file:
creating the tag starts the workflow, which adds the exe to your release after a few
minutes. Your title, notes and pre-release setting are kept.

Release tags are protected by the **Protect release tags** ruleset (*Settings → Rules →
Rulesets*): a `v*` tag can be created but never moved or deleted, so a published version always
points to the same code. If a release ever has to be redone, publish a new patch version
instead, or switch the ruleset off just for that change and back on afterwards.

Once a month, Dependabot opens up to two pull requests: one for GitHub Actions and one for the
test projects' NuGet packages. Merge them when CI is green; they need no release of their own,
since they don't change Wakeful itself.

On the 20th of each month, the [.NET security check](../.github/workflows/dotnet-check.yml)
compares Microsoft's .NET 10 release list with the .NET version inside the latest released exe
(it downloads the exe, which adds one to its download count). Because the exe includes the .NET runtime, a .NET security fix only reaches users through a new Wakeful
release. While such fixes are waiting, the check keeps one issue open, titled *Maintenance
release suggested*, and lists them. Publishing any release closes it on the next run, since CI
always builds with the newest .NET 10. GitHub pauses scheduled workflows after 60 days without
activity in the repository; merging Dependabot's pull requests counts as activity, and GitHub
emails you if it does pause the check.

The SDK decides which .NET 10 runtime goes into the exe, and GitHub's build machines have newer
SDKs too, so `global.json` keeps the build on the newest .NET 10 SDK. A release build also stops
if the exe doesn't include the newest .NET 10, which can happen in the first hours after Microsoft
publishes one. The release then has no exe yet: re-run the failed job a few hours later (*Actions
→ the run → Re-run failed jobs*). Your title and notes stay as they are.

Before you tag a release:

1. Make sure `dotnet test` passes and the app runs on a real Windows machine. Toggle it, open
   Settings, capture a key, switch the mode, let a short **Activate for** run out (the
   *time is up* notification should show), click **Check for updates** in About, and exit.
2. Check that the `RepositoryUrl` in `Directory.Build.props`, the link in `AboutForm` and the
   URLs in `UpdateChecker` point to the right repository.
