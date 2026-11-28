#!/usr/bin/env bash
set -euo pipefail
: "${GH_TOKEN:?Set DELTA_PUBLIC_RELEASE_TOKEN in Windows repository Actions secrets}"
repo=deltacoms/deltavpn
[[ "$VERSION" =~ ^(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})\.(0|[1-9][0-9]{0,3})$ ]]
tag="windows-v$VERSION"
exe="DeltaVPN-Setup-$VERSION-x64.exe"
zip="DeltaVPN-Windows-$VERSION-x64.zip"
for name in "$exe" "$zip"; do
  (cd output; read -r hash filename extra < <(tr -d '\r' < "$name.sha256"); [[ "$hash" =~ ^[0-9a-f]{64}$ && "$filename" == "$name" && -z "$extra" ]]; [[ "$(sha256sum "$name" | cut -d ' ' -f1)" == "$hash" ]])
done
python3 -m zipfile -t "output/$zip"
# Never downgrade Windows pointer and never change Android's latest release.
if gh api "repos/$repo/contents/windows-latest.json" > pointer.json 2>/dev/null; then
  old=$(jq -r .content pointer.json | base64 -d | jq -er .version)
  [[ "$old" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]
  [[ "$(printf '%s\n%s\n' "$old" "$VERSION" | sort -V | tail -1)" == "$VERSION" ]]
fi
if gh release view "$tag" -R "$repo" --json isDraft,isPrerelease,assets > existing.json 2>/dev/null; then
  jq -e '.isDraft==false and .isPrerelease==false' existing.json >/dev/null
  mkdir -p existing
  for name in "$exe" "$exe.sha256" "$zip" "$zip.sha256"; do
    gh release download "$tag" -R "$repo" -D existing -p "$name"
    cmp "output/$name" "existing/$name"
  done
else
  gh release create "$tag" -R "$repo" --target main --draft --latest=false --title "Delta VPN Windows $VERSION | Windows x64" --notes-file THIRD-PARTY.md
  gh release upload "$tag" -R "$repo" "output/$exe" "output/$exe.sha256" "output/$zip" "output/$zip.sha256"
  gh release edit "$tag" -R "$repo" --draft=false --prerelease=false --latest=false
fi
gh release view "$tag" -R "$repo" --json isDraft,isPrerelease,assets | jq -e --arg exe "$exe" --arg zip "$zip" '.isDraft==false and .isPrerelease==false and ([.assets[].name]|sort)==([$exe,$zip,($exe+".sha256"),($zip+".sha256")]|sort)' >/dev/null
python3 scripts/public-index.py windows "$VERSION"
echo "Windows published: https://github.com/$repo/releases/tag/$tag"
