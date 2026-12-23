#!/usr/bin/env bash
# Compiles ShareX's screen recorder for macOS, ShareX.ScreenRecordingLib.MacOS/Native/recorder.m. Needs macOS and Xcode or its
# command line tools.
#
# Usage: Scripts/build-macos-recorder.sh                    Compile a universal library into Native/prebuilt
#        Scripts/build-macos-recorder.sh OUTPUT ARCH...     Compile to a file, called by ShareX.ScreenRecordingLib.MacOS.csproj
#        Scripts/build-macos-recorder.sh --check            Fail when the prebuilt library is out of date, works everywhere
#
# The repository does not have to contain a prebuilt library. Hosts without Xcode (Linux, Windows) build ShareX without the
# recorder, and it then records with FFmpeg. To give such builds the recorder, run the script without arguments on a Mac and
# keep the two files in Native/prebuilt, updating them whenever recorder.m or this script changes.

set -euo pipefail

root="$(cd -P -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
sources="$root/ShareX.ScreenRecordingLib.MacOS/Native"
prebuilt="$sources/prebuilt"
export LC_ALL=C

hash_sources() {
    local hash=(shasum -a 256)
    command -v shasum >/dev/null || hash=(sha256sum)
    cat "$sources"/*.m "$root/Scripts/build-macos-recorder.sh" | "${hash[@]}" | cut -d ' ' -f 1
}

compile() {
    local output="$1" architecture framework
    local arguments=()
    shift

    for architecture in "$@"; do
        arguments+=(-arch "$architecture")
    done

    for framework in AVFoundation CoreGraphics CoreImage CoreMedia CoreVideo Foundation ScreenCaptureKit VideoToolbox; do
        arguments+=(-framework "$framework")
    done

    mkdir -p "$(dirname -- "$output")"
    xcrun clang -dynamiclib -fobjc-arc -fvisibility=hidden -O2 -Wall -Werror -mmacosx-version-min=14.0 \
        -install_name @rpath/libsharexrecorder.dylib "${arguments[@]}" -o "$output" "$sources"/*.m
}

if [[ $# -eq 0 ]]; then
    compile "$prebuilt/libsharexrecorder.dylib" arm64 x86_64
    hash_sources > "$prebuilt/sources.sha256"
    echo "$prebuilt/libsharexrecorder.dylib"
elif [[ "$1" == "--check" ]]; then
    if [[ -f "$prebuilt/libsharexrecorder.dylib" && "$(hash_sources)" != "$(cat "$prebuilt/sources.sha256" 2>/dev/null)" ]]; then
        echo "The prebuilt macOS recorder does not match its sources. Run Scripts/build-macos-recorder.sh on a Mac." >&2
        exit 1
    fi
elif [[ $# -ge 2 ]]; then
    compile "$@"
else
    sed -n 's/^# \(Usage:.*\)/\1/p; s/^# \(  *Scripts\/.*\)/\1/p' "${BASH_SOURCE[0]}" >&2
    exit 2
fi
