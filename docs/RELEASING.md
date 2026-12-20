# Releasing

The [Build workflow](../.github/workflows/build.yml) runs on every push and pull request. It
restores, builds, runs the tests, publishes the single-file `win-x64` exe and uploads that exe
as a workflow artifact.

When a tag that starts with `v` is pushed, a second job creates a GitHub release for the tag. It
attaches `Wakeful.exe`, with release notes generated from the commit history. The file name
has no version in it, so updating means replacing one file, and
`https://github.com/Seqbins/Wakeful/releases/latest/download/Wakeful.exe` always points to the
newest release. The workflow checks that the exe's own version matches the tag. GitHub shows the SHA-256 digest of each release file on the release page, so no
separate checksum file is published. The version is taken from the tag, so `v1.2.3` becomes
`1.2.3`. A tag with a hyphen, such as `v1.3.0-beta.1`, is marked as a pre-release.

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

Before you tag a release:

1. Make sure `dotnet test` passes and the app runs on a real Windows machine. Toggle it, open
   Settings, capture a key, switch the mode and exit.
2. Update the screenshot in `docs/images/screenshot.png` if the UI has changed.
3. Check that the `RepositoryUrl` in `Directory.Build.props` and the link in `AboutForm` point
   to the right repository.
