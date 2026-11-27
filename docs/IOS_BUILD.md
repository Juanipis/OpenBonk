# OpenBonk Native iOS Port

Unofficial native iOS port built on top of [OpenBonk](https://github.com/martin2844/OpenBonk).

> **Bring your own game copy:** This repository contains **source code, shaders, editor build scripts, and native iOS bindings only**. No Megabonk game assets, binaries, textures, audio, scenes, or saves are included. Every user must supply their own legally purchased Steam copy of Megabonk to build locally.

## Highlights

- **Native GameController & CoreHaptics (`OpenBonkIOSController.mm` / `IOSControllerBridge.cs`)**: Supports MFi / USB-C / Bluetooth controllers (Xbox, PlayStation, Switch / GameSir) with persistent `CHHapticEngine` vibration and iOS Game Mode (`GCSupportsGameMode`).
- **Thermal-Aware Performance & Metal Dynamic Resolution**:
  - 3D scene scales via `ScalableBufferManager` (`60% / 75% / 85% / 100%`) while UI stays crisp at native Retina resolution.
  - Automatic thermal throttling (`NSProcessInfoThermalState`) with 60s hysteresis (caps to 40 FPS on `Critical`, a clean 120 Hz ProMotion divisor).
  - Texture pipeline optimized for iOS (`RGBA32` for UI/pixel icons/ramps, `ASTC_4x4` for 3D world textures, preserving `Alpha8` TMP SDF fonts).
  - Massive-horde / Final Swarm optimizations (incremental enemy pool prewarming, dynamic enemy shadow disabling >180 enemies, NonAlloc raycasts/overlaps, damage-number & hit-SFX frame caps, `Time.maximumDeltaTime = 0.1f`).
- **Mobile UI & Visual Polish**:
  - Horizontal Safe Area insets for Dynamic Island while keeping full-width XP bar and full-screen dimmed encounter backdrops.
  - Playable character outline restoration (`PlayerRenderer.cs`) and fixed top-down boss/portal minimap arrows (`MinimapCamera.cs`, 512×512 `MinimapTexture`).
- **Mid-Run Save & Resume + Auto Slow-Motion Grace (`IOSRunSaveManager.cs`)**:
  - Safe-state checkpointing on pause, backgrounding, and periodic gameplay intervals, with full inventory/weapon/tome/item/passive/timer/chest-price reconstruction inside the live scene.
  - Automatic native slow-motion (`0.35x` for `2.5s`) + `2.5s` invulnerability grace whenever returning from iOS backgrounding, controller disconnect, or a resumed saved run.

## Requirements

- macOS with **Xcode** (tested with iOS 15+ SDK / iPhone 17 Pro)
- **Unity 2023.2.22f1** with the **iOS Build Support** module
- An **AssetRipper** export of your own Steam copy of Megabonk (`Megabonk_Data`)
- Python 3 and an Apple Developer account (Free Personal Team or paid) for signing on your own device

## Build & Install

1. **Build the open-source Lua 5.4 static library for iOS arm64:**
   ```bash
   ./tools/build-ios-lua.sh
   ```

2. **Assemble the Unity workspace and export the Xcode project (using your own local AssetRipper export):**
   ```bash
   python3 tools/build-ios-xcode.py \
     --base-project /path/to/your/AssetRipper/ExportedProject \
     --unity /Applications/Unity/Hub/Editor/2023.2.22f1/Unity.app/Contents/MacOS/Unity \
     --output /path/to/ios-build \
     --bundle-id com.yourname.megabonk \
     --team-id YOUR_APPLE_TEAM_ID
   ```

3. **Compile (`IL2CPP Master`) and install to your connected iPhone/iPad:**
   ```bash
   xcrun devicectl list devices   # copy your device UDID
   IOS_DEVICE_UDID=<UDID> \
   IOS_TEAM_ID=<TEAM_ID> \
   OPENBONK_XCODE_PROJ=/path/to/ios-build/ios/OpenBonk-xcode/Unity-iPhone.xcodeproj \
   ./tools/install-ios.sh
   ```

4. **(Optional) Sync saves between your Steam/PC copy and iOS:**
   ```bash
   IOS_DEVICE_UDID=<UDID> \
   IOS_BUNDLE_ID=com.yourname.megabonk \
   STEAM_ID=<YOUR_STEAM64_ID> \
   STEAM_SAVES_DIR="/path/to/Megabonk/Saves" \
   ./tools/sync-ios-save.sh ios-to-pc   # or pc-to-ios
   ```
