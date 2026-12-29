#!/bin/sh
# Cuphead's native macOS build. Proton uses the Windows package instead.
set -eu
fail() { printf '%s\n' "$*" >&2; exit 1; }
[ "$(uname -s)" = Darwin ] || fail 'On Linux use the Windows ZIP and the Proton launch option in the README.'
root=$(CDPATH= cd -P "$(dirname "$0")" && pwd)
cd "$root"

app="$root/Cuphead.app"
case "${1:-}" in
    *.app|*.app/) app=${1%/}; shift ;;
    *.app/Contents/MacOS/*) app=${1%/Contents/MacOS/*}; shift ;;
esac
[ -d "$app" ] || fail "Could not find $app. Place this launcher next to Cuphead.app."
name=$(defaults read "$app/Contents/Info" CFBundleExecutable) || fail "Cannot read $app/Contents/Info.plist"
game="$app/Contents/MacOS/$name"
[ -x "$game" ] || fail "Cannot run $game"
loader="$root/libdoorstop.dylib"
preloader="$root/BepInEx/core/BepInEx.Preloader.dll"
[ -f "$loader" ] && [ -f "$preloader" ] || fail 'Incomplete BepInEx installation. Extract the full macOS package beside Cuphead.app.'

# As in BepInEx 5.4.23.6, give DYLD variables to arch via -e, preserving
# libraries that Steam provides for the overlay.
inherited=${DYLD_INSERT_LIBRARIES:-${STEAM_DYLD_INSERT_LIBRARIES:-}}
export DOORSTOP_ENABLED=1
export DOORSTOP_TARGET_ASSEMBLY="$preloader"
export ARCHPREFERENCE="arm64,x86_64"
exec arch -e "DYLD_LIBRARY_PATH=$root${DYLD_LIBRARY_PATH:+:$DYLD_LIBRARY_PATH}" \
    -e "DYLD_INSERT_LIBRARIES=$loader${inherited:+:$inherited}" "$game" "$@"
