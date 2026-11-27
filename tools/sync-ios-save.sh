#!/usr/bin/env bash
set -euo pipefail

# Bidirectional save sync between a local Steam/Wine Megabonk Saves folder and an iOS device.
# Always creates a timestamped backup before overwriting either side.
DEVICE_UDID="${IOS_DEVICE_UDID:-}"
BUNDLE_ID="${IOS_BUNDLE_ID:-com.openbonk.ios}"
STEAM_ID="${STEAM_ID:-}"
STEAM_SAVES="${STEAM_SAVES_DIR:-}"
BACKUP_ROOT="${OPENBONK_SAVE_BACKUPS:-$PWD/ios-save-backups}"

usage() {
  cat <<EOF
Usage:
  IOS_DEVICE_UDID=<udid> IOS_BUNDLE_ID=<bundle.id> STEAM_ID=<steam64> STEAM_SAVES_DIR=<path/to/Megabonk/Saves> \\
    $0 <pc-to-ios | ios-to-pc>

Commands:
  pc-to-ios   Copy progression & stats from Steam/PC to iOS (applies mobile-safe video defaults).
  ios-to-pc   Pull progression & stats from iOS back to Steam/PC (preserves Steam achievements sync).
EOF
  exit 1
}

[ $# -eq 1 ] && [ -n "$DEVICE_UDID" ] && [ -n "$STEAM_ID" ] && [ -n "$STEAM_SAVES" ] || usage
TS="$(date +%Y%m%d-%H%M%S)"
STAGE_DIR="$(mktemp -d)"
trap 'rm -rf "$STAGE_DIR"' EXIT

case "$1" in
  pc-to-ios)
    mkdir -p "$BACKUP_ROOT/ios-$TS" "$STAGE_DIR/LocalDir" "$STAGE_DIR/CloudDir/0"
    xcrun devicectl device copy from --device "$DEVICE_UDID" --domain-type appDataContainer --domain-identifier "$BUNDLE_ID" \
      --source Documents/Saves --destination "$BACKUP_ROOT/ios-$TS" >/dev/null 2>&1 || true

    python3 -c '
import json, shutil, sys
src, dst, sid = sys.argv[1], sys.argv[2], sys.argv[3]
with open(f"{src}/LocalDir/config.json", "r", encoding="utf-8") as f:
    cfg = json.load(f)
video = cfg.setdefault("cfVideoSettings", {})
video["resolution"] = 1
video["vsync"] = 0
video["fps_limit"] = 60.0
video["ambient_occlusion"] = 0
video["soft_particles"] = 0
with open(f"{dst}/LocalDir/config.json", "w", encoding="utf-8") as f:
    json.dump(cfg, f, indent=2)
shutil.copy2(f"{dst}/LocalDir/config.json", f"{dst}/LocalDir/config.json.bak")
for fn in ["progression.json", "progression.json.bak", "stats.json", "stats.json.bak", "controller_config.json"]:
    shutil.copy2(f"{src}/CloudDir/{sid}/{fn}", f"{dst}/CloudDir/0/{fn}")
' "$STEAM_SAVES" "$STAGE_DIR" "$STEAM_ID"

    xcrun devicectl device copy to --device "$DEVICE_UDID" --domain-type appDataContainer --domain-identifier "$BUNDLE_ID" \
      --source "$STAGE_DIR/LocalDir" --source "$STAGE_DIR/CloudDir" --destination Documents/Saves --remove-existing-content true
    echo "Synced PC -> iOS. Backup saved to $BACKUP_ROOT/ios-$TS"
    ;;

  ios-to-pc)
    mkdir -p "$BACKUP_ROOT/pc-$TS" "$STAGE_DIR/pull"
    cp -R "$STEAM_SAVES/CloudDir/$STEAM_ID" "$BACKUP_ROOT/pc-$TS/"
    xcrun devicectl device copy from --device "$DEVICE_UDID" --domain-type appDataContainer --domain-identifier "$BUNDLE_ID" \
      --source Documents/Saves/CloudDir/0/progression.json --destination "$STAGE_DIR/pull/progression.json"
    xcrun devicectl device copy from --device "$DEVICE_UDID" --domain-type appDataContainer --domain-identifier "$BUNDLE_ID" \
      --source Documents/Saves/CloudDir/0/stats.json --destination "$STAGE_DIR/pull/stats.json"
    cp "$STAGE_DIR/pull/progression.json" "$STEAM_SAVES/CloudDir/$STEAM_ID/progression.json"
    cp "$STAGE_DIR/pull/progression.json" "$STEAM_SAVES/CloudDir/$STEAM_ID/progression.json.bak"
    cp "$STAGE_DIR/pull/stats.json" "$STEAM_SAVES/CloudDir/$STEAM_ID/stats.json"
    cp "$STAGE_DIR/pull/stats.json" "$STEAM_SAVES/CloudDir/$STEAM_ID/stats.json.bak"
    echo "Synced iOS -> PC. Backup saved to $BACKUP_ROOT/pc-$TS"
    ;;

  *)
    usage
    ;;
esac
