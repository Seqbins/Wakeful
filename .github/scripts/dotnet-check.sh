#!/usr/bin/env bash
# Monthly check, run by .github/workflows/dotnet-check.yml.
#
# Wakeful.exe includes the .NET runtime, so a .NET security fix reaches users only through a
# new Wakeful release. This script reads which .NET version the latest released exe includes,
# compares it with Microsoft's .NET 10 release list and keeps one open issue while security
# updates are waiting:
#   - newer .NET 10 security releases exist and no issue is open: it opens one;
#   - a later security release comes out: it updates that issue;
#   - a Wakeful release includes them all: it closes the issue.
#
# Needs: gh (with GH_TOKEN), jq, curl. REPO=owner/name. DRY_RUN=1 prints instead of writing.
set -euo pipefail

repo="${REPO:?Set REPO to owner/name}"
dry_run="${DRY_RUN:-}"
prefix="Maintenance release suggested"
dotnet_list="https://raw.githubusercontent.com/dotnet/core/main/release-notes/10.0/releases.json"

if ! release=$(gh api "repos/$repo/releases/latest" 2>/dev/null); then
  echo "Couldn't read the latest Wakeful release (none published yet, or GitHub didn't answer)."
  echo "Nothing to compare; the next run tries again."
  exit 0
fi
tag=$(jq -r '.tag_name' <<<"$release")
released=$(jq -r '.published_at[0:10]' <<<"$release")
echo "Latest Wakeful release: $tag, published $released"

# The exe names the runtime packages it was built from, so its .NET version is certain. Dates
# would miss a fix that comes out later on the same day as a Wakeful release.
exe_url=$(jq -r '[.assets[] | select(.name == "Wakeful.exe")][0].browser_download_url // empty' <<<"$release")
if [[ -z "$exe_url" ]]; then
  echo "::error::Release $tag has no Wakeful.exe. Check its Build run."
  exit 1
fi
exe=$(mktemp)
trap 'rm -f "$exe"' EXIT
curl -sfL --retry 3 -o "$exe" "$exe_url"
included=$({ grep -aoE 'Microsoft\.NETCore\.App\.Runtime\.win-x64/10\.0\.[0-9]+' "$exe" || true; } | sort -u | sed 's|.*/||')
if [[ ! "$included" =~ ^10\.0\.[0-9]+$ ]]; then
  echo "::error::Couldn't tell which .NET 10 version Wakeful.exe $tag includes (found: '${included//$'\n'/ }')."
  exit 1
fi
echo "It includes .NET $included"

dotnet=$(curl -sfL --retry 3 "$dotnet_list")
# Newest first, as in Microsoft's list. Previews such as 10.0.0-rc.1 don't match the pattern.
newer=$(jq --argjson patch "${included##*.}" \
  '[.releases[] | select(.security == true and (."release-version" | test("^10\\.0\\.[0-9]+$"))
    and (."release-version" | split(".")[2] | tonumber) > $patch)]' <<<"$dotnet")
count=$(jq 'length' <<<"$newer")

issue=$(gh api "repos/$repo/issues?state=open&per_page=100" \
  --jq "[.[] | select(.pull_request == null and (.title | startswith(\"$prefix\")))][0] // empty")
issue_number=$(jq -r '.number // empty' <<<"${issue:-{\}}")

if [[ "$count" -eq 0 ]]; then
  echo "No .NET 10 security release after $included."
  if [[ -n "$issue_number" ]]; then
    echo "Closing issue #$issue_number: $tag already includes the latest fixes."
    if [[ -z "$dry_run" ]]; then
      gh api -X POST "repos/$repo/issues/$issue_number/comments" \
        -f body="Wakeful $tag includes .NET $included, which has all .NET 10 security fixes so far. Closing." >/dev/null
      gh api -X PATCH "repos/$repo/issues/$issue_number" -f state=closed -f state_reason=completed >/dev/null
    fi
  fi
  exit 0
fi

latest=$(jq -r '.[0]."release-version"' <<<"$newer")
title="$prefix: .NET $latest security update"

# Suggest the next patch version, e.g. v0.4.0 -> v0.4.1 (not for pre-release tags).
next=""
if [[ "$tag" =~ ^v([0-9]+)\.([0-9]+)\.([0-9]+)$ ]]; then
  next="v${BASH_REMATCH[1]}.${BASH_REMATCH[2]}.$((BASH_REMATCH[3] + 1))"
fi

rows=$(jq -r '.[] | "| [\(."release-version")](\(."release-notes")) | \(."release-date") | \((."cve-list" // []) | map("[\(."cve-id")](\(."cve-url"))") | join(", ")) |"' <<<"$newer")
body=$(cat <<BODY
Wakeful **$tag** (released $released) includes .NET $included. Microsoft has since published these .NET 10 security updates:

| .NET | Date | Security fixes |
| --- | --- | --- |
$rows

\`Wakeful.exe\` includes the .NET runtime, so these fixes reach users only through a new Wakeful release. CI always builds with the newest .NET 10, so no code change is needed: publishing a release${next:+ such as **$next**} is enough.

Not every fix affects Wakeful. The ones that matter most are in networking (\`System.Net.Http\`, used by Check for updates), JSON (\`System.Text.Json\`) and Windows Forms. Each release note above lists what was fixed.

_Opened by the monthly [.NET security check](https://github.com/$repo/actions/workflows/dotnet-check.yml). It updates this issue when a newer update comes out, and closes it after the next Wakeful release._
BODY
)

if [[ -z "$issue_number" ]]; then
  echo "Opening issue: $title"
  if [[ -z "$dry_run" ]]; then
    gh api -X POST "repos/$repo/issues" -f title="$title" -f body="$body" --jq '.html_url'
  fi
elif [[ "$(jq -r '.title' <<<"$issue")" != "$title" ]]; then
  echo "Updating issue #$issue_number: $title"
  if [[ -z "$dry_run" ]]; then
    gh api -X PATCH "repos/$repo/issues/$issue_number" -f title="$title" -f body="$body" >/dev/null
    gh api -X POST "repos/$repo/issues/$issue_number/comments" \
      -f body=".NET $latest is out with more security fixes. The list above is updated." >/dev/null
  fi
else
  echo "Issue #$issue_number is already up to date."
fi

if [[ -n "$dry_run" ]]; then
  printf '\n--- %s ---\n%s\n' "$title" "$body"
fi
