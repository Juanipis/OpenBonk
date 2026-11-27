using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Inventory__Items__Pickups.Stats;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Managers;
using Assets.Scripts.Menu.Shop;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Assets.Scripts.UI.DynamicWindows;
using Assets.Scripts.Utility;
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts._Data.Tomes;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;

[Serializable]
public class IOSRunSaveStatMod
{
	public int stat;
	public int modifyType;
	public float modification;
}

[Serializable]
public class IOSRunSaveWeapon
{
	public int eWeapon;
	public int level;
	public bool enabled;
	public List<List<IOSRunSaveStatMod>> upgrades = new List<List<IOSRunSaveStatMod>>();
}

[Serializable]
public class IOSRunSaveTome
{
	public int eTome;
	public int level;
	public int stat;
	public int modifyType;
	public float modification;
}

[Serializable]
public class IOSRunSaveItem
{
	public int eItem;
	public int amount;
}

[Serializable]
public class IOSRunSaveData
{
	public int version = 3;
	public string savedAtUtc;
	public int character;
	public int map;
	public int mapTierIndex;
	public int stageIndex;
	public bool isFinalBossStage;
	public int musicTrackIndex = -1;
	public string challengeName;
	public int bossCurses;
	public float runTimer;
	public float difficultyTimer;
	public float stageTimer;
	public float finalSwarmTimer;
	public int chestsPurchased;
	public int demonicSoulStacks;
	public int demonicBloodStacks;
	public bool hasMapSeed;
	public int mapSeed;
	public bool hasTileSeed;
	public int tileSeed;
	public bool hasPlayerTransform;
	public float playerPosX;
	public float playerPosY;
	public float playerPosZ;
	public float playerLookX;
	public float playerLookY;
	public float playerLookZ;
	public int xp;
	public int level;
	public float gold;
	public int hp;
	public float shield;
	public float overheal;
	public int banishes;
	public int refreshes;
	public int skips;
	public int banishesUsed;
	public int refreshesUsed;
	public int skipsUsed;
	public List<IOSRunSaveWeapon> weapons = new List<IOSRunSaveWeapon>();
	public List<IOSRunSaveTome> tomes = new List<IOSRunSaveTome>();
	public List<IOSRunSaveItem> items = new List<IOSRunSaveItem>();
	public List<IOSRunSaveStatMod> permanentStats = new List<IOSRunSaveStatMod>();
	public List<int> banishedItems = new List<int>();
	public Dictionary<int, int> pickedUpItems = new Dictionary<int, int>();
	public Dictionary<string, float> runStats = new Dictionary<string, float>();
}

/// <summary>
/// Mobile-friendly mid-run Save & Resume + return-to-run Slow-Motion & Grace Period for iOS.
/// Checkpoints run state (including map/tile seed and exact player position) only in safe
/// gameplay states, restores timers/run-unlockables/inventory order-independently across Awake
/// and Start, and applies slow-motion + invulnerability grace whenever returning from iOS
/// backgrounding, controller disconnect, or a resumed saved run.
/// </summary>
public sealed class IOSRunSaveManager : MonoBehaviour
{
	private static IOSRunSaveManager instance;
	private static IOSRunSaveData activeSceneResumeData;
	private static bool pendingPlayerRestore;
	private static bool pendingTimersRestore;
	private static bool pendingMapSeedRestore;
	private static bool pendingTileSeedRestore;
	private static bool pendingPlayerTransformRestore;
	private static bool offeredPromptThisMenuVisit;
	private static float lastSaveRealtime = -999f;
	private float nextAutoSaveTime;

	public static bool HasPendingResume => pendingPlayerRestore || pendingTimersRestore;
	public static bool HasActiveSceneResume => activeSceneResumeData != null;
	public static bool IsRestoringRun { get; private set; }
	public static bool WasRestoredThisScene { get; private set; }

	private static string SaveFilePath => Path.Combine(Application.persistentDataPath, "Saves", "LocalDir", "ios_run_resume.json");

#if UNITY_IOS && !UNITY_EDITOR
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Bootstrap()
	{
		if (instance != null) return;
		var go = new GameObject("OpenBonkIOSRunSaveManager");
		DontDestroyOnLoad(go);
		instance = go.AddComponent<IOSRunSaveManager>();
	}
#endif

	private void OnEnable()
	{
		SceneManager.sceneLoaded += OnSceneLoaded;
		PlayerHealth.A_Died += OnPlayerDied;
		GameManager.A_GameOver += OnGameOver;
	}

	private void OnDisable()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		PlayerHealth.A_Died -= OnPlayerDied;
		GameManager.A_GameOver -= OnGameOver;
	}

	private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		WasRestoredThisScene = false;
		IsRestoringRun = false;
		if (scene.name == "MainMenu")
		{
			ResetResumeState();
			offeredPromptThisMenuVisit = false;
		}
		else if (scene.name == "GeneratedMap" || scene.name == "FinalBossMap")
		{
			// If we entered a normal next stage (not a resume), make sure stale resume data is cleared.
			if (!pendingPlayerRestore && !pendingTimersRestore)
				ResetResumeState();
			nextAutoSaveTime = Time.realtimeSinceStartup + 35f;
		}
	}

	private static void ResetResumeState()
	{
		activeSceneResumeData = null;
		pendingPlayerRestore = false;
		pendingTimersRestore = false;
		pendingMapSeedRestore = false;
		pendingTileSeedRestore = false;
		pendingPlayerTransformRestore = false;
		IsRestoringRun = false;
	}

	private void OnPlayerDied()
	{
		ClearSavedRun();
	}

	private void OnGameOver()
	{
		ClearSavedRun();
	}

	private void OnApplicationPause(bool pauseStatus)
	{
		if (pauseStatus) TrySaveCurrentRun("OnApplicationPause");
	}

	private void OnApplicationFocus(bool hasFocus)
	{
		if (!hasFocus) TrySaveCurrentRun("OnApplicationFocusLost");
	}

	private void Update()
	{
		if (Time.realtimeSinceStartup < nextAutoSaveTime) return;
		nextAutoSaveTime = Time.realtimeSinceStartup + 45f;
		// Skip periodic disk I/O during Final Swarm to prevent main-thread hitches;
		// pause/backgrounding still checkpoints immediately.
		if (GameManager.Instance != null && GameManager.Instance.IsFinalSwarm()) return;
		TrySaveCurrentRun("PeriodicAutosave");
	}

	public static bool HasSavedRun()
	{
#if UNITY_IOS && !UNITY_EDITOR
		return File.Exists(SaveFilePath);
#else
		return false;
#endif
	}

	public static void ClearSavedRun()
	{
		ResetResumeState();
#if UNITY_IOS && !UNITY_EDITOR
		try
		{
			string path = SaveFilePath;
			if (File.Exists(path)) File.Delete(path);
		}
		catch (Exception e)
		{
			Debug.LogWarning("IOSRunSaveManager: failed to delete saved run: " + e.Message);
		}
#endif
	}

	public static float GetActiveSceneStageTimer()
	{
		return activeSceneResumeData != null ? Mathf.Max(0f, activeSceneResumeData.stageTimer) : 0f;
	}

	public static bool TryGetResumedMapSeed(out int seed)
	{
		if (pendingMapSeedRestore && activeSceneResumeData != null && activeSceneResumeData.hasMapSeed)
		{
			pendingMapSeedRestore = false;
			seed = activeSceneResumeData.mapSeed;
			return true;
		}
		seed = 0;
		return false;
	}

	public static bool TryGetResumedTileSeed(out int seed)
	{
		if (pendingTileSeedRestore && activeSceneResumeData != null && activeSceneResumeData.hasTileSeed)
		{
			pendingTileSeedRestore = false;
			seed = activeSceneResumeData.tileSeed;
			return true;
		}
		seed = 0;
		return false;
	}

	public static bool TryGetResumedPlayerTransform(out Vector3 feetPos, out Vector3 lookDir)
	{
		if (pendingPlayerTransformRestore && activeSceneResumeData != null && activeSceneResumeData.hasPlayerTransform)
		{
			pendingPlayerTransformRestore = false;
			feetPos = new Vector3(activeSceneResumeData.playerPosX, activeSceneResumeData.playerPosY, activeSceneResumeData.playerPosZ);
			lookDir = new Vector3(activeSceneResumeData.playerLookX, 0f, activeSceneResumeData.playerLookZ);
			if (lookDir.sqrMagnitude < 0.0001f) lookDir = Vector3.forward;
			else lookDir.Normalize();
			return true;
		}
		feetPos = Vector3.zero;
		lookDir = Vector3.forward;
		return false;
	}

	public static void TriggerResumeGrace(float slowMoScale = 0.35f, float slowMoDuration = 2.5f, float graceSeconds = 2.5f)
	{
#if UNITY_IOS && !UNITY_EDITOR
		var gm = GameManager.Instance;
		var player = MyPlayer.Instance;
		if (gm == null || gm.isGameOver || player == null || player.inventory == null || player.inventory.playerHealth == null) return;
		if (player.inventory.playerHealth.IsDead()) return;

		// Never clobber an active SpeedBoi slow-motion duration or its damage multiplier reset.
		if (!MyTime.IsSlowMotionActive())
		{
			MyTime.SetTimeScale(slowMoScale, slowMoDuration);
		}
		player.inventory.playerHealth.GrantGraceCooldown(graceSeconds);

		if (EffectManager.Instance != null)
		{
			string label = IsSpanishLocale() ? "CÁMARA LENTA" : "SLOW-MO";
			EffectManager.Instance.PopupText(label, new Color(0.45f, 0.92f, 1f, 1f), player.transform.position + Vector3.up * 2f, 22);
		}
#endif
	}

	public static void OnResumedPlayerSpawned()
	{
#if UNITY_IOS && !UNITY_EDITOR
		TriggerResumeGrace(0.35f, 2.5f, 2.5f);
#endif
	}

	private static bool IsSafeToSave()
	{
		if (IsRestoringRun || HasPendingResume) return false;
		if (MapController.IsMainMenu() || MapController.runConfig == null || MapController.currentMap == null) return false;
		var gm = GameManager.Instance;
		if (gm == null || !gm.IsPlaying() || gm.isGameOver || gm.cutscene || gm.isCrypt || gm.IsRetryPending) return false;
		if (TransitionUI.Instance != null && TransitionUI.Instance.isTransitioning) return false;
		if (UiManager.Instance != null && UiManager.Instance.encounterWindows != null && UiManager.Instance.encounterWindows.HasEncounter()) return false;
		var player = MyPlayer.Instance;
		if (player == null || !player.hasStarted || player.isTeleporting || player.inventory == null) return false;
		var inv = player.inventory;
		if (inv.playerHealth == null || inv.playerHealth.IsDead()) return false;
		return true;
	}

	public static bool TrySaveCurrentRun(string reason)
	{
#if UNITY_IOS && !UNITY_EDITOR
		try
		{
			float now = Time.realtimeSinceStartup;
			if (reason != "PauseExit" && now - lastSaveRealtime < 1.5f) return false;
			if (!IsSafeToSave()) return false;

			var gm = GameManager.Instance;
			var player = MyPlayer.Instance;
			var inv = player.inventory;

			int demonicSoulStacks = 0;
			int demonicBloodStacks = 0;
			if (inv.itemInventory != null)
			{
				if (inv.itemInventory.GetItem(EItem.DemonicSoul) is ItemDemonicSoul soul)
					demonicSoulStacks = soul.GetStacks();
				if (inv.itemInventory.GetItem(EItem.DemonicBlood) is ItemDemonicBlood blood)
					demonicBloodStacks = blood.GetStacks();
			}

			Vector3 feetPos = player.GetFeetPosition();
			Vector3 lookDir = player.playerInput != null
				? Quaternion.Euler(0f, player.playerInput.cameraRotation.y, 0f) * Vector3.forward
				: player.transform.forward;
			lookDir.y = 0f;
			if (lookDir.sqrMagnitude < 0.0001f) lookDir = Vector3.forward;
			else lookDir.Normalize();

			var data = new IOSRunSaveData
			{
				version = 3,
				savedAtUtc = DateTime.UtcNow.ToString("o"),
				character = (int)player.character,
				map = (int)MapController.currentMap.eMap,
				mapTierIndex = MapController.runConfig.mapTierIndex,
				stageIndex = MapController.index,
				isFinalBossStage = MapController.IsFinalBossStage(),
				musicTrackIndex = MapController.runConfig.musicTrackIndex,
				challengeName = MapController.runConfig.challenge != null ? MapController.runConfig.challenge.name : null,
				bossCurses = gm.bossCurses,
				runTimer = MyTime.runTimer,
				difficultyTimer = MyTime.difficultyTimer,
				stageTimer = MyTime.stageTimer,
				finalSwarmTimer = MyTime.finalSwarmTimer,
				chestsPurchased = MoneyUtility.GetChestsPurchased(),
				demonicSoulStacks = demonicSoulStacks,
				demonicBloodStacks = demonicBloodStacks,
				hasMapSeed = true,
				mapSeed = MapGenerationController.mapSeed,
				hasTileSeed = true,
				tileSeed = ProceduralTileGeneration.LastTileSeed,
				hasPlayerTransform = !MapController.IsFinalBossStage(),
				playerPosX = feetPos.x,
				playerPosY = feetPos.y,
				playerPosZ = feetPos.z,
				playerLookX = lookDir.x,
				playerLookY = 0f,
				playerLookZ = lookDir.z,
				xp = inv.playerXp != null ? inv.playerXp.xp : 0,
				level = inv.playerXp != null ? inv.playerXp.level : 1,
				gold = inv.gold,
				hp = inv.playerHealth.hp,
				shield = inv.playerHealth.shield,
				overheal = inv.playerHealth.overheal,
				banishes = inv.banishes,
				refreshes = inv.refreshes,
				skips = inv.skips,
				banishesUsed = inv.banishesUsed,
				refreshesUsed = inv.refreshesUsed,
				skipsUsed = inv.skipsUsed,
				banishedItems = RunUnlockables.ExportBanishedItemIds(),
				pickedUpItems = RunUnlockables.ExportPickedUpCounts(),
				runStats = RunStats.ExportStats()
			};

			if (inv.weaponInventory != null)
			{
				foreach (var kv in inv.weaponInventory.weapons)
				{
					var w = kv.Value;
					if (w == null || w.weaponData == null) continue;
					var entry = new IOSRunSaveWeapon
					{
						eWeapon = (int)kv.Key,
						level = w.level,
						enabled = w.enabled
					};
					var ups = w.ExportUpgrades();
					if (ups != null)
					{
						foreach (var offer in ups)
						{
							var savedOffer = new List<IOSRunSaveStatMod>();
							if (offer != null)
							{
								foreach (var m in offer)
								{
									if (m == null) continue;
									savedOffer.Add(new IOSRunSaveStatMod
									{
										stat = (int)m.stat,
										modifyType = (int)m.modifyType,
										modification = m.modification
									});
								}
							}
							entry.upgrades.Add(savedOffer);
						}
					}
					data.weapons.Add(entry);
				}
			}

			if (inv.tomeInventory != null)
			{
				foreach (var kv in inv.tomeInventory.tomeLevels)
				{
					if (!inv.tomeInventory.tomeUpgrade.TryGetValue(kv.Key, out var mod) || mod == null) continue;
					data.tomes.Add(new IOSRunSaveTome
					{
						eTome = (int)kv.Key,
						level = kv.Value,
						stat = (int)mod.stat,
						modifyType = (int)mod.modifyType,
						modification = mod.modification
					});
				}
			}

			if (inv.itemInventory != null)
			{
				foreach (var kv in inv.itemInventory.items)
				{
					if (kv.Value == null || kv.Value.amount <= 0) continue;
					data.items.Add(new IOSRunSaveItem
					{
						eItem = (int)kv.Key,
						amount = kv.Value.amount
					});
				}
			}

			if (inv.statInventory != null)
			{
				foreach (var kv in inv.statInventory.permanentChanges)
				{
					if (kv.Value == null) continue;
					foreach (var m in kv.Value)
					{
						if (m == null) continue;
						data.permanentStats.Add(new IOSRunSaveStatMod
						{
							stat = (int)m.stat,
							modifyType = (int)m.modifyType,
							modification = m.modification
						});
					}
				}
			}

			string path = SaveFilePath;
			string dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			string tmp = path + ".tmp";
			string json = JsonConvert.SerializeObject(data, Formatting.None);
			File.WriteAllText(tmp, json);
			try
			{
				if (File.Exists(path)) File.Replace(tmp, path, null);
				else File.Move(tmp, path);
			}
			catch
			{
				File.Copy(tmp, path, true);
				if (File.Exists(tmp)) File.Delete(tmp);
			}
			lastSaveRealtime = now;
			Debug.Log($"IOSRunSaveManager: saved run ({reason}) char={(ECharacter)data.character} map={(EMap)data.map} stage={data.stageIndex + 1} stageT={data.stageTimer:F1}s seed={data.mapSeed}/{data.tileSeed} pos=({feetPos.x:F1},{feetPos.y:F1},{feetPos.z:F1}) lvl={data.level}");
			return true;
		}
		catch (Exception e)
		{
			Debug.LogWarning("IOSRunSaveManager: failed to save run: " + e.Message);
			return false;
		}
#else
		return false;
#endif
	}

	public static IOSRunSaveData LoadSavedRun()
	{
#if UNITY_IOS && !UNITY_EDITOR
		try
		{
			string path = SaveFilePath;
			if (!File.Exists(path)) return null;
			string json = File.ReadAllText(path);
			if (string.IsNullOrEmpty(json)) return null;
			return JsonConvert.DeserializeObject<IOSRunSaveData>(json);
		}
		catch (Exception e)
		{
			Debug.LogWarning("IOSRunSaveManager: failed to read saved run: " + e.Message);
			return null;
		}
#else
		return null;
#endif
	}

	internal static bool IsSpanishLocale()
	{
		try
		{
			return LocalizationSettings.SelectedLocale?.Identifier.Code.StartsWith("es", StringComparison.OrdinalIgnoreCase) == true;
		}
		catch
		{
			return false;
		}
	}

	public static void TryOfferResumeInMainMenu(MonoBehaviour host)
	{
#if UNITY_IOS && !UNITY_EDITOR
		if (offeredPromptThisMenuVisit || host == null) return;
		var data = LoadSavedRun();
		if (data == null) return;
		offeredPromptThisMenuVisit = true;
		host.StartCoroutine(OfferResumeDelayed(data));
#endif
	}

	private static IEnumerator OfferResumeDelayed(IOSRunSaveData data)
	{
		yield return new WaitForSecondsRealtime(0.45f);
		if (!MapController.IsMainMenu()) yield break;
		var dyn = AlwaysUi.Instance != null ? AlwaysUi.Instance.dynamicWindows : null;
		if (dyn == null || dyn.HasWindows()) yield break;

		string charName = ((ECharacter)data.character).ToString();
		var charData = DataManager.Instance != null ? DataManager.Instance.GetCharacterData((ECharacter)data.character) : null;
		if (charData != null) charName = charData.GetName();

		string mapName = ((EMap)data.map).ToString();
		if (DataManager.Instance != null && DataManager.Instance.maps != null)
		{
			var mapData = DataManager.Instance.maps.Find(m => m != null && m.eMap == (EMap)data.map);
			if (mapData != null)
			{
				string localizedMap = mapData.GetName();
				if (!string.IsNullOrEmpty(localizedMap)) mapName = localizedMap;
			}
		}

		bool es = IsSpanishLocale();
		int mins = Mathf.FloorToInt(data.runTimer / 60f);
		int secs = Mathf.FloorToInt(data.runTimer % 60f);
		string stageLabel = data.isFinalBossStage
			? (es ? "Jefe Final" : "Final Boss")
			: (es ? $"Etapa {data.stageIndex + 1}" : $"Stage {data.stageIndex + 1}");
		string header = es ? "Partida guardada" : "Saved Run";
		string msg = es
			? $"{charName} · {mapName} · {stageLabel}\nNv. {data.level} · {mins:00}:{secs:00} · {Mathf.FloorToInt(data.gold)} oro\n\n¿Retomar tu partida en curso?"
			: $"{charName} · {mapName} · {stageLabel}\nLv. {data.level} · {mins:00}:{secs:00} · {Mathf.FloorToInt(data.gold)} gold\n\nResume your run in progress?";

		if (dyn.dynamicWindowPromptPrefab != null && dyn.contentParent != null)
		{
			var prompt = UnityEngine.Object.Instantiate(dyn.dynamicWindowPromptPrefab, dyn.contentParent).GetComponent<DWindowPrompt>();
			if (prompt != null)
			{
				prompt.SetChoices(es ? "Retomar" : "Resume", es ? "Descartar" : "Discard", ClearSavedRun);
				prompt.Set(header, msg, () => ResumeSavedRun(data));
				yield break;
			}
		}
		dyn.NewWindowPrompt(header, msg, () => ResumeSavedRun(data));
	}

	private static ChallengeData FindChallengeData(MapData mapData, string challengeName)
	{
		if (string.IsNullOrEmpty(challengeName)) return null;
		if (mapData != null && mapData.stages != null)
		{
			foreach (var stage in mapData.stages)
			{
				if (stage == null || stage.challenges == null) continue;
				foreach (var ch in stage.challenges)
				{
					if (ch != null && (ch.name == challengeName || ch.internalName == challengeName))
						return ch;
				}
			}
		}
		foreach (var ch in Resources.FindObjectsOfTypeAll<ChallengeData>())
		{
			if (ch != null && (ch.name == challengeName || ch.internalName == challengeName))
				return ch;
		}
		return null;
	}

	public static void ResumeSavedRun(IOSRunSaveData data)
	{
		if (data == null || DataManager.Instance == null) return;
		var mapData = DataManager.Instance.maps.Find(m => m != null && m.eMap == (EMap)data.map);
		var charData = DataManager.Instance.GetCharacterData((ECharacter)data.character);
		if (mapData == null || charData == null)
		{
			Debug.LogWarning("IOSRunSaveManager: missing mapData or charData for resume.");
			ClearSavedRun();
			return;
		}

		var runConfig = new RunConfig
		{
			mapData = mapData,
			mapTierIndex = Mathf.Clamp(data.mapTierIndex, 0, 2),
			musicTrackIndex = data.musicTrackIndex,
			challenge = FindChallengeData(mapData, data.challengeName)
		};
		if (mapData.stages != null && mapData.stages.Length > 0)
			runConfig.stageData = mapData.stages[Mathf.Clamp(data.stageIndex, 0, mapData.stages.Length - 1)];

		CharacterMenu.selectedCharacter = charData.eCharacter;

		// Arm independent restore flags so Awake/Start order differences between tiled
		// maps (MapGenerationController.Awake -> Spawn) and procedural maps (yield -> Start)
		// can never wipe timers or skip RunUnlockables/inventory restoration.
		activeSceneResumeData = data;
		pendingPlayerRestore = true;
		pendingTimersRestore = true;
		pendingMapSeedRestore = data.hasMapSeed;
		pendingTileSeedRestore = data.hasTileSeed;
		pendingPlayerTransformRestore = data.hasPlayerTransform;

		MapController.PrepareResumedRun(runConfig, data.stageIndex, data.isFinalBossStage, null);

		string sceneName = data.isFinalBossStage ? "FinalBossMap" : "GeneratedMap";
		Debug.Log($"IOSRunSaveManager: resuming saved run into {sceneName} (stage={data.stageIndex + 1}, stageT={data.stageTimer:F1}s, lvl={data.level}, seed={data.mapSeed}/{data.tileSeed})");
		if (TransitionUI.Instance != null) TransitionUI.Instance.StartLoadingMap(sceneName);
		else SceneManager.LoadScene(sceneName);
	}

	public static void ApplyPendingResumeTimersToScene(GameManager gm)
	{
		if (!pendingTimersRestore || activeSceneResumeData == null) return;
		pendingTimersRestore = false;
		var data = activeSceneResumeData;

		MyTime.runTimer = Mathf.Max(0f, data.runTimer);
		MyTime.difficultyTimer = Mathf.Max(0f, data.difficultyTimer);
		MyTime.stageTimer = Mathf.Max(0f, data.stageTimer);
		MyTime.finalSwarmTimer = Mathf.Max(0f, data.finalSwarmTimer);
		if (gm != null) gm.bossCurses = data.bossCurses;
		RunStats.RestoreStats(data.runStats);
		MoneyUtility.RestoreChestsPurchased(data.chestsPurchased);
		// Re-apply RunUnlockables AFTER GameManager.Start()'s A_RunStarted has initialized pools.
		RunUnlockables.RestoreRunUnlockables(data.banishedItems, data.pickedUpItems);
		EnemyManager.Instance?.summonerController?.FastForwardToStageTimer(MyTime.stageTimer);

		// On tiled maps (Forest/Graveyard), MyPlayer.Spawn ran during Awake before MyTime.OnNewStageStarted
		// reset timeScale back to 1f — re-arm slow-mo + invulnerability grace now that Start() is done.
		if (WasRestoredThisScene)
			TriggerResumeGrace(0.35f, 2.5f, 2.5f);

		Debug.Log($"IOSRunSaveManager: restored scene timers & run stats (runTimer={MyTime.runTimer:F1}s, stageTimer={MyTime.stageTimer:F1}s, chests={data.chestsPurchased}, curses={data.bossCurses})");
	}

	public static bool TryRestorePendingIntoLivePlayer(MyPlayer player)
	{
		if (!pendingPlayerRestore || activeSceneResumeData == null || player == null || player.inventory == null || DataManager.Instance == null)
			return false;

		var data = activeSceneResumeData;
		var inv = player.inventory;
		IsRestoringRun = true;
		WasRestoredThisScene = true;

		try
		{
			inv.banishes = data.banishes;
			inv.refreshes = data.refreshes;
			inv.skips = data.skips;
			inv.banishesUsed = data.banishesUsed;
			inv.refreshesUsed = data.refreshesUsed;
			inv.skipsUsed = data.skipsUsed;
			inv.RestoreGold(data.gold);

			int restoredLevel = Mathf.Max(1, data.level);
			if (inv.playerXp != null)
			{
				inv.playerXp.xp = Mathf.Max(0, data.xp);
				inv.playerXp.level = restoredLevel;
			}

			// Restore weapons cleanly (replacing default starting weapon when saved list is present)
			if (inv.weaponInventory != null && data.weapons != null && data.weapons.Count > 0)
			{
				inv.weaponInventory.Cleanup();
				inv.weaponInventory.weapons.Clear();
				foreach (var sw in data.weapons)
				{
					var wData = DataManager.Instance.GetWeapon((EWeapon)sw.eWeapon);
					if (wData == null) continue;
					inv.weaponInventory.AddWeapon(wData, null);
					if (inv.weaponInventory.weapons.TryGetValue(wData.eWeapon, out var wb))
					{
						var restoredUps = new List<List<StatModifier>>();
						if (sw.upgrades != null)
						{
							foreach (var offer in sw.upgrades)
							{
								var list = new List<StatModifier>();
								if (offer != null)
								{
									foreach (var sm in offer)
										list.Add(new StatModifier { stat = (EStat)sm.stat, modifyType = (EStatModifyType)sm.modifyType, modification = sm.modification });
								}
								restoredUps.Add(list);
							}
						}
						wb.RestoreFromSave(sw.level, sw.enabled, restoredUps);
						if (!sw.enabled) inv.weaponInventory.ToggleWeapon(wData.eWeapon, false);
					}
				}
				inv.weaponInventory.RecalculateState();
			}

			// Restore tomes directly without re-triggering Chaos Tome random rolls (already in permanentStats)
			if (inv.tomeInventory != null && data.tomes != null)
			{
				inv.tomeInventory.tomeLevels.Clear();
				inv.tomeInventory.tomeUpgrade.Clear();
				inv.tomeInventory.statToTomes.Clear();
				foreach (var st in data.tomes)
				{
					ETome eTome = (ETome)st.eTome;
					EStat eStat = (EStat)st.stat;
					inv.tomeInventory.tomeLevels[eTome] = Mathf.Max(1, st.level);
					inv.tomeInventory.tomeUpgrade[eTome] = new StatModifier
					{
						stat = eStat,
						modifyType = (EStatModifyType)st.modifyType,
						modification = st.modification
					};
					if (!inv.tomeInventory.statToTomes.ContainsKey(eStat))
						inv.tomeInventory.statToTomes[eStat] = new HashSet<ETome>();
					inv.tomeInventory.statToTomes[eStat].Add(eTome);
				}
			}

			// Restore items in live scene context (RunUnlockables null-guarded if GameManager.Start hasn't fired yet)
			if (inv.itemInventory != null && data.items != null)
			{
				foreach (var si in data.items)
				{
					if (si.amount <= 0) continue;
					inv.itemInventory.AddItem((EItem)si.eItem, si.amount);
				}
				if (data.demonicSoulStacks > 0 && inv.itemInventory.GetItem(EItem.DemonicSoul) is ItemDemonicSoul soul)
					soul.RestoreStacks(data.demonicSoulStacks);
				if (data.demonicBloodStacks > 0 && inv.itemInventory.GetItem(EItem.DemonicBlood) is ItemDemonicBlood blood)
					blood.RestoreStacks(data.demonicBloodStacks);
			}

			// Restore RunUnlockables if already initialized (will also be re-applied after A_RunStarted in GameManager.Start)
			RunUnlockables.RestoreRunUnlockables(data.banishedItems, data.pickedUpItems);

			// Replace permanent modifiers cleanly to prevent duplicates
			if (inv.statInventory != null && data.permanentStats != null)
			{
				inv.statInventory.permanentChanges.Clear();
				foreach (var sm in data.permanentStats)
				{
					var mod = new StatModifier
					{
						stat = (EStat)sm.stat,
						modifyType = (EStatModifyType)sm.modifyType,
						modification = sm.modification
					};
					if (!inv.statInventory.permanentChanges.ContainsKey(mod.stat))
						inv.statInventory.permanentChanges[mod.stat] = new List<StatModifier>();
					inv.statInventory.permanentChanges[mod.stat].Add(mod);
				}
			}

			// Restore level-derived bonuses without firing global PlayerXp.A_LevelUp (which opens LevelupScreen)
			inv.playerHealth?.RestoreLevel(restoredLevel);
			inv.passiveAbility?.OnRestoreLevel(restoredLevel);

			if (inv.playerStats != null)
			{
				foreach (EStat st in Enum.GetValues(typeof(EStat)))
					StatInventory.A_StatsChanged?.Invoke(st);
				inv.playerStats.ForceUpdateStats();
			}
			inv.playerHealth?.RestoreSavedHealth(data.hp, data.shield, data.overheal);

			Debug.Log($"IOSRunSaveManager: restored live player inventory (lvl={restoredLevel}, hp={inv.playerHealth?.hp}/{inv.playerHealth?.maxHp}, weapons={inv.weaponInventory?.weapons.Count ?? 0}, items={inv.itemInventory?.items.Count ?? 0})");
			return true;
		}
		catch (Exception e)
		{
			Debug.LogWarning("IOSRunSaveManager: failed restoring live player inventory: " + e.Message);
			IsRestoringRun = false;
			pendingPlayerRestore = false;
			return false;
		}
	}

	public static void FinishRestoreAfterInventoryInit(MyPlayer player)
	{
		try
		{
			if (activeSceneResumeData != null && player != null && player.inventory != null)
			{
				var data = activeSceneResumeData;
				var inv = player.inventory;
				if (inv.playerStats != null)
				{
					foreach (EStat st in Enum.GetValues(typeof(EStat)))
						StatInventory.A_StatsChanged?.Invoke(st);
					inv.playerStats.ForceUpdateStats();
				}
				inv.playerHealth?.RestoreSavedHealth(data.hp, data.shield, data.overheal);
				// Ensure gold HUD listeners also receive restored gold after inventory init
				inv.RestoreGold(data.gold);
			}
		}
		finally
		{
			IsRestoringRun = false;
			pendingPlayerRestore = false;
		}
	}
}
