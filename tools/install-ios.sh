#!/usr/bin/env bash
set -euo pipefail

# Generic Xcode Release build + install helper for a connected iOS device.
# Provide your own Xcode project output path, device UDID, and Apple Developer Team ID.
XCODE_PROJ="${OPENBONK_XCODE_PROJ:-}"
DERIVED="${OPENBONK_DERIVED_DATA:-}"
DEVICE_UDID="${IOS_DEVICE_UDID:-}"
TEAM_ID="${IOS_TEAM_ID:-}"

usage() {
  cat <<EOF
Usage:
  IOS_DEVICE_UDID=<udid> IOS_TEAM_ID=<team_id> OPENBONK_XCODE_PROJ=<path/to/Unity-iPhone.xcodeproj> $0

Optional env vars:
  OPENBONK_DERIVED_DATA   Custom Xcode DerivedData directory (default: sibling DerivedData)

Tip: Find your connected iPhone UDID with:
  xcrun devicectl list devices
EOF
  exit 1
}

[ -n "$XCODE_PROJ" ] && [ -n "$DEVICE_UDID" ] && [ -n "$TEAM_ID" ] || usage
if [ -z "$DERIVED" ]; then
  DERIVED="$(cd "$(dirname "$XCODE_PROJ")/.." && pwd)/DerivedData"
fi

xcodebuild \
  -project "$XCODE_PROJ" \
  -scheme Unity-iPhone \
  -configuration Release \
  -destination "id=$DEVICE_UDID" \
  -derivedDataPath "$DERIVED" \
  DEVELOPMENT_TEAM="$TEAM_ID" \
  CODE_SIGN_STYLE=Automatic \
  -allowProvisioningUpdates \
  build

APP_PATH="$DERIVED/Build/Products/Release-iphoneos/Megabonk.app"
xcrun devicectl device install app --device "$DEVICE_UDID" "$APP_PATH"
echo "Installed on iOS device ($DEVICE_UDID): $APP_PATH"
