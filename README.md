# OpenBonk — Native iOS Port

[![iOS 15+](https://img.shields.io/badge/iOS-15%2B-007aff?logo=apple&logoColor=white)](docs/IOS_BUILD.md)
[![Graphics: Metal](https://img.shields.io/badge/Graphics-Metal-black?logo=apple&logoColor=white)](docs/IOS_BUILD.md)
[![Build: IL2CPP arm64](https://img.shields.io/badge/Build-IL2CPP%20arm64-333333)](docs/IOS_BUILD.md)
[![Upstream: martin2844/OpenBonk](https://img.shields.io/badge/upstream-martin2844%2FOpenBonk-8b5cf6)](https://github.com/martin2844/OpenBonk)
[![Android 8.0+](https://img.shields.io/badge/Android-8.0%2B-3ddc84?logo=android&logoColor=white)](#upstream-android-project)

**Play Megabonk natively on iPhone and iPad** — built from source on top of [martin2844/OpenBonk](https://github.com/martin2844/OpenBonk) with full Metal rendering, GameController + CoreHaptics, automatic touch controls, massive-horde Final Swarm optimizations, and faithful mid-run **Continue** persistence.

> **Bring your own game copy:** This repository contains **source code, shaders, editor build scripts, and native iOS bindings only**. No Megabonk game assets, binaries, textures, audio, scenes, or saves are included. Every user must provide their own legally owned Steam copy of Megabonk to build and sign locally with Xcode.

[Build & Install on iOS](docs/IOS_BUILD.md) · [iOS Features](#ios-port-features) · [Sync Saves with Steam](#sync-saves-with-steam) · [Upstream Android Project](#upstream-android-project) · [Privacy & Attribution](#privacy-and-attribution)

---

## iOS Port Features

### Faithful Mid-Run Save & Native `Continue` (`Continuar`)
- **Native Main Menu button**: Cloned directly from `Play` with a localized subtitle (`Character · Map · Lv. X · mm:ss`) in English and Spanish.
- **Fresh maps on new runs, exact continuity on Continue**:
  - New runs and portal stage transitions always generate fresh random maps (`Guid`-mixed seeds).
  - Resuming via **Continue** deterministically reconstructs the exact same Forest, Desert, or Graveyard map (`UnityEngine.Random` + seeded `Utility.MyRandom` per generation phase) with 12-anchor layout verification.
- **Persistent world state**:
  - Consumed chests, `ChargeShrine` (restored visually lit with raised rune stone and `Beacon` healing zone), Greed, Cursed, Magnet, Moai, Balance, Challenge shrines, Shady Guy, and broken pots (normal, big, silver, pumpkins) stay consumed across repeated exit/resume cycles.
  - **Active Mini-Bosses and Stage Bosses** (including multiple cursed bosses) respawn with their **exact saved HP, max HP, boss health bar, and position**; defeated bosses and opened stage portals stay open without re-triggering achievements.
  - **Unlocked enemy roster, active Swarms & live horde count** are preserved: active mid-stage Swarms resume with their remaining duration, and all live regular/elite/swarm enemies rapidly surge back in around you (~1.5 s catch-up burst) so exiting can never be used to wipe a swarm.
  - Exact player position, look direction, weapons/upgrades, tomes, items, passives, `DemonicSoul`/`DemonicBlood` stacks, gold, chest prices, banish/refresh/skip counts, and stage/run/swarm timers.
- **Clean 2.5 s Grace Shield HUD**: Resuming grants a 2.5-second invulnerability window with a compact top-center `SHIELD` / `ESCUDO` bar so you can orient yourself without sticky slow-motion filters.

### Final Swarm Performance & Thermals (Tested on iPhone 17 Pro)
- **GPU Instancing on `MK_Toon` enemy shaders** (`#pragma multi_compile_instancing` + `UNITY_INSTANCING_BUFFER`) and clean `MaterialPropertyBlock` resets when enemies have no active debuffs.
- **Centralized `AnimatedMeshManager`**: Replaces hundreds of per-enemy `Update()` calls with a single `LateUpdate()` loop, visibility culling (`isVisible`), and iOS phase quantization.
- **Retroactive & persistent horde shadow culling**: Automatically disables shadows on all active and newly spawned non-boss enemies once >180 enemies are active or Final Swarm begins.
- **20 Hz iOS Minimap rendering**: Manual `MinimapCamera.Render()` at 20 Hz with instant refresh on zoom/focus changes, plus fixed top-down boss/portal arrow orientation.
- **Metal Dynamic Resolution & Thermal Awareness**: `ScalableBufferManager` scales 3D render targets (`60% / 75% / 85% / 100%`) while keeping UI crisp at native Retina resolution; `NSProcessInfoThermalState` monitors thermals with 60 s hysteresis and ProMotion-aligned FPS caps (40 FPS on `Critical`).
- **iOS Texture Pipeline & Allocation Caps**: `RGBA32` for UI/pixel art/ramps, `ASTC_4x4` for 3D world textures, `Alpha8` preserved for TMP SDF fonts, incremental enemy pool prewarming, NonAlloc physics queries, and frame-capped damage numbers & hit SFX.

### Controls, CoreHaptics & Mobile UX
- **Native `GameController` + `CoreHaptics` bridge** (`OpenBonkIOSController.mm`): Plug-and-play support for USB-C / Bluetooth MFi, Xbox, PlayStation, and Switch-mode controllers (e.g., GameSir X5 Lite), plus iOS Game Mode (`GCSupportsGameMode`).
- **Differentiated CoreHaptics**: Distinct sharpness for heavy low-frequency hits vs crisp impacts, `Transient` / `Continuous` events, priority guard, 50 ms swarm cooldown, and atomic recovery after iOS backgrounding/interruptions.
- **Automatic Touch Controls**: On-screen touch overlay activates automatically when no controller is connected (with a 0.75 s disconnect debounce), hides cleanly when a gamepad reconnects, and updates button glyphs dynamically.
- **Dynamic Landscape Safe Area**: Adapts to Dynamic Island / notch when rotating left or right while keeping the XP bar full-width and encounter backdrops edge-to-edge.

---

## Quick Start (Build for Your Own iPhone / iPad)

Requires **macOS + Xcode**, **Unity 2023.2.22f1** (with iOS Build Support), Python 3, an **AssetRipper** export of your own Steam copy of Megabonk, and an Apple Developer account (free Personal Team works).

```bash
# 1. Build Lua 5.4 static library for iOS arm64
./tools/build-ios-lua.sh

# 2. Assemble Unity workspace & export Xcode project (using your local AssetRipper export)
python3 tools/build-ios-xcode.py \
  --base-project /path/to/your/AssetRipper/ExportedProject \
  --unity /Applications/Unity/Hub/Editor/2023.2.22f1/Unity.app/Contents/MacOS/Unity \
  --output /path/to/ios-build \
  --bundle-id com.yourname.megabonk \
  --team-id YOUR_APPLE_TEAM_ID

# 3. Compile IL2CPP Master and install on your connected iPhone/iPad
xcrun devicectl list devices
IOS_DEVICE_UDID=<YOUR_UDID> \
IOS_TEAM_ID=<YOUR_APPLE_TEAM_ID> \
OPENBONK_XCODE_PROJ=/path/to/ios-build/ios/OpenBonk-xcode/Unity-iPhone.xcodeproj \
./tools/install-ios.sh
```

See the full guide in **[docs/IOS_BUILD.md](docs/IOS_BUILD.md)**.

### Sync Saves with Steam

Transfer progression saves bidirectionally between your PC/Steam install and your iOS device:

```bash
IOS_DEVICE_UDID=<YOUR_UDID> \
IOS_BUNDLE_ID=com.yourname.megabonk \
STEAM_ID=<YOUR_STEAM64_ID> \
STEAM_SAVES_DIR="/path/to/Megabonk/Saves" \
./tools/sync-ios-save.sh ios-to-pc   # or pc-to-ios
```

---

## Upstream Android Project

This fork is based on **[martin2844/OpenBonk](https://github.com/martin2844/OpenBonk)** (whose `main` branch is kept unmodified for easy upstream syncing; all iOS port work lives on `ios-port`).

- **Android beta releases & launcher**: [martin2844/OpenBonk Releases](https://github.com/martin2844/OpenBonk/releases)
- **Android installation guides**: [English](docs/install/en.md) · [Español](docs/install/es.md) · [Build quickstart](docs/BUILD_QUICKSTART.md) · [Touch controls](docs/TOUCH_CONTROLS.md) · [Modding guide](docs/MODDING.md)
- **Support the original OpenBonk author**: [Buy Martin a coffee](https://buymeacoffee.com/martin2844)

---

## Privacy and Attribution

- Keep your Steam game files, AssetRipper export, signing keys, and personal saves private — never commit or redistribute them.
- OpenBonk and this iOS port fork are unofficial community projects not affiliated with or endorsed by Megabonk or its developer.
- Game-derived code, shaders, and third-party components have differing provenance; distribution rights remain with their respective owners.
