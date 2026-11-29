#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
#if UNITY_IOS
using UnityEditor.iOS.Xcode;
#endif

/// <summary>Build entry point for exporting an iOS Xcode project.</summary>
public static class NativeIOSBuild
{
	private static string BuildPath(string projectRoot, string relativePath)
	{
		string configured = Environment.GetEnvironmentVariable("OPENBONK_BUILD_ROOT");
		string buildRoot = string.IsNullOrEmpty(configured)
			? Path.GetFullPath(Path.Combine(projectRoot, "../../../build"))
			: Path.GetFullPath(configured);
		return Path.GetFullPath(Path.Combine(buildRoot, relativePath));
	}

	private static string RuntimeBundleId()
	{
		string value = Environment.GetEnvironmentVariable("OPENBONK_IOS_BUNDLE_ID");
		if (string.IsNullOrEmpty(value)) return "com.openbonk.ios";
		return value;
	}

	public static void BuildIOSXcodeProject()
	{
		var previous = LocalizationSettings.HasSettings ? LocalizationSettings.Instance : null;
		var projectSettings = AssetDatabase.LoadAssetAtPath<LocalizationSettings>("Assets/MonoBehaviour/Localization Settings.asset");
		try
		{
			if (projectSettings != null) LocalizationSettings.Instance = projectSettings;
			BuildIOSCore();
		}
		finally
		{
			if (projectSettings != null) LocalizationSettings.Instance = previous;
		}
	}

	private static void ConfigureIOSNativePlugins()
	{
		foreach (string pluginPath in new[]
		{
			"Assets/Plugins/iOS/OpenBonkIOSController.mm",
			"Assets/Plugins/iOS/libmegabonk_lua.a"
		})
		{
			var importer = AssetImporter.GetAtPath(pluginPath) as PluginImporter;
			if (importer == null) throw new InvalidOperationException("Missing iOS native plugin importer: " + pluginPath);
			importer.SetCompatibleWithAnyPlatform(false);
			importer.SetCompatibleWithEditor(false);
			importer.SetCompatibleWithPlatform(BuildTarget.iOS, true);
			importer.SaveAndReimport();
		}
	}

	private static void ConfigureIOSTextureImports()
	{
		string projectRoot = Directory.GetParent(Application.dataPath).FullName;
		string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Texture2D" });
		int updatedRgba = 0, updatedAstc = 0, skippedAlpha8 = 0;

		AssetDatabase.StartAssetEditing();
		try
		{
			foreach (string guid in guids)
			{
				string assetPath = AssetDatabase.GUIDToAssetPath(guid);
				if (string.IsNullOrEmpty(assetPath) || !assetPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
				var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
				if (importer == null) continue;

				string diskPath = Path.Combine(projectRoot, assetPath);
				string metaPath = diskPath + ".meta";
				bool isAlpha8 = importer.textureType == TextureImporterType.SingleChannel ||
					assetPath.IndexOf("SDF Atlas", StringComparison.OrdinalIgnoreCase) >= 0 ||
					assetPath.IndexOf("Atlas.png", StringComparison.OrdinalIgnoreCase) >= 0 ||
					assetPath.IndexOf("LDR_LLL1_", StringComparison.OrdinalIgnoreCase) >= 0;
				if (!isAlpha8 && File.Exists(metaPath))
				{
					string metaText = File.ReadAllText(metaPath);
					if (metaText.IndexOf("\n  textureFormat: 1\n", StringComparison.Ordinal) >= 0 ||
						metaText.IndexOf("\r\n  textureFormat: 1\r\n", StringComparison.Ordinal) >= 0)
						isAlpha8 = true;
				}
				if (isAlpha8) { skippedAlpha8++; continue; }

				int w = 0, h = 0;
				if (File.Exists(diskPath))
				{
					byte[] hdr = new byte[24];
					using (var fs = File.OpenRead(diskPath))
						if (fs.Read(hdr, 0, 24) == 24 && hdr[0] == 0x89 && hdr[1] == 0x50 && hdr[2] == 0x4E && hdr[3] == 0x47)
						{
							w = (hdr[16] << 24) | (hdr[17] << 16) | (hdr[18] << 8) | hdr[19];
							h = (hdr[20] << 24) | (hdr[21] << 16) | (hdr[22] << 8) | hdr[23];
						}
				}

				bool is3DWorldTexture = importer.mipmapEnabled &&
					importer.textureType != TextureImporterType.Sprite &&
					importer.filterMode != FilterMode.Point;
				bool keepLossless = (!is3DWorldTexture && w > 0 && h > 0 && Math.Max(w, h) <= 512) ||
					importer.textureType == TextureImporterType.Sprite ||
					importer.filterMode == FilterMode.Point ||
					(h > 0 && h <= 4) ||
					assetPath.EndsWith("/MegabonkLogo.png", StringComparison.OrdinalIgnoreCase) ||
					assetPath.EndsWith("/AreaTex.png", StringComparison.OrdinalIgnoreCase);

				TextureImporterFormat desiredFormat = keepLossless ? TextureImporterFormat.RGBA32 : TextureImporterFormat.ASTC_4x4;
				TextureImporterCompression desiredCompression = keepLossless ? TextureImporterCompression.Uncompressed : TextureImporterCompression.CompressedHQ;

				var settings = importer.GetPlatformTextureSettings("iPhone");
				if (settings.overridden && settings.format == desiredFormat && settings.textureCompression == desiredCompression) continue;

				settings.name = "iPhone";
				settings.overridden = true;
				settings.format = desiredFormat;
				settings.textureCompression = desiredCompression;
				settings.compressionQuality = 100;
				importer.SetPlatformTextureSettings(settings);
				importer.SaveAndReimport();

				if (keepLossless) updatedRgba++;
				else updatedAstc++;
			}
		}
		finally
		{
			AssetDatabase.StopAssetEditing();
		}
		Debug.Log($"ConfigureIOSTextureImports: updated RGBA32={updatedRgba}, ASTC_4x4={updatedAstc}, skippedAlpha8={skippedAlpha8} (total={guids.Length})");
	}

	private static void RepairBrokenMaterials()
	{
		var evilMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/m_evilChest.mat");
		if (evilMat == null) return;
		if (evilMat.shader != null && evilMat.shader.name != "Hidden/InternalErrorShader") return;

		var baseChestMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Material/m_chest_0.mat");
		if (baseChestMat == null || baseChestMat.shader == null) return;

		evilMat.CopyPropertiesFromMaterial(baseChestMat);
		evilMat.shader = baseChestMat.shader;
		evilMat.EnableKeyword("_MK_EMISSION");
		evilMat.SetColor("_AlbedoColor", new Color(0.55f, 0.12f, 0.18f, 1f));
		evilMat.SetColor("_Color", new Color(0.55f, 0.12f, 0.18f, 1f));
		evilMat.SetColor("_EmissionColor", new Color(0.65f, 0.05f, 0.12f, 1f));
		EditorUtility.SetDirty(evilMat);
		AssetDatabase.SaveAssets();
		Debug.Log("RepairBrokenMaterials: repaired Assets/Material/m_evilChest.mat shader and properties.");
	}

	private static void BuildIOSCore()
	{
		if (EditorUtility.scriptCompilationFailed)
		{
			throw new InvalidOperationException(
				"Refusing to export iOS Xcode project while Editor script compilation has errors " +
				"(ensure Assets/csc.rsp defines OPENBONK_NO_REWIRED and OPENBONK_BETA_NO_PROBES).");
		}
		const BuildTargetGroup targetGroup = BuildTargetGroup.iOS;
		EditorUserBuildSettings.SwitchActiveBuildTarget(targetGroup, BuildTarget.iOS);

		ConfigureIOSNativePlugins();
		ConfigureIOSTextureImports();
		RepairBrokenMaterials();

		bool isSimulator = string.Equals(Environment.GetEnvironmentVariable("OPENBONK_IOS_SDK"), "simulator", StringComparison.OrdinalIgnoreCase);

		PlayerSettings.productName = "Megabonk";
		PlayerSettings.SetApplicationIdentifier(targetGroup, RuntimeBundleId());
		PlayerSettings.SetScriptingBackend(targetGroup, ScriptingImplementation.IL2CPP);
		PlayerSettings.SetIl2CppCompilerConfiguration(targetGroup, isSimulator ? Il2CppCompilerConfiguration.Release : Il2CppCompilerConfiguration.Master);
		PlayerSettings.SetArchitecture(targetGroup, 1); // ARM64
		PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
		PlayerSettings.iOS.sdkVersion = isSimulator ? iOSSdkVersion.SimulatorSDK : iOSSdkVersion.DeviceSDK;
		PlayerSettings.iOS.targetOSVersionString = "15.0";
		PlayerSettings.iOS.hideHomeButton = true;
		PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.All;
		PlayerSettings.statusBarHidden = true;
		PlayerSettings.accelerometerFrequency = 0;
		PlayerSettings.gcIncremental = true;
		PlayerSettings.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
		PlayerSettings.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
		PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
		PlayerSettings.allowedAutorotateToPortrait = false;
		PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
		PlayerSettings.allowedAutorotateToLandscapeLeft = true;
		PlayerSettings.allowedAutorotateToLandscapeRight = true;
		PlayerSettings.SetManagedStrippingLevel(targetGroup, ManagedStrippingLevel.Low);

		string teamId = Environment.GetEnvironmentVariable("OPENBONK_IOS_TEAM_ID");
		if (!string.IsNullOrEmpty(teamId) && !isSimulator)
		{
			PlayerSettings.iOS.appleDeveloperTeamID = teamId;
			PlayerSettings.iOS.appleEnableAutomaticSigning = true;
		}

		string projectRoot = Directory.GetParent(Application.dataPath).FullName;
		string absoluteOutput = BuildPath(projectRoot, isSimulator ? "ios/OpenBonk-xcode-sim" : "ios/OpenBonk-xcode");
		if (Directory.Exists(absoluteOutput)) Directory.Delete(absoluteOutput, true);
		Directory.CreateDirectory(Path.GetDirectoryName(absoluteOutput));

		string[] scenes = PrepareIOSScenesWithLocalization();

		string projectSettingsPath = Path.Combine(projectRoot, "ProjectSettings/ProjectSettings.asset");
		string[] managedPluginPaths =
		{
			"Assets/Plugins/Rewired_Core.dll",
			"Assets/Plugins/Coffee.UIParticle.dll",
			"Assets/Plugins/com.rlabrecque.steamworks.net.dll"
		};
		string[] normalizedPluginPaths =
		{
			BuildPath(projectRoot, "ios/managed-plugins/Rewired_Core.dll"),
			BuildPath(projectRoot, "ios/managed-plugins/Coffee.UIParticle.dll"),
			BuildPath(projectRoot, "ios/managed-plugins/com.rlabrecque.steamworks.net.dll")
		};
		string originalSettings = File.ReadAllText(projectSettingsPath);
		var originalPreloads = PlayerSettings.GetPreloadedAssets();
		var iosPreloads = NativeAndroidBuild.FilterDesktopOnlyPreloads(originalPreloads);
		var originalPluginBytes = new byte[managedPluginPaths.Length][];
		var normalizedPluginBytes = new byte[managedPluginPaths.Length][];
		for (int i = 0; i < managedPluginPaths.Length; i++)
		{
			originalPluginBytes[i] = File.ReadAllBytes(Path.Combine(projectRoot, managedPluginPaths[i]));
			normalizedPluginBytes[i] = File.ReadAllBytes(normalizedPluginPaths[i]);
		}

		var excludedPlugins = new List<string>();
		foreach (string candidate in new[]
		{
			"Assets/Plugins/Rewired_Core.dll",
			"Assets/Plugins/Rewired_Windows.dll",
			"Assets/Plugins/Rewired_Linux.dll"
		})
		{
			if (File.Exists(Path.Combine(projectRoot, candidate))) excludedPlugins.Add(candidate);
		}

		string luaPluginPath = Path.Combine(projectRoot, "Assets/Plugins/iOS/libmegabonk_lua.a");
		string simLuaPath = Environment.GetEnvironmentVariable("OPENBONK_IOS_SIM_LUA");
		byte[] originalLuaBytes = null;

		BuildReport report;
		try
		{
			if (isSimulator && !string.IsNullOrEmpty(simLuaPath) && File.Exists(simLuaPath))
			{
				originalLuaBytes = File.ReadAllBytes(luaPluginPath);
				File.Copy(simLuaPath, luaPluginPath, true);
				Debug.Log("Swapped in iOS Simulator Lua library: " + simLuaPath);
			}
			PlayerSettings.SetPreloadedAssets(iosPreloads);
			for (int i = 0; i < managedPluginPaths.Length; i++)
				File.WriteAllBytes(Path.Combine(projectRoot, managedPluginPaths[i]), normalizedPluginBytes[i]);
			AssetDatabase.Refresh();
			foreach (string pluginPath in managedPluginPaths)
				AssetDatabase.ImportAsset(pluginPath, ImportAssetOptions.ForceUpdate);

			foreach (string pluginPath in excludedPlugins)
			{
				var importer = AssetImporter.GetAtPath(pluginPath) as PluginImporter;
				if (importer != null) importer.SetIncludeInBuildDelegate(path => false);
			}

			report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
			{
				scenes = scenes,
				locationPathName = absoluteOutput,
				target = BuildTarget.iOS,
				extraScriptingDefines = new[] { "OPENBONK_NO_REWIRED", "OPENBONK_BETA_NO_PROBES" },
				options = BuildOptions.CleanBuildCache
			});
		}
		finally
		{
			if (originalLuaBytes != null)
				File.WriteAllBytes(luaPluginPath, originalLuaBytes);
			PlayerSettings.SetPreloadedAssets(originalPreloads);
			foreach (string pluginPath in excludedPlugins)
			{
				try { (AssetImporter.GetAtPath(pluginPath) as PluginImporter)?.SetIncludeInBuildDelegate(null); }
				catch (Exception e) { Debug.LogWarning("Could not reset plugin delegate: " + e.Message); }
			}
			for (int i = 0; i < managedPluginPaths.Length; i++)
				File.WriteAllBytes(Path.Combine(projectRoot, managedPluginPaths[i]), originalPluginBytes[i]);
			File.WriteAllText(projectSettingsPath, originalSettings);
			AssetDatabase.Refresh();
			foreach (string pluginPath in managedPluginPaths)
				AssetDatabase.ImportAsset(pluginPath, ImportAssetOptions.ForceUpdate);
		}

		if (report.summary.result != BuildResult.Succeeded)
			throw new Exception("iOS Xcode project build failed: " + report.summary.result);

		Debug.Log("Built iOS Xcode project: " + absoluteOutput + " (" + report.summary.totalSize + " bytes)");
	}

	private static string[] PrepareIOSScenesWithLocalization()
	{
		var previous = LocalizationSettings.HasSettings ? LocalizationSettings.Instance : null;
		var projectSettings = AssetDatabase.LoadAssetAtPath<LocalizationSettings>("Assets/MonoBehaviour/Localization Settings.asset");
		if (projectSettings == null) return PrepareIOSScenes();
		try
		{
			LocalizationSettings.Instance = projectSettings;
			return PrepareIOSScenes();
		}
		finally { LocalizationSettings.Instance = previous; }
	}

	private static string[] PrepareIOSScenes()
	{
		const string iosSceneDirectory = "Assets/ScenesIOS";
		string iosCoinEffectGuid = PrepareIOSCoinEffectPrefab();
		string projectRoot = Directory.GetParent(Application.dataPath).FullName;
		Directory.CreateDirectory(Path.Combine(projectRoot, iosSceneDirectory));
		AssetDatabase.Refresh();

		string[] sourceScenes =
		{
			"Assets/Scenes/BootScene.unity",
			"Assets/Scenes/MainMenu.unity",
			"Assets/Scenes/GeneratedMap.unity",
			"Assets/Scenes/LoadingScreen.unity",
			"Assets/Scenes/FinalBossMap.unity"
		};
		var iosScenes = new List<string>(sourceScenes.Length);
		foreach (string sourcePath in sourceScenes)
		{
			string iosPath = iosSceneDirectory + "/" + Path.GetFileName(sourcePath);
			string sceneYaml = File.ReadAllText(Path.Combine(projectRoot, sourcePath));
			sceneYaml = sceneYaml.Replace("5ac2f9a279b6c734fbc3c2dd5ad587e5", iosCoinEffectGuid);
			sceneYaml = System.Text.RegularExpressions.Regex.Replace(
				sceneYaml,
				"(?m)^  _controllerDataFiles: \\{fileID: [^\\r\\n]+\\r?\\n",
				"  _controllerDataFiles: {fileID: 0}\n");
			File.WriteAllText(Path.Combine(projectRoot, iosPath), sceneYaml);
			AssetDatabase.ImportAsset(iosPath, ImportAssetOptions.ForceUpdate);
			Scene scene = EditorSceneManager.OpenScene(iosPath, OpenSceneMode.Single);
			int removed = 0;
			foreach (GameObject root in scene.GetRootGameObjects())
			foreach (Component component in root.GetComponentsInChildren<Component>(true))
			{
				if (component == null) continue;
				Type componentType = component.GetType();
				string assembly = componentType.Assembly.GetName().Name;
				string typeNamespace = componentType.Namespace ?? "";
				bool isMenuCoinAttractor = Path.GetFileName(sourcePath) == "MainMenu.unity" &&
					component is Coffee.UIExtensions.UIParticleAttractor && component.gameObject.name == "Particle Attractor";
				bool isUnsupportedPlugin = assembly == "Coffee.UIParticle" || assembly == "Rewired_Core" ||
					(typeNamespace == "Rewired" || typeNamespace.StartsWith("Rewired."));
				if (!isUnsupportedPlugin || isMenuCoinAttractor) continue;
				UnityEngine.Object.DestroyImmediate(component, true);
				removed++;
			}
			foreach (GameObject root in scene.GetRootGameObjects())
			foreach (UnityEngine.EventSystems.StandaloneInputModule module in root.GetComponentsInChildren<UnityEngine.EventSystems.StandaloneInputModule>(true))
			{
				if (!module.enabled)
				{
					module.enabled = true;
					EditorUtility.SetDirty(module);
				}
			}
			if (Path.GetFileName(sourcePath) == "GeneratedMap.unity")
			{
				foreach (GameObject root in scene.GetRootGameObjects())
				foreach (RsgController crypt in root.GetComponentsInChildren<RsgController>(true))
				{
					if (crypt.navmeshSurface == null) continue;
					crypt.navmeshSurface.layerMask = 1 << LayerMask.NameToLayer("Ground");
					EditorUtility.SetDirty(crypt.navmeshSurface);
				}
				foreach (GameObject root in scene.GetRootGameObjects())
				foreach (ProceduralTileGeneration generator in root.GetComponentsInChildren<ProceduralTileGeneration>(true))
				{
					generator.stairsMesh = LoadTilePrefab("StairMesh");
					generator.flatTile = LoadTilePrefab("TileGround");
					generator.slopeTile = LoadTilePrefab("TileSlope");
					generator.ceilingTile = LoadTilePrefab("TileCeiling");
					generator.wallFlat = LoadTilePrefab("TileWall");
					generator.wallLeftUp = LoadTilePrefab("TileWallSlopeLeftUp");
					generator.wallLeftDown = LoadTilePrefab("TileWallSlopeLeftDown");
					generator.wallLeftCross = LoadTilePrefab("TileWallSlopeLeftDownCross");
					EditorUtility.SetDirty(generator);
				}
			}
			EditorSceneManager.SaveScene(scene);
			EditorSceneManager.CloseScene(scene, true);
			Debug.Log("Prepared iOS scene " + iosPath + "; removed unsupported plugin components=" + removed);
			iosScenes.Add(iosPath);
		}
		AssetDatabase.Refresh();
		return iosScenes.ToArray();
	}

	private static GameObject LoadTilePrefab(string name)
	{
		GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/GameObject/" + name + ".prefab");
		if (prefab == null) throw new Exception("Missing procedural tile prefab: " + name);
		return prefab;
	}

	private static string PrepareIOSCoinEffectPrefab()
	{
		const string iosPrefabDirectory = "Assets/GameObjectIOS";
		const string iosPrefabPath = iosPrefabDirectory + "/ClaimCoinsEffectNew.prefab";
		string projectRoot = Directory.GetParent(Application.dataPath).FullName;
		Directory.CreateDirectory(Path.Combine(projectRoot, iosPrefabDirectory));
		if (!File.Exists(Path.Combine(projectRoot, iosPrefabPath)))
		{
			if (!AssetDatabase.CopyAsset("Assets/GameObject/ClaimCoinsEffectNew.prefab", iosPrefabPath))
				throw new Exception("Could not create iOS coin effect prefab");
		}
		File.Copy(Path.Combine(projectRoot, "Assets/GameObject/ClaimCoinsEffectNew.prefab"), Path.Combine(projectRoot, iosPrefabPath), true);
		AssetDatabase.ImportAsset(iosPrefabPath, ImportAssetOptions.ForceUpdate);
		GameObject prefabRoot = PrefabUtility.LoadPrefabContents(iosPrefabPath);
		try
		{
			int removed = 0;
			foreach (Component component in prefabRoot.GetComponentsInChildren<Component>(true))
			{
				if (component == null) continue;
				if (component.GetType().Assembly.GetName().Name != "Rewired_Core") continue;
				UnityEngine.Object.DestroyImmediate(component, true);
				removed++;
			}
			PrefabUtility.SaveAsPrefabAsset(prefabRoot, iosPrefabPath);
			Debug.Log("Prepared iOS coin effect prefab; removed unsupported plugin components=" + removed);
		}
		finally
		{
			PrefabUtility.UnloadPrefabContents(prefabRoot);
		}
		AssetDatabase.Refresh();
		return AssetDatabase.AssetPathToGUID(iosPrefabPath);
	}

#if UNITY_IOS
	[PostProcessBuild(999)]
	public static void OnPostprocessBuild(BuildTarget target, string pathToBuiltProject)
	{
		if (target != BuildTarget.iOS) return;

		string pbxPath = PBXProject.GetPBXProjectPath(pathToBuiltProject);
		var pbx = new PBXProject();
		pbx.ReadFromFile(pbxPath);

		string mainTarget = pbx.GetUnityMainTargetGuid();
		string frameworkTarget = pbx.GetUnityFrameworkTargetGuid();

		pbx.AddFrameworkToProject(frameworkTarget, "GameController.framework", false);
		pbx.AddFrameworkToProject(frameworkTarget, "CoreHaptics.framework", true);
		pbx.AddFrameworkToProject(mainTarget, "GameController.framework", false);

		pbx.SetBuildProperty(mainTarget, "ENABLE_BITCODE", "NO");
		pbx.SetBuildProperty(frameworkTarget, "ENABLE_BITCODE", "NO");
		pbx.SetBuildProperty(mainTarget, "IPHONEOS_DEPLOYMENT_TARGET", "15.0");
		pbx.SetBuildProperty(frameworkTarget, "IPHONEOS_DEPLOYMENT_TARGET", "15.0");

		string teamId = Environment.GetEnvironmentVariable("OPENBONK_IOS_TEAM_ID");
		if (!string.IsNullOrEmpty(teamId))
		{
			pbx.SetTeamId(mainTarget, teamId);
			pbx.SetBuildProperty(mainTarget, "CODE_SIGN_STYLE", "Automatic");
		}
		pbx.WriteToFile(pbxPath);

		// Fix macOS `ln -sF` replacing empty buildstate dir with a symlink in Unity 2023.2 Xcode template (arm64 device & x64 simulator).
		string pbxText = File.ReadAllText(pbxPath);
		bool patchedLn = false;
		foreach (string archDir in new[] { "arm64", "x64" })
		{
			string oldLn = $"ln -sF \\\"$PROJECT_DIR/Il2CppOutputProject\\\" \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate\\\"\\nln -sF \\\"$PROJECT_DIR/Libraries\\\" \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate\\\"";
			string newLn = $"if [ -L \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate\\\" ]; then rm -f \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate\\\"; fi\\nmkdir -p \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate\\\"\\nln -sfn \\\"$PROJECT_DIR/Il2CppOutputProject\\\" \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate/Il2CppOutputProject\\\"\\nln -sfn \\\"$PROJECT_DIR/Libraries\\\" \\\"$CONFIGURATION_TEMP_DIR/artifacts/{archDir}/buildstate/Libraries\\\"";
			if (pbxText.Contains(oldLn))
			{
				pbxText = pbxText.Replace(oldLn, newLn);
				patchedLn = true;
			}
		}
		if (patchedLn)
		{
			File.WriteAllText(pbxPath, pbxText);
		}
		else if (!pbxText.Contains("ln -sfn"))
		{
			Debug.LogWarning("NativeIOSBuild: pbxproj ln -sF template snippet not found (Unity template may have changed).");
		}

		string plistPath = Path.Combine(pathToBuiltProject, "Info.plist");
		var plist = new PlistDocument();
		plist.ReadFromFile(plistPath);
		PlistElementDict root = plist.root;
		root.SetBoolean("GCSupportsControllerUserInteraction", true);
		root.SetBoolean("GCSupportsGameMode", true);
		root.SetString("LSApplicationCategoryType", "public.app-category.action-games");
		root.SetBoolean("UIRequiresFullScreen", true);
		root.SetBoolean("UIStatusBarHidden", true);
		root.SetBoolean("CADisableMinimumFrameDurationOnPhone", true);

		PlistElementArray controllers = root.CreateArray("GCSupportedGameControllers");
		PlistElementDict ext = controllers.AddDict();
		ext.SetString("ProfileName", "ExtendedGamepad");

		PlistElementArray orientations = root.CreateArray("UISupportedInterfaceOrientations");
		orientations.AddString("UIInterfaceOrientationLandscapeLeft");
		orientations.AddString("UIInterfaceOrientationLandscapeRight");

		PlistElementDict sceneManifest = root.CreateDict("UIApplicationSceneManifest");
		sceneManifest.SetBoolean("UIApplicationSupportsMultipleScenes", false);
		PlistElementDict sceneConfigs = sceneManifest.CreateDict("UISceneConfigurations");
		PlistElementArray appRoles = sceneConfigs.CreateArray("UIWindowSceneSessionRoleApplication");
		PlistElementDict defaultScene = appRoles.AddDict();
		defaultScene.SetString("UISceneConfigurationName", "Default Configuration");
		defaultScene.SetString("UISceneDelegateClassName", "UnitySceneDelegate");

		plist.WriteToFile(plistPath);

		string appControllerPath = Path.Combine(pathToBuiltProject, "Classes/UnityAppController.mm");
		if (File.Exists(appControllerPath))
		{
			string mm = File.ReadAllText(appControllerPath);
			string oldPick = "- (UIWindowScene*)pickStartupWindowScene:(NSSet<UIScene*>*)scenes\n{\n    // if we have scene with UISceneActivationStateForegroundActive - pick it\n    // otherwise UISceneActivationStateForegroundInactive will work\n    //   it will be the scene going into active state\n    // if there were no active/inactive scenes (only background) we should allow background scene\n    //   this might happen in some cases with native plugins doing \"things\"\n    UIWindowScene *foregroundScene = nil, *backgroundScene = nil;\n    for (UIScene* scene in scenes)\n    {\n        if (![scene isKindOfClass: [UIWindowScene class]])\n            continue;\n        UIWindowScene* windowScene = (UIWindowScene*)scene;\n\n        if (scene.activationState == UISceneActivationStateForegroundActive)\n            return windowScene;\n        if (scene.activationState == UISceneActivationStateForegroundInactive)\n            foregroundScene = windowScene;\n        else if (scene.activationState == UISceneActivationStateBackground)\n            backgroundScene = windowScene;\n    }\n\n    return foregroundScene ? foregroundScene : backgroundScene;\n}";
			string newPick = "static __weak UIWindowScene* _openBonkPendingWindowScene = nil;\n\n- (UIWindowScene*)pickStartupWindowScene:(NSSet<UIScene*>*)scenes\n{\n    if (_openBonkPendingWindowScene != nil)\n        return _openBonkPendingWindowScene;\n\n    UIWindowScene *foregroundScene = nil, *backgroundScene = nil, *fallbackScene = nil;\n    for (UIScene* scene in scenes)\n    {\n        if (![scene isKindOfClass: [UIWindowScene class]])\n            continue;\n        UIWindowScene* windowScene = (UIWindowScene*)scene;\n        if (!fallbackScene) fallbackScene = windowScene;\n\n        if (scene.activationState == UISceneActivationStateForegroundActive)\n            return windowScene;\n        if (scene.activationState == UISceneActivationStateForegroundInactive)\n            foregroundScene = windowScene;\n        else if (scene.activationState == UISceneActivationStateBackground)\n            backgroundScene = windowScene;\n    }\n\n    return foregroundScene ? foregroundScene : (backgroundScene ? backgroundScene : fallbackScene);\n}";
			if (mm.Contains(oldPick)) mm = mm.Replace(oldPick, newPick);
			else if (!mm.Contains("_openBonkPendingWindowScene"))
				throw new Exception("NativeIOSBuild: pickStartupWindowScene snippet mismatch in UnityAppController.mm");

			string oldLaunch = "    if ([self isBackgroundLaunchOptions: launchOptions])\n        return YES;\n\n    [self initUnityWithApplication: application];";
			string newLaunch = "    if ([self isBackgroundLaunchOptions: launchOptions])\n        return YES;\n\n    if ([[NSBundle mainBundle] objectForInfoDictionaryKey:@\"UIApplicationSceneManifest\"] != nil)\n        return YES;\n\n    [self initUnityWithApplication: application];";
			if (mm.Contains(oldLaunch) && !mm.Contains("UnitySceneDelegate"))
			{
				mm = mm.Replace(oldLaunch, newLaunch);
				string sceneImpl = "\n- (UISceneConfiguration *)application:(UIApplication *)application configurationForConnectingSceneSession:(UISceneSession *)connectingSceneSession options:(UISceneConnectionOptions *)options\n{\n    UISceneConfiguration *config = [[UISceneConfiguration alloc] initWithName:@\"Default Configuration\" sessionRole:connectingSceneSession.role];\n    config.delegateClass = NSClassFromString(@\"UnitySceneDelegate\");\n    return config;\n}\n\n@end\n\n@interface UnityAppController (OpenBonkScene)\n- (void)initUnityWithApplication:(UIApplication*)application;\n@end\n\n@interface UnitySceneDelegate : UIResponder <UIWindowSceneDelegate>\n@property (strong, nonatomic) UIWindow *window;\n@end\n\n@implementation UnitySceneDelegate\n- (void)scene:(UIScene *)scene willConnectToSession:(UISceneSession *)session options:(UISceneConnectionOptions *)connectionOptions\n{\n    if (![scene isKindOfClass:[UIWindowScene class]]) return;\n    UIWindowScene *windowScene = (UIWindowScene *)scene;\n    _openBonkPendingWindowScene = windowScene;\n    UnityAppController *controller = GetAppController();\n    [controller initUnityWithApplication:[UIApplication sharedApplication]];\n    _openBonkPendingWindowScene = nil;\n    if (controller.window != nil)\n    {\n        if (controller.window.windowScene != windowScene)\n            controller.window.windowScene = windowScene;\n        self.window = controller.window;\n        [controller.window makeKeyAndVisible];\n    }\n}\n- (void)sceneDidBecomeActive:(UIScene *)scene\n{\n    UnityAppController *controller = GetAppController();\n    [controller applicationDidBecomeActive:[UIApplication sharedApplication]];\n    if (controller.window != nil)\n    {\n        if (controller.window.windowScene == nil && [scene isKindOfClass:[UIWindowScene class]])\n            controller.window.windowScene = (UIWindowScene *)scene;\n        controller.window.hidden = NO;\n        [controller.window makeKeyAndVisible];\n    }\n}\n- (void)sceneWillResignActive:(UIScene *)scene { [GetAppController() applicationWillResignActive:[UIApplication sharedApplication]]; }\n- (void)sceneWillEnterForeground:(UIScene *)scene { [GetAppController() applicationWillEnterForeground:[UIApplication sharedApplication]]; }\n- (void)sceneDidEnterBackground:(UIScene *)scene { [GetAppController() applicationDidEnterBackground:[UIApplication sharedApplication]]; }\n@end\n";
				int endIdx = mm.IndexOf("\n@end\n", StringComparison.Ordinal);
				if (endIdx < 0)
					throw new Exception("NativeIOSBuild: could not locate @end in UnityAppController.mm");
				mm = mm.Remove(endIdx, 6).Insert(endIdx, sceneImpl);
				File.WriteAllText(appControllerPath, mm);
			}
			else if (!mm.Contains("UnitySceneDelegate"))
			{
				throw new Exception("NativeIOSBuild: didFinishLaunching snippet mismatch in UnityAppController.mm");
			}
			else
			{
				File.WriteAllText(appControllerPath, mm);
			}
		}
		string buildRootEnv = Environment.GetEnvironmentVariable("OPENBONK_BUILD_ROOT");
		if (!string.IsNullOrEmpty(buildRootEnv))
		{
			string savedIconDir = Path.GetFullPath(Path.Combine(buildRootEnv, "../AppIcon.appiconset"));
			string targetIconDir = Path.Combine(pathToBuiltProject, "Unity-iPhone/Images.xcassets/AppIcon.appiconset");
			if (Directory.Exists(savedIconDir) && Directory.Exists(Path.GetDirectoryName(targetIconDir)))
			{
				if (Directory.Exists(targetIconDir)) Directory.Delete(targetIconDir, true);
				Directory.CreateDirectory(targetIconDir);
				foreach (string file in Directory.GetFiles(savedIconDir))
					File.Copy(file, Path.Combine(targetIconDir, Path.GetFileName(file)), true);
			}
		}

		Debug.Log("Configured iOS Xcode project for UIScene lifecycle, ProMotion 120Hz, USB/Bluetooth GameController & CoreHaptics.");
	}
#endif
}
#endif
