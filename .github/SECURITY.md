# Security policy

## Supported versions

Only the [latest release](https://github.com/Seqbins/Wakeful/releases/latest) gets fixes. To
update, see [Install](https://github.com/Seqbins/Wakeful/blob/main/README.md#install) in the
README. **About → Check for updates** tells you when a new version is out.

## Reporting a vulnerability

Please report security problems **privately**: open the repository's **Security** tab and click
**Report a vulnerability**. Don't open a public issue for them. You'll get an answer as soon as
possible, and a fix in a new release if the report is confirmed.

Useful things to include: the Wakeful version (shown in **About**), your Windows version, what
an attacker could do, and the steps to reproduce it.

## What's in scope

Wakeful is a small tray app with very little exposed to the outside:

- It has **no open network ports**. Its only network use is one HTTPS request to GitHub when you
  click **Check for updates**.
- A second copy talks to the running one through a named pipe that only your own Windows
  account can open.
- It reads and writes only files in `%APPDATA%\Wakeful` (`settings.json`, plus a temporary
  copy while saving and a `.bad` copy of a broken file) and its own entry in
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. It also reads, but never changes, the
  Windows theme and its own Startup apps switch in the registry.

Problems in those areas, or in the release files, are in scope. These are known and by design:

- The simulated key press reaches the app that has focus. This is how key-press mode works;
  see [How it works](https://github.com/Seqbins/Wakeful/blob/main/README.md#how-it-works).
- Windows SmartScreen warns about the exe because it isn't code-signed. Releases from 0.4.0 on
  have a [build attestation](https://github.com/Seqbins/Wakeful/blob/main/README.md#install)
  that proves where they were built.
