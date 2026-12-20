#!/usr/bin/env bash
# The version a merge to main releases, checked before anything is published: by the main pipeline, and by the pull
# request's checks when the pull request goes to main - a merge there cannot be taken back. It is the project's
# <VersionPrefix>, with no tag of it yet, above the last release and with its section in CHANGELOG.md. Writes version=
# and previous= (the last release's tag) to $GITHUB_OUTPUT.
# Usage: release-version.sh <the project whose VersionPrefix is the version> [<a version instead of the project's>]
set -euo pipefail
version=${2:-$(dotnet msbuild "$1" -getProperty:VersionPrefix)}
if git rev-parse -q --verify "refs/tags/v$version" >/dev/null; then
  echo "::error::v$version is released already - raise <VersionPrefix>"
  exit 1
fi
last=$(git tag --list 'v*' --sort=-version:refname | sed -n 1p)
if [ -n "$last" ] && [ "$(printf '%s\n' "$last" "v$version" | sort -V | tail -n 1)" != "v$version" ]; then
  echo "::error::$version is not above the last release, $last"
  exit 1
fi
if ! grep -q "^## \[${version//./\\.}\]" CHANGELOG.md; then
  echo "::error::CHANGELOG.md has no section for $version - the release's page is made of it"
  exit 1
fi
echo "version=$version" >> "${GITHUB_OUTPUT:-/dev/null}"
echo "previous=$last" >> "${GITHUB_OUTPUT:-/dev/null}"
