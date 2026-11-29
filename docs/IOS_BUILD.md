# OpenBonk Native iOS Port — Build & Feature Guide

Unofficial native iOS port built on top of [martin2844/OpenBonk](https://github.com/martin2844/OpenBonk).

> **Bring your own game copy:** This repository contains **source code, shaders, editor build scripts, and native iOS bindings only**. No Megabonk game assets, binaries, textures, audio, scenes, or saves are included. Every user must supply their own legally purchased Steam copy of Megabonk to build locally.

---

## Highlights

### 1. Mid-Run Save & Native `Continue` (`IOSRunSaveManager.cs`)
- **Native Main Menu `Continue` / `Continuar` button** with an anchored info subtitle (`Character · Map · Lv. X · mm:ss`) localized in English and Spanish.
- **Deterministic map continuity on resume (fresh maps on new runs)**:
  - New runs and stage transitions mix `Guid.NewGuid()` so every new run/stage gets a brand-new random map.
  - Resuming replays the exact `mapSeed`, `tileSeed`, generation counts (chests, `Beacon` extra shrines, `Pumpkin` extra pots), and per-phase `UnityEngine.Random` + `Utility.MyRandom` seeds across Forest (`Tiles`), Desert (`ProceduralMesh`), and Graveyard (exiting crypt mode cleanly via `StopDungeon()` when resuming outdoors).
  - Protected by a 12-anchor layout check (`ChargeShrine` + `InteractableChest`) so consumed items are never mistakenly removed on a mismatched layout.
- **Complete world & combat persistence (`v4` schema)**:
  - **Consumed interactables**: Chests, `ChargeShrine` (restored visibly lit with raised rune stone and `Beacon` healing zone, recorded only after reward triggers), Greed, Cursed, Magnet, Moai, Balance, completed Challenge shrines, Shady Guy, and broken pots (`InteractablePot`: normal, big, silver, pumpkins).
  - **Active bosses**: Saves every live Timeline Mini-Boss (`SummonerMiniboss`) and Stage Boss (`StageBoss`, including multiple cursed bosses) with exact `hp`, `maxHp`, `controlHp`, boss health bar (`TargetOfInterestUi`), and safe ground position; defeated stage bosses and opened portals restore cleanly without re-firing achievements or speedrun modifiers.
  - **Enemy & Swarm progression**: Saves the unlocked `StageSummoner` enemy roster, remaining `minibossPool`, active mid-stage `SwarmSummoner` duration/types, and a compact histogram of all live non-boss enemies (regular, elite, and `1.3x HP / 1.2x speed` swarm mobs), rapidly repopulating the horde in a smooth ~1.5 s 360° burst on resume so quitting never wipes a swarm.
  - **Player build**: Exact transform, weapons + upgrade offers, tomes, items, level-derived passives, `DemonicSoul`/`DemonicBlood` stacks, permanent stats, gold, chest price counter, banish/refresh/skip counters, and `RunUnlockables`.
- **2.5 s Resume Grace Shield**: Clean invulnerability window with a top-center HUD bar (`SHIELD` / `ESCUDO`) refreshed right as gameplay starts — no stuck slow-motion filters.

### 2. Final Swarm Performance & Thermals
- **GPU Instancing for `MK_Toon` enemy shaders**: `#pragma multi_compile_instancing` + `UNITY_INSTANCING_BUFFER` across `ForwardBase`, `Always` (Outline), and `ShadowCaster`, paired with `SetPropertyBlock(null)` when enemies have no active debuffs.
- **Centralized `AnimatedMeshManager`**: Single `LateUpdate()` ticks visible animated meshes with `cachedRenderer.isVisible` culling and 4-bucket iOS phase quantization.
- **Dynamic horde shadow culling**: Retroactively and persistently disables `shadowCastingMode` on all non-boss enemies once >180 enemies are active or Final Swarm begins.
- **20 Hz iOS Minimap**: `MinimapCamera` renders manually at 20 Hz on iOS (instant refresh on zoom or app focus), with fixed top-down boss/portal arrow orientation.
- **Metal Dynamic Resolution & Thermal Throttling**:
  - 3D scene scales via `ScalableBufferManager` (`60% / 75% / 85% / 100%`) while UI stays crisp at native Retina resolution.
  - `NSProcessInfoThermalState` monitoring with 60 s hysteresis (caps to 40 FPS on `Critical`, a clean 120 Hz ProMotion divisor).
  - iOS texture pipeline (`RGBA32` for UI/pixel icons/ramps, `ASTC_4x4` for 3D world textures, preserving `Alpha8` TMP SDF fonts), incremental enemy pool prewarming, NonAlloc physics queries, damage-number & hit-SFX frame caps, and `Time.maximumDeltaTime = 0.1f`.

### 3. Native Controls, CoreHaptics & Mobile UX
- **GameController + CoreHaptics (`OpenBonkIOSController.mm` / `IOSControllerBridge.cs`)**:
  - Full support for USB-C / Bluetooth MFi, Xbox, PlayStation, and Switch-mode controllers (tested with GameSir X5 Lite), plus iOS Game Mode (`GCSupportsGameMode`).
  - Motor-differentiated CoreHaptics sharpness, `Transient` (<=0.1 s) vs `Continuous` events, priority guard, 50 ms swarm cooldown, cached `HasHaptics()`, and atomic restart after audio/background interruptions.
- **Automatic Touch Controls (`AndroidTouchControls.cs` / `MyGlyphDisplay.cs`)**: Automatically enables on-screen touch controls when no controller is connected (with a 0.75 s disconnect debounce) and hides them when a gamepad plugs in.
- **Dynamic Landscape Safe Area (`IOSUiReadability.cs`)**: Adjusts horizontal insets dynamically when rotating the iPhone left/right for Dynamic Island while keeping the XP bar full-width and encounter backdrops full-screen.

---

## Requirements

- macOS with **Xcode** (tested on iOS 15+ SDK / iPhone 17 Pro)
- **Unity 2023.2.22f1** with the **iOS Build Support** module
- An **AssetRipper** export of your own legal Steam copy of Megabonk (`Megabonk_Data`)
- Python 3 and an Apple Developer account (Free Personal Team or paid) for signing on your own device

---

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

---

## Notes & Troubleshooting

- **Free Personal Team signing**: Free Apple Developer certificates expire every 7 days; simply re-run `./tools/install-ios.sh` to re-sign without losing your saves (keeps the same `bundle-id`).
- **Device locked during install (`CoreDeviceError 4016`)**: Unlock your iPhone and keep the screen awake while `devicectl` installs over USB or Wi-Fi.
- **Upgrading an existing install**: Mid-run resume saves (`ios_run_resume.json`) are stored inside the app's `Documents/Saves/LocalDir/` container and remain backward-compatible across schema updates, though map-anchor & active-boss persistence activates starting from the first run saved on `v4`.
