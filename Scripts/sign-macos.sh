#!/usr/bin/env bash
# Signs a ShareX.app made by Scripts/release-macos.sh, replacing the signatures it has.
#
#   Scripts/sign-macos.sh PATH/ShareX.app
#
# Ad hoc by default. Set SIGNING_CERTIFICATE_FILE (a .p12) and SIGNING_PASSWORD_FILE to sign with a certificate. macOS ties
# permissions such as Screen Recording to the certificate then, instead of to one exact build, so they outlast updates. A
# certificate that is not from Apple does not satisfy Gatekeeper. Certificates and systems other than macOS need rcodesign.
set -euo pipefail

fail() {
  echo "$*" >&2
  exit 1
}

[ $# -eq 1 ] && [ -d "$1/Contents/MacOS" ] || fail "Usage: $0 PATH/ShareX.app"
app="$1"
entitlements="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/macos/ShareX.entitlements"
certificate="${SIGNING_CERTIFICATE_FILE:-}"
darwin=false
[ "$(uname -s)" = Darwin ] && darwin=true

if $darwin; then
  xattr -cr "$app"
fi

if $darwin && [ -z "$certificate" ]; then
  sign() {
    codesign --force --sign - --options runtime "$@"
  }

  sign_with_entitlements() {
    sign --entitlements "$entitlements" "$1"
  }
else
  command -v rcodesign >/dev/null || fail "rcodesign is required."
  identity=()
  if [ -n "$certificate" ]; then
    [ -s "$certificate" ] && [ -s "${SIGNING_PASSWORD_FILE:-}" ] || fail "The signing certificate or its password is missing."
    # Apple's timestamps only matter for certificates from Apple.
    identity=(--p12-file "$certificate" --p12-password-file "$SIGNING_PASSWORD_FILE" --timestamp-url none)
  fi

  sign() {
    rcodesign sign ${identity[@]+"${identity[@]}"} --code-signature-flags runtime "$@"
  }

  sign_with_entitlements() {
    sign --entitlements-xml-file "$entitlements" "$1"
  }
fi

rm -rf "$app/Contents/_CodeSignature"

# Nested code has to be signed before the bundle.
while IFS= read -r -d '' path; do
  case "$(file -b "$path")" in
    Mach-O*executable*) sign_with_entitlements "$path" ;;
    Mach-O*) sign "$path" ;;
  esac
done < <(find "$app/Contents/Resources" -type f -print0)

sign_with_entitlements "$app/Contents/MacOS/ShareX_NativeMessagingHost"
sign_with_entitlements "$app"

if $darwin; then
  codesign --verify --strict --deep "$app"
  plutil -lint "$app/Contents/Info.plist"
else
  python3 -c 'import plistlib, sys; plistlib.load(open(sys.argv[1], "rb"))' "$app/Contents/Info.plist"
fi

[ -f "$app/Contents/_CodeSignature/CodeResources" ] || fail "The bundle was not signed."
