#!/bin/bash
# Builds ShareX.app for macOS.
#
# Usage: Scripts/build-macos.sh [arm64|x64] [Debug|Release]
#
# The bundle is signed with the identity in SHAREX_SIGN_IDENTITY, or ad hoc when it is unset. Ad hoc signatures
# change on every build, so macOS forgets the permissions granted to ShareX (screen recording, accessibility, ...).
# A stable identity, such as a self signed or Apple Development certificate, avoids that.

set -euo pipefail

usage() {
    echo "Usage: $0 [arm64|x64] [Debug|Release]" >&2
    exit 2
}

[[ $# -le 2 ]] || usage
[[ "$(uname -s)" == "Darwin" ]] || { echo "This script runs on macOS only." >&2; exit 1; }

default_arch="arm64"
[[ "$(uname -m)" == "x86_64" ]] && default_arch="x64"

arch="${1:-$default_arch}"
configuration="${2:-Release}"

case "$arch" in
    arm64) platform="ARM64" ;;
    x64) platform="x64" ;;
    *) usage ;;
esac

[[ "$configuration" == "Debug" || "$configuration" == "Release" ]] || usage

# Building through a symbolic link breaks transitive project references, so use the physical path.
root="$(cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
cd -- "$root"

project="$root/ShareX/ShareX.csproj"
output="$root/artifacts/macos"
publish="$output/publish-$arch"
app="$output/ShareX.app"
contents="$app/Contents"
entitlements="$root/ShareX/MacOS/ShareX.entitlements"
identity="${SHAREX_SIGN_IDENTITY:--}"

rm -rf -- "$publish" "$app"

dotnet publish "$project" --configuration "$configuration" --runtime "osx-$arch" --self-contained true \
    -p:Platform="$platform" --output "$publish"

version="$(dotnet msbuild "$project" -getProperty:Version -p:Configuration="$configuration" -p:Platform="$platform")"

mkdir -p "$contents/MacOS" "$contents/Resources"
ditto "$publish" "$contents/MacOS"

cp "$root/ShareX/MacOS/Info.plist" "$contents/Info.plist"
plutil -replace CFBundleShortVersionString -string "$version" "$contents/Info.plist"
plutil -replace CFBundleVersion -string "$version" "$contents/Info.plist"

# Icon
work="$(mktemp -d)"
trap 'rm -rf -- "$work"' EXIT

# sips reads the largest image of an icon file.
sips -s format png "$root/ShareX/ShareX_Icon.ico" --out "$work/icon.png" >/dev/null

iconset="$work/ShareX.iconset"
mkdir "$iconset"

for size in 16 32 128 256 512; do
    sips -z "$size" "$size" "$work/icon.png" --out "$iconset/icon_${size}x${size}.png" >/dev/null
    sips -z "$((size * 2))" "$((size * 2))" "$work/icon.png" --out "$iconset/icon_${size}x${size}@2x.png" >/dev/null
done

iconutil -c icns "$iconset" -o "$contents/Resources/ShareX.icns"

# codesign treats everything in Contents/MacOS as code and rejects data directories there (models, satellite
# resources, names containing dots). Keep them in Contents/Resources and link them back to where the app looks.
for directory in "$contents/MacOS"/*/; do
    [[ -d "$directory" ]] || continue
    directory="${directory%/}"
    name="${directory##*/}"
    mv "$directory" "$contents/Resources/$name"
    ln -s "../Resources/$name" "$directory"
done

# Signing
xattr -cr "$app"

sign() {
    codesign --force --sign "$identity" --options runtime "$@"
}

is_macho() {
    [[ "$(file -b "$1")" == Mach-O* ]]
}

# Nested code first: libraries, then helper executables, which need the entitlements of a .NET process.
while IFS= read -r -d '' path; do
    if is_macho "$path" && [[ "$(file -b "$path")" != *executable* ]]; then
        sign "$path"
    fi
done < <(find "$contents" -type f -print0)

# The remaining files in Contents/MacOS (managed assemblies, configuration) have to be signed too.
# The main executable is signed with the bundle.
while IFS= read -r -d '' path; do
    [[ "$path" == "$contents/MacOS/ShareX" ]] && continue

    if ! is_macho "$path"; then
        sign "$path"
    elif [[ "$(file -b "$path")" == *executable* ]]; then
        sign --entitlements "$entitlements" "$path"
    fi
done < <(find "$contents/MacOS" -type f -print0)

sign --entitlements "$entitlements" "$app"

codesign --verify --deep --strict "$app"

echo "$app"
