#!/usr/bin/env bash
# The version a merge to main releases, checked before anything is published: by the release on the merge, and by the
# pull request's checks when the pull request goes to main - a merge there cannot be taken back. It is the project's
# <VersionPrefix>, with no tag of it yet, above the last release and with its section in CHANGELOG.md, and the section
# before it is the last release's: GitHub keeps one pending run of a release and drops the one before it for the next,
# so a release that never ran is run first. The release names its commit (RELEASE_COMMIT): the version's tag on that
# very commit is a release cut short after its tag, run again to finish it; on any other commit the version is taken. A
# shared pipeline names the commit it checked this script out at (SCRIPTS_COMMIT), and the script runs only from it.
# Writes version=, previous= (the release before it) and tagged= (true when its tag stands already) to $GITHUB_OUTPUT.
# One text in every repository that runs it.
# Usage: release-version.sh <the project whose VersionPrefix is the version> [<a version instead of the project's>]
set -euo pipefail
# An empty commit would have checked out the default branch instead, with no word of it.
if [ -n "${SCRIPTS_COMMIT+set}" ] && [ "$(git -C "$(dirname "$0")" rev-parse HEAD)" != "${SCRIPTS_COMMIT:-none}" ]; then
  echo "::error::the shared scripts are not at the commit the pipeline runs from (${SCRIPTS_COMMIT:-none named})"
  exit 1
fi
version=${2:-$(dotnet msbuild "$1" -getProperty:VersionPrefix)}
tagged=false
if git rev-parse -q --verify "refs/tags/v$version" >/dev/null; then
  if [ -z "${RELEASE_COMMIT:-}" ] || [ "$(git rev-parse "v$version^{commit}")" != "$RELEASE_COMMIT" ]; then
    echo "::error::v$version is released already - raise <VersionPrefix>"
    exit 1
  fi
  tagged=true
fi
last=$(git tag --list 'v*' --sort=-version:refname | { grep -vx "v$version" || true; } | sed -n 1p)
if [ -n "$last" ] && [ "$(printf '%s\n' "$last" "v$version" | sort -V | tail -n 1)" != "v$version" ]; then
  echo "::error::$version is not above the last release, $last"
  exit 1
fi
if ! grep -q "^## \[${version//./\\.}\]" CHANGELOG.md; then
  echo "::error::CHANGELOG.md has no section for $version - the release's page is made of it"
  exit 1
fi
before=$(awk -v v="$version" 'index($0, "## [" v "]") == 1 {found = 1; next}
  found && /^## \[/ {sub(/^## \[/, ""); sub(/\].*/, ""); print; exit}' CHANGELOG.md)
if [ "${before:+v$before}" != "$last" ]; then
  if [ -n "$before" ] && ! git rev-parse -q --verify "refs/tags/v$before" >/dev/null; then
    echo "::error::$before has its section but no tag - its release never ran: run it first"
  else
    echo "::error::the section before $version is ${before:-none}, but the last release is ${last:-none}"
  fi
  exit 1
fi
echo "version=$version" >> "${GITHUB_OUTPUT:-/dev/null}"
echo "previous=$last" >> "${GITHUB_OUTPUT:-/dev/null}"
echo "tagged=$tagged" >> "${GITHUB_OUTPUT:-/dev/null}"
