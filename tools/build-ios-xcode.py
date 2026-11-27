#!/usr/bin/env python3
"""Build an isolated iOS Xcode project from an AssetRipper Steam export."""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parent.parent
TOOLS = ROOT / 'tools'
DEFINES = b'-define:OPENBONK_NO_REWIRED\n-define:OPENBONK_BETA_NO_PROBES\n'

PACKAGE_DLLS = (
    'Newtonsoft.Json.dll', 'Unity.AI.Navigation.dll', 'Unity.Addressables.dll',
    'Unity.Localization.dll', 'Unity.Mathematics.dll', 'Unity.Postprocessing.Runtime.dll',
    'Unity.ProBuilder.KdTree.dll', 'Unity.ProBuilder.Poly2Tri.dll', 'Unity.ProBuilder.dll',
    'Unity.ResourceManager.dll', 'Unity.Splines.dll', 'Unity.TextMeshPro.dll',
    'Unity.VisualScripting.Core.dll', 'UnityEngine.UI.dll'
)


def run_step(label, cmd, env=None):
    print(f'=== {label} ===', flush=True)
    subprocess.run(cmd, env=env, check=True)


def run_unity_method(editor, project, method, log, env_extra=None):
    rsp = project / 'Assets/csc.rsp'
    meta = Path(str(rsp) + '.meta')
    if rsp.exists() or meta.exists() or (project / 'Temp/UnityLockfile').exists():
        raise RuntimeError(f'Workspace locked or dirty before {method}')
    env = os.environ.copy()
    env.update({'OPENBONK_NO_REWIRED_CODE': '1', 'OPENBONK_NO_REWIRED_PLUGINS': '1'})
    if env_extra:
        env.update(env_extra)
    cmd = [
        str(editor), '-batchmode', '-nographics', '-quit',
        '-buildTarget', 'iOS',
        '-projectPath', str(project),
        '-executeMethod', method,
        '-logFile', str(log),
    ]
    fd = os.open(rsp, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
    try:
        with os.fdopen(fd, 'wb') as f:
            f.write(DEFINES)
        status = subprocess.run(cmd, env=env).returncode
    finally:
        if rsp.is_file() and rsp.read_bytes() == DEFINES:
            rsp.unlink()
            if meta.is_file():
                meta.unlink()
    if status:
        raise SystemExit(f'Unity exited with {status} in {method}; see {log}')


def install_ios_plugins(project, plugins_dir):
    backup = project / '.openbonk-original-plugins/Assets/Plugins'
    backup.mkdir(parents=True, mode=0o700, exist_ok=True)
    for name in ('Rewired_Core.dll', 'Coffee.UIParticle.dll', 'com.rlabrecque.steamworks.net.dll'):
        dest = project / 'Assets/Plugins' / name
        if dest.is_file():
            shutil.copy2(dest, backup / name)
        shutil.copyfile(plugins_dir / name, dest)
    for name in PACKAGE_DLLS:
        for suffix in ('', '.meta'):
            p = project / 'Assets/Plugins' / (name + suffix)
            if p.is_file():
                shutil.copy2(p, backup / (name + suffix))
                p.unlink()


def backup_ios_addressables_conflicts(project, backup):
    base = project / 'Assets/StreamingAssets/aa'
    generated = project / 'Library/com.unity.addressables/aa/iOS'
    if not (generated / 'catalog.json').is_file() or not (generated / 'settings.json').is_file():
        raise RuntimeError(f'iOS Addressables not found in {generated}')
    backup.mkdir(mode=0o700, exist_ok=True)
    for gfile in sorted(generated.rglob('*')):
        if not gfile.is_file():
            continue
        rel = gfile.relative_to(generated)
        src = base / rel
        for candidate in (src, src.with_name(src.name + '.meta')):
            if candidate.is_file():
                dst = backup / candidate.relative_to(base)
                dst.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(candidate, dst)
                candidate.unlink()


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--base-project', required=True, type=Path)
    p.add_argument('--unity', required=True, type=Path)
    p.add_argument('--output', required=True, type=Path)
    p.add_argument('--bundle-id', default='com.openbonk.ios')
    p.add_argument('--team-id', default='')
    p.add_argument('--resume-after-import', action='store_true')
    args = p.parse_args()

    base = args.base_project.expanduser().resolve(strict=True)
    editor = args.unity.expanduser().resolve(strict=True)
    out = args.output.expanduser().absolute()
    project = out / 'workspace'
    plugins = out / 'ios/managed-plugins'
    if not args.resume_after_import:
        if out.exists():
            shutil.rmtree(out)
        out.mkdir(parents=True, mode=0o700)
        plugins.parent.mkdir(parents=True, exist_ok=True)

        lua_lib = ROOT / 'unity/OpenBonk/Assets/Plugins/iOS/libmegabonk_lua.a'
        if not lua_lib.is_file():
            run_step('0. Build iOS Lua 5.4 static library', ['bash', str(TOOLS / 'build-ios-lua.sh'), str(lua_lib)])

        run_step('1. Prepare managed plugins', [
            sys.executable, str(TOOLS / 'prepare-managed-plugins.py'),
            '--project', str(base), '--unity', str(editor), '--output', str(plugins)
        ])
        run_step('2. Assemble Unity workspace', [
            sys.executable, str(TOOLS / 'assemble-unity-workspace.py'),
            '--base-project', str(base), '--output', str(project), '--allow-guid-remap'
        ])
        print('=== 3. Install normalized plugins ===', flush=True)
        install_ios_plugins(project, plugins)

        for label, script, extra, optional in [
            ('4. Input axes', 'prepare-android-input.py', ['--backup', str(out / 'input-manager.original.asset')], False),
            ('5. Texture case collisions', 'resolve-unity-texture-case-collisions.py', ['--manifest', str(out / 'texture-renames.json')], True),
            ('6. Passive icons', 'prepare-unity-passive-icons.py', ['--backup', str(out / 'passive-icon-backup')], True),
            ('7. Grass mesh', 'prepare-unity-grass-mesh.py', ['--backup', str(out / 'grass-mesh.original.asset')], False),
            ('8. Material instancing', 'prepare-unity-material-instancing.py', ['--backup', str(out / 'material-instancing-backup')], False),
            ('9. Desert edges', 'prepare-unity-desert-edges.py', ['--backup', str(out / 'desert-edge-backup')], False),
            ('10. RootFX', 'prepare-unity-rootfx.py', ['--backup', str(out / 'rootfx.original.prefab')], False),
            ('11. Manager placeholders', 'prepare-unity-manager-placeholders.py', ['--backup', str(out / 'manager-scene-backup')], False),
            ('12. Remove water probes', 'prepare-unity-remove-water-probes.py', ['--backup', str(out / 'water-probe-backup')], False),
        ]:
            try:
                run_step(label, [sys.executable, str(TOOLS / script), '--project', str(project), *extra])
            except subprocess.CalledProcessError:
                if not optional:
                    raise
                print(f'Skipping optional macOS/Windows-already-clean step: {label}', flush=True)

        print('=== 13. Import Unity workspace (iOS target) ===', flush=True)
        rsp = project / 'Assets/csc.rsp'
        meta = Path(str(rsp) + '.meta')
        env = os.environ.copy()
        env.update({'OPENBONK_NO_REWIRED_CODE': '1', 'OPENBONK_NO_REWIRED_PLUGINS': '1'})
        fd = os.open(rsp, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600)
        try:
            with os.fdopen(fd, 'wb') as f:
                f.write(DEFINES)
            import_log = out / 'import.log'
            subprocess.run([
                str(editor), '-batchmode', '-nographics', '-quit',
                '-buildTarget', 'iOS',
                '-projectPath', str(project),
                '-logFile', str(import_log),
            ], env=env, check=True)
            import_text = import_log.read_text(errors='replace')
            import re as _re
            if 'Exiting batchmode successfully now!' not in import_text or _re.search(r'(?m)^.*\berror CS\d+:', import_text):
                raise SystemExit(f'Unity import failed or had C# errors; see {import_log}')
        finally:
            if rsp.is_file() and rsp.read_bytes() == DEFINES:
                rsp.unlink()
                if meta.is_file():
                    meta.unlink()

    for label, script, extra in [
        ('14. Remap package scripts', 'remap-unity-package-scripts.py', ['--backup', str(out / 'script-backup')]),
        ('15. Characters', 'prepare-unity-characters.py', ['--unity', str(editor), '--log', str(out / 'characters.log'), '--backup', str(out / 'character-backup')]),
        ('16. Texture imports', 'prepare-unity-texture-imports.py', ['--unity', str(editor), '--log', str(out / 'texture-imports.log'), '--backup', str(out / 'texture-meta-backup')]),
        ('17. Post-processing', 'prepare-unity-postprocessing.py', ['--unity', str(editor), '--log', str(out / 'postprocessing.log'), '--backup', str(out / 'postprocessing-backup')]),
        ('18. Skyboxes', 'prepare-unity-skyboxes.py', ['--backup', str(out / 'skybox-backup')]),
    ]:
        run_step(label, [sys.executable, str(TOOLS / script), '--project', str(project), *extra])

    print('=== 19. Localization & iOS Addressables ===', flush=True)
    loc_root = out / 'localization'
    loc_root.mkdir(mode=0o700)
    loc_env = {'OPENBONK_BUILD_ROOT': str(loc_root)}
    run_unity_method(editor, project, 'LocalizationBundleExport.ExportWindowsLocalizationBundles', loc_root / 'loc-export.log', loc_env)
    run_unity_method(editor, project, 'RebuildAndroidLocalization.BuildIOS', loc_root / 'loc-rebuild-1.log', loc_env)

    spec = importlib.util.spec_from_file_location('repair_localization_guids', TOOLS / 'repair-localization-guids.py')
    repair_guids = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(repair_guids)
    repair_guids.repair(project, loc_root / 'android/localization-content.json', loc_root / 'guid-backup')

    run_unity_method(editor, project, 'RestoreLocalizationCollections.Run', loc_root / 'loc-collections.log', loc_env)
    run_unity_method(editor, project, 'RebuildAndroidLocalization.BuildIOS', loc_root / 'loc-rebuild-final.log', loc_env)
    run_unity_method(editor, project, 'LocalizationGuidPortCheck.Run', loc_root / 'loc-guid-check.log', loc_env)
    run_unity_method(editor, project, 'MissingItemDescriptionsCheck.RunDefaultTables', loc_root / 'loc-item-check.log', loc_env)

    backup_ios_addressables_conflicts(project, out / 'addressables-backup')

    print('=== 20. Export iOS Xcode project ===', flush=True)
    ios_env = {
        'OPENBONK_BUILD_ROOT': str(out),
        'OPENBONK_IOS_BUNDLE_ID': args.bundle_id,
    }
    if args.team_id:
        ios_env['OPENBONK_IOS_TEAM_ID'] = args.team_id
    run_unity_method(editor, project, 'NativeIOSBuild.BuildIOSXcodeProject', out / 'ios-build.log', ios_env)
    print('SUCCESS: Xcode project exported to', out / 'ios/OpenBonk-xcode')


if __name__ == '__main__':
    main()
