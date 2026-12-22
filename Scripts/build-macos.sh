#!/bin/bash
# Builds ShareX.app for macOS. Runs on macOS and Linux.
#
# Usage: Scripts/build-macos.sh [arm64|x64] [Debug|Release]
#
# On macOS the bundle is signed with the identity in SHAREX_SIGN_IDENTITY, or ad hoc when it is unset. Ad hoc signatures
# change on every build, so macOS forgets the permissions granted to ShareX (screen recording, accessibility, ...).
# A stable identity, such as a self signed or Apple Development certificate, avoids that.
#
# On Linux the native library comes from the repository, see build-macos-native.sh, and the bundle is signed ad hoc with
# rcodesign (https://github.com/indygreg/apple-platform-rs), which has to be in PATH.

set -euo pipefail

usage() {
    echo "Usage: $0 [arm64|x64] [Debug|Release]" >&2
    exit 2
}

[[ $# -le 2 ]] || usage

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

# MSBuild looks for Directory.Build.props and .targets, which case sensitive file systems do not match with these names.
properties=(
    "-p:Configuration=$configuration"
    "-p:Platform=$platform"
    "-p:ShareXTargetOS=macos"
    "-p:DirectoryBuildPropsPath=$root/Directory.build.props"
    "-p:DirectoryBuildTargetsPath=$root/Directory.build.targets"
)

if [[ "$(uname -s)" == "Darwin" ]]; then
    sign() {
        codesign --force --sign "${SHAREX_SIGN_IDENTITY:--}" --options runtime "$@"
    }

    sign_with_entitlements() {
        sign --entitlements "$entitlements" "$1"
    }
else
    command -v rcodesign >/dev/null || { echo "rcodesign is required to sign ShareX.app." >&2; exit 1; }
    Scripts/build-macos-native.sh --check

    sign() {
        rcodesign sign --code-signature-flags runtime "$@"
    }

    sign_with_entitlements() {
        sign --entitlements-xml-file "$entitlements" "$1"
    }
fi

rm -rf -- "$publish" "$app"

dotnet publish "$project" --runtime "osx-$arch" --self-contained true "${properties[@]}" --output "$publish"

version="$(dotnet msbuild "$project" -getProperty:Version "${properties[@]}")"

# Only programs may be in Contents/MacOS, because everything there has to be signed as code. The other files go to
# Contents/Resources and are linked back to where the programs look for them.
mkdir -p "$contents/MacOS" "$contents/Resources"
cp -R "$publish/." "$contents/Resources/"

for path in "$contents/Resources"/*; do
    name="${path##*/}"

    case "$name" in
        ShareX | ShareX_NativeMessagingHost) mv "$path" "$contents/MacOS/$name" ;;
        *) ln -s "../Resources/$name" "$contents/MacOS/$name" ;;
    esac
done

cp "$root/ShareX/MacOS/ShareX.icns" "$contents/Resources/ShareX.icns"
sed "s|<string>0\.0\.0</string>|<string>$version</string>|" "$root/ShareX/MacOS/Info.plist" > "$contents/Info.plist"

[[ "$(uname -s)" == "Darwin" ]] && xattr -cr "$app"

# Nested code has to be signed before the bundle.
while IFS= read -r -d '' path; do
    case "$(file -b "$path")" in
        Mach-O*executable*) sign_with_entitlements "$path" ;;
        Mach-O*) sign "$path" ;;
    esac
done < <(find "$contents/Resources" -type f -print0)

sign_with_entitlements "$contents/MacOS/ShareX_NativeMessagingHost"
sign_with_entitlements "$app"

[[ "$(uname -s)" == "Darwin" ]] && codesign --verify --deep --strict "$app"

echo "$app"
