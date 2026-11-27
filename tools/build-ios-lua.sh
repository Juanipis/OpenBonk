#!/usr/bin/env bash
set -euo pipefail

# Compiles Lua 5.4 + OpenBonk's native/lua/megabonk_lua.c into a static arm64 iOS library.
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
LUA_TARBALL="$ROOT/native/lua/lua-5.4.9.tar.gz"
BRIDGE_C="$ROOT/native/lua/megabonk_lua.c"
OUT_LIB="${1:-$ROOT/unity/OpenBonk/Assets/Plugins/iOS/libmegabonk_lua.a}"

SDK="$(xcrun --sdk iphoneos --show-sdk-path)"
CC="$(xcrun --sdk iphoneos --find clang)"
AR="$(xcrun --sdk iphoneos --find ar)"
RANLIB="$(xcrun --sdk iphoneos --find ranlib)"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

tar -xzf "$LUA_TARBALL" -C "$TMP_DIR"
LUA_SRC="$(find "$TMP_DIR" -maxdepth 2 -type d -name src | head -n 1)"
if [ -z "$LUA_SRC" ]; then
  echo "ERROR: Lua src directory not found in $LUA_TARBALL" >&2
  exit 1
fi

CFLAGS=(
  -arch arm64
  -isysroot "$SDK"
  -miphoneos-version-min=15.0
  -O2
  -fPIC
  -DLUA_USE_IOS
  -I"$LUA_SRC"
)

OBJ_DIR="$TMP_DIR/obj"
mkdir -p "$OBJ_DIR"

for cfile in "$LUA_SRC"/*.c; do
  base="$(basename "$cfile")"
  case "$base" in
    lua.c|luac.c|onelua.c) continue ;;
  esac
  "$CC" "${CFLAGS[@]}" -c "$cfile" -o "$OBJ_DIR/${base%.c}.o"
done

"$CC" "${CFLAGS[@]}" -c "$BRIDGE_C" -o "$OBJ_DIR/megabonk_lua.o"

mkdir -p "$(dirname "$OUT_LIB")"
rm -f "$OUT_LIB"
"$AR" rcs "$OUT_LIB" "$OBJ_DIR"/*.o
"$RANLIB" "$OUT_LIB"
echo "Built iOS static library: $OUT_LIB"
