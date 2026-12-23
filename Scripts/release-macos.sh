#!/usr/bin/env bash
# Builds the macOS release zip of ShareOSX: ShareX.app from Scripts/package-macos.sh with a bundled FFmpeg, signed ad hoc.
#
#   Scripts/release-macos.sh arm64|x64 VERSION OUTPUT_DIR
#
# Writes OUTPUT_DIR/ShareX-VERSION-macos-ARCH.zip. VERSION must be the one in Directory.Build.props. Runs on Linux and macOS;
# off a Mac, rcodesign (https://github.com/indygreg/apple-platform-rs) has to be in PATH to sign the bundle.
set -euo pipefail

usage() {
  echo "Usage: $0 arm64|x64 VERSION OUTPUT_DIR" >&2
  exit 2
}

fail() {
  echo "$*" >&2
  exit 1
}

[ $# -eq 3 ] || usage
arch="$1"
version="$2"
out="$3"

# Static release builds of FFmpeg 9.1.
case "$arch" in
  arm64)
    ffmpeg_url=https://ffmpeg.martin-riedl.de/download/macos/arm64/1795207104_9.1/ffmpeg.zip
    ffmpeg_sha256=1f66e9a690a7f1c9e60b012379f8869c11818d1797f45b21dbb2f2564ba61ae1
    ffmpeg_arch=arm64
    ;;
  x64)
    ffmpeg_url=https://ffmpeg.martin-riedl.de/download/macos/amd64/1795212433_9.1/ffmpeg.zip
    ffmpeg_sha256=35b3d82cccc2c1d644d49d15f5e57eb913a08ef68f798042c90eecec62c51f1e
    ffmpeg_arch=x86_64
    ;;
  *) usage ;;
esac

repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
entitlements="$repo/Scripts/macos/ShareX.entitlements"

if [ "$(uname -s)" = Darwin ]; then
  darwin=true
else
  darwin=false
  command -v rcodesign >/dev/null || fail "rcodesign is required to sign ShareX.app."
fi

# The recorder library is built on a Mac and committed, so a release must not pair it with newer sources.
"$repo/Scripts/build-macos-recorder.sh" --check

props_version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/Directory.Build.props" | head -1)"
[ "$props_version" = "$version" ] || fail "Directory.Build.props has version $props_version, not $version."

staging="$(mktemp -d)"
trap 'rm -rf "$staging"' EXIT

# Downloaded first, so a bad download fails before the long build.
curl -fsSL --retry 3 -o "$staging/ffmpeg.zip" "$ffmpeg_url"
if command -v sha256sum >/dev/null; then
  actual="$(sha256sum "$staging/ffmpeg.zip" | cut -d ' ' -f 1)"
else
  actual="$(shasum -a 256 "$staging/ffmpeg.zip" | cut -d ' ' -f 1)"
fi
[ "$actual" = "$ffmpeg_sha256" ] || fail "Wrong SHA-256 for $ffmpeg_url: $actual"

# Upstream's script signs ad hoc on a Mac; this bundle is signed again below.
env -u MACOS_SIGN_IDENTITY "$repo/Scripts/package-macos.sh" "$arch" "$staging/package"

package="$staging/package/ShareX-$version-macos-$arch.zip"
if $darwin; then
  # ditto restores what it stored for extended attributes instead of extracting it as extra files.
  ditto -x -k "$package" "$staging"
else
  unzip -q "$package" -d "$staging"
fi

app="$staging/ShareX.app"
macos="$app/Contents/MacOS"
resources="$app/Contents/Resources"
rm -rf "$app/Contents/_CodeSignature"

# codesign and rcodesign reject files that are not code in Contents/MacOS, so only the programs stay there. Everything else
# moves to Contents/Resources and is linked back to where the programs look for it.
for path in "$macos"/*; do
  name="${path##*/}"
  case "$name" in
    ShareX | ShareX_NativeMessagingHost) ;;
    *)
      [ ! -e "$resources/$name" ] || fail "Contents/Resources/$name already exists."
      mv "$path" "$resources/$name"
      ln -s "../Resources/$name" "$macos/$name"
      ;;
  esac
done

# ShareX looks for an ffmpeg next to the application before anywhere else.
unzip -q "$staging/ffmpeg.zip" ffmpeg -d "$resources"
chmod +x "$resources/ffmpeg"
ln -s ../Resources/ffmpeg "$macos/ffmpeg"

cat >"$resources/FFmpeg-LICENSE.txt" <<EOF
ShareX.app includes the ffmpeg program, FFmpeg 9.1, as a separate program.

FFmpeg is free software, licensed in this build under the GNU General Public License version 3 (GPL v3):
https://www.gnu.org/licenses/gpl-3.0.html

This is the unmodified static release build from https://ffmpeg.martin-riedl.de
($ffmpeg_url).

Source code of FFmpeg 9.1:
https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz
EOF

[ -f "$resources/libsharexrecorder.dylib" ] || fail "The screen recorder library is missing from the bundle."
file -b "$resources/ffmpeg" | grep -q "^Mach-O.*$ffmpeg_arch" || fail "The bundled ffmpeg is not a $ffmpeg_arch program."
# Without these macOS ends ShareX, or refuses it the camera, when a recording uses one.
grep -q NSCameraUsageDescription "$app/Contents/Info.plist" || fail "Info.plist has no NSCameraUsageDescription."
grep -q com.apple.security.device.camera "$entitlements" || fail "The entitlements have no camera access."

if $darwin; then
  xattr -cr "$app"

  sign() {
    codesign --force --sign - --options runtime "$@"
  }

  sign_with_entitlements() {
    sign --entitlements "$entitlements" "$1"
  }
else
  sign() {
    rcodesign sign --code-signature-flags runtime "$@"
  }

  sign_with_entitlements() {
    sign --entitlements-xml-file "$entitlements" "$1"
  }
fi

# Nested code has to be signed before the bundle.
while IFS= read -r -d '' path; do
  case "$(file -b "$path")" in
    Mach-O*executable*) sign_with_entitlements "$path" ;;
    Mach-O*) sign "$path" ;;
  esac
done < <(find "$resources" -type f -print0)

sign_with_entitlements "$macos/ShareX_NativeMessagingHost"
sign_with_entitlements "$app"

if $darwin; then
  codesign --verify --strict --deep "$app"
  plutil -lint "$app/Contents/Info.plist"
else
  python3 -c 'import plistlib, sys; plistlib.load(open(sys.argv[1], "rb"))' "$app/Contents/Info.plist"
fi

[ -f "$app/Contents/_CodeSignature/CodeResources" ] || fail "The bundle was not signed."
for path in "$macos"/*; do
  [ -e "$path" ] || fail "Broken link: $path"
done
[ -x "$macos/ShareX" ] && [ -x "$macos/ShareX_NativeMessagingHost" ] && [ -x "$macos/ffmpeg" ] \
  || fail "A program in the bundle is not executable."

mkdir -p "$out"
out="$(cd "$out" && pwd)"
zip_path="$out/ShareX-$version-macos-$arch.zip"
rm -f "$zip_path"
(cd "$staging" && zip -qry "$zip_path" ShareX.app)
echo "Release package: $zip_path"
