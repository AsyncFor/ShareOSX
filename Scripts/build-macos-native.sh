#!/bin/bash
# Compiles the native part of the macOS port, ShareX.Avalonia/MacOS/Native/*.m. Needs macOS and the Xcode command line tools.
#
# Usage: Scripts/build-macos-native.sh                    Update the prebuilt library in the repository
#        Scripts/build-macos-native.sh OUTPUT ARCH...     Compile to a file, called by ShareX.Avalonia.csproj
#        Scripts/build-macos-native.sh --check            Fail when the prebuilt library is out of date, works everywhere
#
# Builds on other systems, such as GitHub Actions, use the prebuilt library because Apple's SDK is only available on macOS.
# Run the script without arguments and commit the result after changing a source file.

set -euo pipefail

root="$(cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
sources="$root/ShareX.Avalonia/MacOS/Native"
prebuilt="$sources/prebuilt"
export LC_ALL=C

hash_sources() {
    cat "$sources"/*.m "$root/Scripts/build-macos-native.sh" | shasum -a 256 | cut -d ' ' -f 1
}

compile() {
    local output="$1" architecture framework
    local arguments=()
    shift

    for architecture in "$@"; do
        arguments+=(-arch "$architecture")
    done

    for framework in AppKit ApplicationServices AVFoundation Carbon CoreAudio CoreImage CoreMedia CoreVideo ImageIO PDFKit \
        QuartzCore QuickLookThumbnailing ScreenCaptureKit Security ServiceManagement UniformTypeIdentifiers VideoToolbox; do
        arguments+=(-framework "$framework")
    done

    mkdir -p "$(dirname -- "$output")"
    xcrun clang -dynamiclib -fobjc-arc -fvisibility=hidden -O2 -Wall -Werror -mmacosx-version-min=14.0 \
        -install_name @rpath/libsharexmac.dylib "${arguments[@]}" -o "$output" "$sources"/*.m
}

if [[ $# -eq 0 ]]; then
    compile "$prebuilt/libsharexmac.dylib" arm64 x86_64
    hash_sources > "$prebuilt/sources.sha256"
    echo "$prebuilt/libsharexmac.dylib"
elif [[ "$1" == "--check" ]]; then
    if [[ "$(hash_sources)" != "$(cat "$prebuilt/sources.sha256")" ]]; then
        echo "The prebuilt macOS library does not match its sources. Run Scripts/build-macos-native.sh on a Mac and commit the result." >&2
        exit 1
    fi
elif [[ $# -ge 2 ]]; then
    compile "$@"
else
    sed -n '4,6s/^# //p' "${BASH_SOURCE[0]}" >&2
    exit 2
fi
