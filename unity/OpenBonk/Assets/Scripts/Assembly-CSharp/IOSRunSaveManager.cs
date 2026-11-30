using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Actors.Enemies;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Game.Other;
using Assets.Scripts.Game.Spawning;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Inventory__Items__Pickups.Stats;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using Assets.Scripts.Managers;
using Assets.Scripts.Menu.Shop;
using Assets.Scripts.Saves___Serialization.Progression.Stats;
using Assets.Scripts.UI;
using Assets.Scripts.UI.DynamicWindows;
using Assets.Scripts.Utility;
using Assets.Scripts._Data.MapsAndStages;
using Assets.Scripts._Data.Tomes;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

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
public class IOSRunSaveConsumed
{
	public string type;
	public int qx;
	public int qz;
}

[Serializable]
public class IOSRunSaveBoss
{
	public int eEnemy;
	public int enemyFlag;
	public float hp;
	public float maxHp;
	public float posX;
	public float posY;
	public float posZ;
}

[Serializable]
public class IOSRunSaveCrowdGroup
{
	public int eEnemy;
	public bool isElite;
	public bool isSwarm;
	public int count;
}

[Serializable]
public class IOSRunSaveData
{
	public int version = 4;
	public string savedAtUtc;
	public int character;
	public int map;
	public int mapTierIndex;
	public int stageIndex;
	public bool isFinalBossStage;
	public int musicTrackIndex = -1;
	public string challengeName;
	public int bossCurses;
	public int bossState; // 0=intact, 1=spotted, 2=fighting, 3=defeated
	public bool bossPortalOpened;
	public int minibossCount = -1;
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
	public bool hasGenCounts;
	public int genChestCount;
	public int genBeaconExtra;
	public int genPumpkinSmall;
	public int genPumpkinBig;
	public int layoutFingerprint;
	public List<IOSRunSaveConsumed> layoutAnchors = new List<IOSRunSaveConsumed>();
	public List<IOSRunSaveBoss> activeBosses = new List<IOSRunSaveBoss>();
	public List<IOSRunSaveCrowdGroup> crowdGroups = new List<IOSRunSaveCrowdGroup>();
	public bool hasActiveSwarm;
	public float swarmRemainingSeconds;
	public List<int> swarmEnemies = new List<int>();
	public List<int> stageEnemies = new List<int>();
	public List<int> minibossPool = new List<int>();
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
	public List<IOSRunSaveConsumed> consumedInteractables = new List<IOSRunSaveConsumed>();
	public List<int> banishedItems = new List<int>();
	public Dictionary<int, int> pickedUpItems = new Dictionary<int, int>();
	public Dictionary<string, float> runStats = new Dictionary<string, float>();
}

/// <summary>
/// Mobile-friendly mid-run Save & Resume + return-to-run invulnerability grace for iOS.
/// Checkpoints run state (including deterministic map/tile seeds, generation counts, consumed
/// interactables, boss/portal state, and exact player transform) in safe gameplay states,
/// exposes a native Continue button + info subtitle in MainMenu, and restores state cleanly.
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
	private static bool pendingWorldStateRestore;
	private static GameObject continueButtonObj;
	private static TextMeshProUGUI continueLabelTmp;
	private static TextMeshProUGUI continueSubtitleTmp;
	private static float lastSaveRealtime = -999f;
	private float nextAutoSaveTime;

	// Stage-local deterministic map state (cleared on new stage unless resuming)
	private static readonly List<IOSRunSaveConsumed> stageConsumed = new List<IOSRunSaveConsumed>();
	private static readonly List<IOSRunSaveConsumed> currentLayoutAnchors = new List<IOSRunSaveConsumed>();
	private static readonly List<IOSRunSaveCrowdGroup> pendingCrowdGroups = new List<IOSRunSaveCrowdGroup>();
	private Coroutine activeCrowdCoroutine;
	private static int currentGenChestCount = -1;
	private static int currentGenBeaconExtra;
	private static int currentGenPumpkinSmall;
	private static int currentGenPumpkinBig;
	private static int currentLayoutFingerprint;

	public static bool HasPendingResume => pendingPlayerRestore || pendingTimersRestore || pendingWorldStateRestore;
	public static bool HasActiveSceneResume => activeSceneResumeData != null;
	public static bool IsRestoringRun { get; private set; }
	public static bool WasRestoredThisScene { get; private set; }

	private static string SaveFilePath => Path.Combine(Application.persistentDataPath, "Saves", "LocalDir", "ios_run_resume.json");
	private static string RunLogFilePath => Path.Combine(Application.persistentDataPath, "Saves", "LocalDir", "ios_last_run.log");
	private static readonly Queue<string> recentLogLines = new Queue<string>(160);

	private static void HandleUnityLogMessage(string condition, string stackTrace, LogType type)
	{
		if (type == LogType.Log && (condition == null || (!condition.StartsWith("IOSRunSaveManager") && !condition.StartsWith("iOS gameplay route") && !condition.StartsWith("Procedural map generated"))))
			return;
		string ts = DateTime.UtcNow.ToString("HH:mm:ss.fff");
		string line = $"[{ts}][{type}] {condition}";
		if (type == LogType.Exception && !string.IsNullOrEmpty(stackTrace))
			line += " | " + stackTrace.Replace('\n', ' ');
		if (recentLogLines.Count >= 150) recentLogLines.Dequeue();
		recentLogLines.Enqueue(line);
	}

	private static void FlushRunLogToDisk()
	{
#if UNITY_IOS && !UNITY_EDITOR
		try
		{
			if (recentLogLines.Count == 0) return;
			string path = RunLogFilePath;
			string dir = Path.GetDirectoryName(path);
			if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
			File.WriteAllLines(path, recentLogLines.ToArray());
		}
		catch
		{
		}
#endif
	}

#if UNITY_IOS && !UNITY_EDITOR
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	private static void Bootstrap()
	{
		if (instance != null) return;
		Application.logMessageReceived -= HandleUnityLogMessage;
		Application.logMessageReceived += HandleUnityLogMessage;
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
		MapGenerationController.A_PreGeneration += OnPreMapGeneration;
		MapGenerationController.A_GenerationComplete += OnMapGenerationComplete;
		DetectInteractables.A_Interacted += OnInteractableUsed;
	}

	private void OnDisable()
	{
		SceneManager.sceneLoaded -= OnSceneLoaded;
		PlayerHealth.A_Died -= OnPlayerDied;
		GameManager.A_GameOver -= OnGameOver;
		MapGenerationController.A_PreGeneration -= OnPreMapGeneration;
		MapGenerationController.A_GenerationComplete -= OnMapGenerationComplete;
		DetectInteractables.A_Interacted -= OnInteractableUsed;
	}

	private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
	{
		WasRestoredThisScene = false;
		IsRestoringRun = false;
		if (scene.name == "MainMenu")
		{
			ResetResumeState();
			continueButtonObj = null;
			continueLabelTmp = null;
			continueSubtitleTmp = null;
		}
		else if (scene.name == "GeneratedMap" || scene.name == "FinalBossMap")
		{
			if (!pendingPlayerRestore && !pendingTimersRestore)
				ResetResumeState();
			nextAutoSaveTime = Time.realtimeSinceStartup + 35f;
		}
	}

	private static void ResetResumeState()
	{
		if (instance != null && instance.activeCrowdCoroutine != null)
		{
			instance.StopCoroutine(instance.activeCrowdCoroutine);
			instance.activeCrowdCoroutine = null;
		}
		pendingCrowdGroups.Clear();
		activeSceneResumeData = null;
		pendingPlayerRestore = false;
		pendingTimersRestore = false;
		pendingMapSeedRestore = false;
		pendingTileSeedRestore = false;
		pendingPlayerTransformRestore = false;
		pendingWorldStateRestore = false;
		IsRestoringRun = false;
	}

	private void OnPreMapGeneration()
	{
		currentLayoutFingerprint = 0;
		currentLayoutAnchors.Clear();
		if (!pendingWorldStateRestore)
		{
			if (activeCrowdCoroutine != null)
			{
				StopCoroutine(activeCrowdCoroutine);
				activeCrowdCoroutine = null;
			}
			pendingCrowdGroups.Clear();
			stageConsumed.Clear();
			currentGenChestCount = -1;
			currentGenBeaconExtra = 0;
			currentGenPumpkinSmall = 0;
			currentGenPumpkinBig = 0;
			if (!pendingPlayerRestore && !pendingTimersRestore)
			{
				activeSceneResumeData = null;
				WasRestoredThisScene = false;
			}
		}
	}

	private void OnMapGenerationComplete()
	{
		// Wait 1 frame so all spawned interactables run Start() and register with InteractablesStatus
		// before computing layout fingerprint/anchors or restoring consumed interactables & boss state.
		StartCoroutine(FinalizeGeneratedMapAfterStart());
	}

	private IEnumerator FinalizeGeneratedMapAfterStart()
	{
		yield return null;
		CaptureCurrentLayoutMetadata();
		if (pendingWorldStateRestore && activeSceneResumeData != null)
		{
			float waitUntil = Time.realtimeSinceStartup + 2f;
			while ((EnemyManager.Instance == null || EnemyManager.Instance.summonerController == null || MyPlayer.Instance == null) &&
				Time.realtimeSinceStartup < waitUntil)
			{
				yield return null;
			}
			var resumeSnapshot = activeSceneResumeData;
			pendingWorldStateRestore = false;
			ApplyWorldStateFromResume(resumeSnapshot);
			if (GameManager.Instance != null && !GameManager.Instance.IsPlaying() && !GameManager.Instance.isGameOver)
				GameManager.Instance.StartPlaying();
			if (resumeSnapshot.hasActiveSwarm && resumeSnapshot.swarmRemainingSeconds > 0.5f)
				EnemyManager.Instance?.summonerController?.RestoreMidStageSwarm(resumeSnapshot.swarmRemainingSeconds, resumeSnapshot.swarmEnemies);
			TriggerResumeGrace(2.5f);
			StartCrowdCatchupBurst(resumeSnapshot.crowdGroups);
			if (!pendingPlayerRestore && !pendingTimersRestore && !pendingMapSeedRestore && !pendingTileSeedRestore && !pendingPlayerTransformRestore)
				activeSceneResumeData = null;
		}
	}

	private void StartCrowdCatchupBurst(List<IOSRunSaveCrowdGroup> savedCrowd)
	{
		if (activeCrowdCoroutine != null)
		{
			StopCoroutine(activeCrowdCoroutine);
			activeCrowdCoroutine = null;
		}
		pendingCrowdGroups.Clear();
		if (savedCrowd == null || savedCrowd.Count == 0) return;
		for (int i = 0; i < savedCrowd.Count; i++)
		{
			var g = savedCrowd[i];
			if (g == null || g.count <= 0) continue;
			pendingCrowdGroups.Add(new IOSRunSaveCrowdGroup
			{
				eEnemy = g.eEnemy,
				isElite = g.isElite,
				isSwarm = g.isSwarm,
				count = g.count
			});
		}
		if (pendingCrowdGroups.Count > 0)
			activeCrowdCoroutine = StartCoroutine(SpawnSavedCrowdRapidly());
	}

	private IEnumerator SpawnSavedCrowdRapidly()
	{
		string targetScene = SceneManager.GetActiveScene().name;
		int totalToSpawn = 0;
		for (int i = 0; i < pendingCrowdGroups.Count; i++)
			totalToSpawn += pendingCrowdGroups[i].count;

		// Aim to repopulate the entire saved horde within ~1.5s (5–18 enemies/frame, zero frame hitch).
		int perFrame = Mathf.Clamp(Mathf.CeilToInt(totalToSpawn / 45f), 5, 18);
		int spawnedTotal = 0;
		int cursor = 0;

		while (pendingCrowdGroups.Count > 0)
		{
			if (SceneManager.GetActiveScene().name != targetScene ||
				GameManager.Instance == null || GameManager.Instance.isGameOver ||
				MyPlayer.Instance == null || (MyPlayer.Instance.inventory?.playerHealth?.IsDead() == true) ||
				EnemyManager.Instance == null || DataManager.Instance == null)
			{
				pendingCrowdGroups.Clear();
				activeCrowdCoroutine = null;
				yield break;
			}

			if (MyTime.paused || !GameManager.Instance.IsPlaying())
			{
				yield return null;
				continue;
			}

			var sc = EnemyManager.Instance.summonerController;
			int stageWaveId = sc != null ? sc.GetStageSummonerId() : 0;
			int swarmWaveId = sc != null ? sc.GetActiveSwarmSummonerId() : -1;

			int spawnedThisFrame = 0;
			int attemptsThisFrame = 0;
			int maxAttempts = perFrame * 2;
			while (spawnedThisFrame < perFrame && attemptsThisFrame < maxAttempts && pendingCrowdGroups.Count > 0)
			{
				if (!EnemyManager.Instance.CanSpawnEnemy())
				{
					// Pool/cap is saturated; drop remaining catch-up queue cleanly.
					pendingCrowdGroups.Clear();
					break;
				}
				attemptsThisFrame++;
				if (cursor >= pendingCrowdGroups.Count) cursor = 0;
				var grp = pendingCrowdGroups[cursor];
				var eData = DataManager.Instance.GetEnemyData((EEnemy)grp.eEnemy);
				if (eData == null || grp.count <= 0)
				{
					pendingCrowdGroups.RemoveAt(cursor);
					continue;
				}

				Vector3 pos = SpawnPositions.GetEnemySpawnPosition(eData, 25, false);
				if (pos != SpawnPositions.INVALID_POS)
				{
					int waveId = grp.isSwarm && swarmWaveId >= 0 ? swarmWaveId : stageWaveId;
					EEnemyFlag flag = grp.isElite ? EEnemyFlag.Elite : EEnemyFlag.None;
					Enemy spawned = EnemyManager.Instance.SpawnEnemy(eData, pos, waveId, false, flag, false);
					if (spawned != null)
					{
						if (grp.isSwarm)
						{
							spawned.SetSwarmMultiplierHp(1.3f);
							spawned.SetSpeedMultiplier(1.2f);
						}
						grp.count--;
						spawnedThisFrame++;
						spawnedTotal++;
						if (grp.count <= 0)
						{
							pendingCrowdGroups.RemoveAt(cursor);
							continue;
						}
					}
				}
				cursor++;
			}
			yield return null;
		}

		Debug.Log($"IOSRunSaveManager: rapid crowd catch-up spawned {spawnedTotal}/{totalToSpawn} enemies");
		activeCrowdCoroutine = null;
	}

	private static void CaptureCurrentLayoutMetadata()
	{
		currentLayoutAnchors.Clear();
		var chests = FindObjectsByType<InteractableChest>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
		var chestCoords = new List<long>();
		if (chests != null)
		{
			for (int i = 0; i < chests.Length; i++)
			{
				if (chests[i] == null || chests[i].isInCrypt) continue;
				Vector3 p = chests[i].transform.position;
				int qx = Mathf.RoundToInt(p.x * 2f);
				int qz = Mathf.RoundToInt(p.z * 2f);
				chestCoords.Add(((long)qx << 32) ^ (uint)qz);
			}
		}
		chestCoords.Sort();
		int chestLimit = Mathf.Min(6, chestCoords.Count);
		for (int i = 0; i < chestLimit; i++)
		{
			currentLayoutAnchors.Add(new IOSRunSaveConsumed
			{
				type = nameof(InteractableChest),
				qx = (int)(chestCoords[i] >> 32),
				qz = (int)chestCoords[i]
			});
		}

		var shrines = FindObjectsByType<ChargeShrine>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
		var shrineCoords = new List<long>();
		if (shrines != null)
		{
			for (int i = 0; i < shrines.Length; i++)
			{
				if (shrines[i] == null) continue;
				Vector3 p = shrines[i].transform.position;
				int qx = Mathf.RoundToInt(p.x * 2f);
				int qz = Mathf.RoundToInt(p.z * 2f);
				shrineCoords.Add(((long)qx << 32) ^ (uint)qz);
			}
		}
		shrineCoords.Sort();
		int shrineLimit = Mathf.Min(6, shrineCoords.Count);
		for (int i = 0; i < shrineLimit; i++)
		{
			currentLayoutAnchors.Add(new IOSRunSaveConsumed
			{
				type = nameof(ChargeShrine),
				qx = (int)(shrineCoords[i] >> 32),
				qz = (int)shrineCoords[i]
			});
		}

		if (chestCoords.Count == 0)
		{
			currentLayoutFingerprint = 0;
			return;
		}
		unchecked
		{
			int hash = 17;
			hash = hash * 31 + chestCoords.Count;
			int limit = Mathf.Min(10, chestCoords.Count);
			for (int i = 0; i < limit; i++)
			{
				hash = hash * 31 + (int)(chestCoords[i] >> 32);
				hash = hash * 31 + (int)chestCoords[i];
			}
			currentLayoutFingerprint = hash == 0 ? 1 : hash;
		}
	}

	private static bool AreLayoutAnchorsValid(IOSRunSaveData data, BaseInteractable[] allInteractables)
	{
		if (data.layoutAnchors != null && data.layoutAnchors.Count > 0 && allInteractables != null)
		{
			int matched = 0;
			for (int a = 0; a < data.layoutAnchors.Count; a++)
			{
				var anchor = data.layoutAnchors[a];
				if (anchor == null || string.IsNullOrEmpty(anchor.type)) continue;
				float ax = anchor.qx * 0.5f;
				float az = anchor.qz * 0.5f;
				for (int i = 0; i < allInteractables.Length; i++)
				{
					var cand = allInteractables[i];
					if (cand == null || cand.GetType().Name != anchor.type) continue;
					Vector3 cp = cand.transform.position;
					float dx = cp.x - ax;
					float dz = cp.z - az;
					if (dx * dx + dz * dz <= 2.25f) // <= 1.5m
					{
						matched++;
						break;
					}
				}
			}
			int required = Mathf.Max(1, Mathf.CeilToInt(data.layoutAnchors.Count * 0.5f));
			Debug.Log($"IOSRunSaveManager: layout anchor check matched {matched}/{data.layoutAnchors.Count} (required={required})");
			return matched >= required;
		}
		return data.layoutFingerprint != 0 && currentLayoutFingerprint == data.layoutFingerprint;
	}

	public static Vector3 ResolveSafeBossRestorePosition(Vector3 savedPos, Vector3 fallbackPos)
	{
		Vector3 candidate = savedPos;
		if (MyPlayer.Instance != null)
		{
			Vector3 playerPos = MyPlayer.Instance.GetFeetPosition();
			Vector3 delta = candidate - playerPos;
			delta.y = 0f;
			if (delta.sqrMagnitude < 36f) // < 6m from player
			{
				Vector3 dir = delta.sqrMagnitude > 0.01f ? delta.normalized : MyPlayer.Instance.transform.forward;
				dir.y = 0f;
				if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
				candidate = playerPos + dir.normalized * 10f;
			}
		}
		if (GameManager.Instance != null &&
			Physics.Raycast(candidate + Vector3.up * 8f, Vector3.down, out RaycastHit hit, 32f,
				GameManager.Instance.whatIsGroundAndObjects, QueryTriggerInteraction.Ignore))
		{
			return hit.point;
		}
		if (GameManager.Instance != null &&
			Physics.Raycast(fallbackPos + Vector3.up * 8f, Vector3.down, out RaycastHit fbHit, 32f,
				GameManager.Instance.whatIsGroundAndObjects, QueryTriggerInteraction.Ignore))
		{
			return fbHit.point;
		}
		return candidate;
	}

	private void OnInteractableUsed(BaseInteractable interactable, bool success)
	{
		if (!success || interactable == null) return;
		if (interactable is InteractableChest || interactable is ChargeShrine || interactable is InteractableBossSpawner) return;
		if (interactable is InteractableShrineCursed || interactable is InteractableShrineGreed ||
			interactable is InteractableShrineMagnet || interactable is InteractableShrineMoai ||
			interactable is InteractableShrineBalance)
		{
			RecordConsumedInteractable(interactable);
		}
	}

	public static void RecordConsumedInteractable(BaseInteractable interactable)
	{
		if (interactable == null || IsRestoringRun) return;
		if (GameManager.Instance != null && GameManager.Instance.isCrypt) return;
		string typeKey = interactable.GetType().Name;
		Vector3 p = interactable.transform.position;
		int qx = Mathf.RoundToInt(p.x * 2f);
		int qz = Mathf.RoundToInt(p.z * 2f);
		for (int i = 0; i < stageConsumed.Count; i++)
		{
			var e = stageConsumed[i];
			if (e.type == typeKey && e.qx == qx && e.qz == qz) return;
		}
		stageConsumed.Add(new IOSRunSaveConsumed { type = typeKey, qx = qx, qz = qz });
	}

	private static void ApplyWorldStateFromResume(IOSRunSaveData data)
	{
		try
		{
			// 1. Restore consumed interactables after verifying layout anchors match (safety net).
			var all = FindObjectsByType<BaseInteractable>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
			bool layoutValid = AreLayoutAnchorsValid(data, all);
			stageConsumed.Clear();
			if (data.consumedInteractables != null && data.consumedInteractables.Count > 0)
			{
				if (layoutValid)
				{
					var usedIndices = new HashSet<int>();
					int restoredCount = 0;
					foreach (var entry in data.consumedInteractables)
					{
						if (entry == null || string.IsNullOrEmpty(entry.type)) continue;
						float targetX = entry.qx * 0.5f;
						float targetZ = entry.qz * 0.5f;
						int bestIdx = -1;
						float bestSqr = 2.25f; // <= 1.5m tolerance
						for (int i = 0; i < all.Length; i++)
						{
							if (usedIndices.Contains(i)) continue;
							var cand = all[i];
							if (cand == null || cand.GetType().Name != entry.type) continue;
							Vector3 cp = cand.transform.position;
							float dx = cp.x - targetX;
							float dz = cp.z - targetZ;
							float sqr = dx * dx + dz * dz;
							if (sqr < bestSqr) { bestSqr = sqr; bestIdx = i; }
						}
						if (bestIdx >= 0)
						{
							usedIndices.Add(bestIdx);
							var target = all[bestIdx];
							bool showInDebug = target.ShowInDebug();
							string dbgName = showInDebug ? target.GetDebugName() : null;
							target.RestoreConsumed();
							if (showInDebug && !string.IsNullOrEmpty(dbgName)) InteractablesStatus.MarkRestoredUsed(dbgName);
							stageConsumed.Add(new IOSRunSaveConsumed { type = entry.type, qx = entry.qx, qz = entry.qz });
							restoredCount++;
						}
					}
					Debug.Log($"IOSRunSaveManager: restored {restoredCount}/{data.consumedInteractables.Count} consumed interactables (fp={currentLayoutFingerprint})");
				}
				else
				{
					Debug.LogWarning($"IOSRunSaveManager: layout mismatch (savedFp={data.layoutFingerprint}, currentFp={currentLayoutFingerprint}, anchors={data.layoutAnchors?.Count ?? 0}); skipping consumed removal safely.");
				}
			}

			// 2. Partition saved active bosses into Stage Bosses vs Timeline Mini-Bosses.
			var savedStageBosses = new List<IOSRunSaveBoss>();
			var savedMiniBosses = new List<IOSRunSaveBoss>();
			if (data.activeBosses != null)
			{
				for (int i = 0; i < data.activeBosses.Count; i++)
				{
					var b = data.activeBosses[i];
					if (b == null || b.hp <= 0f) continue;
					EEnemyFlag flag = (EEnemyFlag)b.enemyFlag;
					if ((flag & EEnemyFlag.StageBoss) != 0) savedStageBosses.Add(b);
					else if ((flag & EEnemyFlag.SummonerMiniboss) != 0) savedMiniBosses.Add(b);
				}
			}

			// 3. Restore Stage Boss spawner, active Stage Boss fight, or defeated/portal state.
			var spawner = FindAnyObjectByType<InteractableBossSpawner>();
			if (spawner != null)
			{
				if (data.bossState >= 3)
				{
					spawner.RestoreDefeated(data.bossPortalOpened);
				}
				else if (data.bossState == 2 && savedStageBosses.Count > 0)
				{
					spawner.RestoreFightingBosses(savedStageBosses);
					Debug.Log($"IOSRunSaveManager: restored {savedStageBosses.Count} active StageBoss(es)");
				}
				else
				{
					spawner.RestoreCurseVisualIfNeeded();
					if (data.bossState >= 1)
						MyPlayer.Instance?.minimapCameraScript?.RestoreBossSpotted();
				}
			}
			else if (data.bossState == 1 || data.bossState == 2)
			{
				MyPlayer.Instance?.minimapCameraScript?.RestoreBossSpotted();
			}

			// 4. Restore active Timeline Mini-Bosses with their exact saved HP & position.
			if (savedMiniBosses.Count > 0 && EnemyManager.Instance != null)
			{
				Vector3 fallback = MyPlayer.Instance != null ? MyPlayer.Instance.GetFeetPosition() + Vector3.forward * 12f : Vector3.zero;
				int restoredMini = 0;
				for (int i = 0; i < savedMiniBosses.Count; i++)
				{
					var mb = savedMiniBosses[i];
					Vector3 pos = ResolveSafeBossRestorePosition(new Vector3(mb.posX, mb.posY, mb.posZ), fallback);
					Enemy boss = EnemyManager.Instance.SpawnBoss((EEnemy)mb.eEnemy, 0, EEnemyFlag.SummonerMiniboss, pos);
					if (boss != null)
					{
						boss.RestoreSavedHealth(mb.hp, mb.maxHp);
						restoredMini++;
					}
				}
				Debug.Log($"IOSRunSaveManager: restored {restoredMini}/{savedMiniBosses.Count} active MiniBoss(es)");
			}
		}
		catch (Exception e)
		{
			Debug.LogWarning("IOSRunSaveManager: failed applying world state: " + e.Message);
		}
	}

	public static void RecordGenerationChestCount(int count) => currentGenChestCount = count;
	public static void RecordGenerationBeaconExtra(int extra) => currentGenBeaconExtra = extra;
	public static void RecordGenerationPumpkinExtra(bool isSmall, int extra)
	{
		if (isSmall) currentGenPumpkinSmall = extra;
		else currentGenPumpkinBig = extra;
	}

	public static bool TryGetResumedChestCount(out int count)
	{
		if (activeSceneResumeData != null && activeSceneResumeData.hasGenCounts && activeSceneResumeData.genChestCount >= 0)
		{
			count = activeSceneResumeData.genChestCount;
			return true;
		}
		count = 0;
		return false;
	}

	public static bool TryGetResumedBeaconExtraShrines(out int extra)
	{
		if (activeSceneResumeData != null && activeSceneResumeData.hasGenCounts)
		{
			extra = activeSceneResumeData.genBeaconExtra;
			return true;
		}
		extra = 0;
		return false;
	}

	public static bool TryGetResumedPumpkinExtra(bool isSmall, out int extra)
	{
		if (activeSceneResumeData != null && activeSceneResumeData.hasGenCounts)
		{
			extra = isSmall ? activeSceneResumeData.genPumpkinSmall : activeSceneResumeData.genPumpkinBig;
			return true;
		}
		extra = 0;
		return false;
	}

	private void OnPlayerDied()
	{
		FlushRunLogToDisk();
		ClearSavedRun();
	}

	private void OnGameOver()
	{
		FlushRunLogToDisk();
		ClearSavedRun();
	}

	private void OnApplicationPause(bool pauseStatus)
	{
		if (pauseStatus)
		{
			TrySaveCurrentRun("OnApplicationPause");
			FlushRunLogToDisk();
		}
	}

	private void OnApplicationFocus(bool hasFocus)
	{
		if (!hasFocus)
		{
			TrySaveCurrentRun("OnApplicationFocusLost");
			FlushRunLogToDisk();
		}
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
		stageConsumed.Clear();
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

	public static int GetActiveSceneMinibossCount()
	{
		return activeSceneResumeData != null ? activeSceneResumeData.minibossCount : -1;
	}

	public static void ApplyResumedEnemyPoolsTo(Assets.Scripts.Game.Spawning.New.SummonerController sc)
	{
		if (sc == null || activeSceneResumeData == null) return;
		sc.RestoreEnemyPools(activeSceneResumeData.stageEnemies, activeSceneResumeData.minibossPool);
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

	public static void TriggerResumeGrace(float graceSeconds = 2.5f)
	{
#if UNITY_IOS && !UNITY_EDITOR
		var gm = GameManager.Instance;
		var player = MyPlayer.Instance;
		if (gm == null || gm.isGameOver || player == null || player.inventory == null || player.inventory.playerHealth == null) return;
		if (player.inventory.playerHealth.IsDead()) return;

		// Grant clean invulnerability grace without activating slow-motion visual/audio filters.
		player.inventory.playerHealth.GrantGraceCooldown(graceSeconds);
#endif
	}

	public static void OnResumedPlayerSpawned()
	{
#if UNITY_IOS && !UNITY_EDITOR
		TriggerResumeGrace(2.5f);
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

			int bossState = 0;
			bool bossPortalOpened = false;
			var spawner = FindAnyObjectByType<InteractableBossSpawner>();
			if (spawner != null)
			{
				if (spawner.IsBossDefeated) { bossState = 3; bossPortalOpened = spawner.IsPortalOpened; }
				else if (spawner.IsBossFighting)
				{
					if (spawner.AreAllFightingBossesDeadOrDying())
					{
						bossState = 3;
						bossPortalOpened = spawner.WouldOpenPortalOnDefeat();
					}
					else bossState = 2;
				}
				else if (player.minimapCameraScript != null && player.minimapCameraScript.IsBossSpotted) bossState = 1;
			}
			else if (player.minimapCameraScript != null && player.minimapCameraScript.IsBossSpotted)
			{
				bossState = 1;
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
				version = 4,
				savedAtUtc = DateTime.UtcNow.ToString("o"),
				character = (int)player.character,
				map = (int)MapController.currentMap.eMap,
				mapTierIndex = MapController.runConfig.mapTierIndex,
				stageIndex = MapController.index,
				isFinalBossStage = MapController.IsFinalBossStage(),
				musicTrackIndex = MapController.runConfig.musicTrackIndex,
				challengeName = MapController.runConfig.challenge != null ? MapController.runConfig.challenge.name : null,
				bossCurses = gm.bossCurses,
				bossState = bossState,
				bossPortalOpened = bossPortalOpened,
				minibossCount = EnemyManager.Instance != null && EnemyManager.Instance.summonerController != null
					? EnemyManager.Instance.summonerController.minibossCount
					: -1,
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
				hasGenCounts = currentGenChestCount >= 0,
				genChestCount = currentGenChestCount,
				genBeaconExtra = currentGenBeaconExtra,
				genPumpkinSmall = currentGenPumpkinSmall,
				genPumpkinBig = currentGenPumpkinBig,
				layoutFingerprint = currentLayoutFingerprint,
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
				runStats = RunStats.ExportStats(),
				stageEnemies = EnemyManager.Instance?.summonerController != null
					? EnemyManager.Instance.summonerController.ExportStageEnemies()
					: new List<int>(),
				minibossPool = EnemyManager.Instance?.summonerController != null
					? EnemyManager.Instance.summonerController.ExportMinibossPool()
					: new List<int>()
			};

			if (EnemyManager.Instance?.summonerController != null &&
				EnemyManager.Instance.summonerController.TryExportMidStageSwarm(out float swarmRem, out List<int> swarmEnemyIds))
			{
				data.hasActiveSwarm = true;
				data.swarmRemainingSeconds = swarmRem;
				data.swarmEnemies = swarmEnemyIds;
			}

			for (int i = 0; i < currentLayoutAnchors.Count; i++)
				data.layoutAnchors.Add(currentLayoutAnchors[i]);

			if (!MapController.IsFinalBossStage() && EnemyManager.Instance != null && EnemyManager.Instance.enemies != null)
			{
				int activeSwarmWaveId = EnemyManager.Instance.summonerController != null
					? EnemyManager.Instance.summonerController.GetActiveSwarmSummonerId()
					: -1;
				var crowdBuckets = new Dictionary<long, IOSRunSaveCrowdGroup>();

				// Include any unspawned catch-up enemies if the player exits again before the rapid burst finishes.
				for (int i = 0; i < pendingCrowdGroups.Count; i++)
				{
					var pg = pendingCrowdGroups[i];
					if (pg == null || pg.count <= 0) continue;
					long key = ((long)pg.eEnemy << 2) | (pg.isElite ? 2L : 0L) | (pg.isSwarm ? 1L : 0L);
					if (!crowdBuckets.TryGetValue(key, out var bucket))
					{
						bucket = new IOSRunSaveCrowdGroup { eEnemy = pg.eEnemy, isElite = pg.isElite, isSwarm = pg.isSwarm, count = 0 };
						crowdBuckets[key] = bucket;
					}
					bucket.count += pg.count;
				}

				foreach (var kv in EnemyManager.Instance.enemies)
				{
					Enemy enemy = kv.Value;
					if (enemy == null || enemy.enemyData == null || enemy.IsDead() || enemy.IsDeadOrDyingNextFrame()) continue;
					if (enemy.enemyData.enemyName == EEnemy.GhostInvincible) continue;
					EEnemyFlag flag = enemy.GetEnemyFlag();
					bool isStageBoss = (flag & EEnemyFlag.StageBoss) != 0;
					bool isMiniBoss = (flag & EEnemyFlag.SummonerMiniboss) != 0;
					if (isStageBoss || isMiniBoss)
					{
						Vector3 feet = enemy.transform.position - Vector3.up * (enemy.meshHeight * 0.5f);
						data.activeBosses.Add(new IOSRunSaveBoss
						{
							eEnemy = (int)enemy.enemyData.enemyName,
							enemyFlag = (int)(isStageBoss ? EEnemyFlag.StageBoss : EEnemyFlag.SummonerMiniboss),
							hp = Mathf.Max(1f, enemy.hp),
							maxHp = Mathf.Max(1f, enemy.maxHp),
							posX = feet.x,
							posY = feet.y,
							posZ = feet.z
						});
						continue;
					}
					if (enemy.IsBoss()) continue;

					bool isElite = enemy.IsElite();
					bool isSwarm = (activeSwarmWaveId >= 0 && enemy.waveNumber == activeSwarmWaveId) || EnemyManager.Instance.IsFinalSwarm();
					int eId = (int)enemy.enemyData.enemyName;
					long key = ((long)eId << 2) | (isElite ? 2L : 0L) | (isSwarm ? 1L : 0L);
					if (!crowdBuckets.TryGetValue(key, out var bucket))
					{
						bucket = new IOSRunSaveCrowdGroup { eEnemy = eId, isElite = isElite, isSwarm = isSwarm, count = 0 };
						crowdBuckets[key] = bucket;
					}
					bucket.count++;
				}

				foreach (var kv in crowdBuckets)
					data.crowdGroups.Add(kv.Value);
			}

			for (int i = 0; i < stageConsumed.Count; i++)
				data.consumedInteractables.Add(stageConsumed[i]);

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
			Debug.Log($"IOSRunSaveManager: saved run ({reason}) char={(ECharacter)data.character} map={(EMap)data.map} stage={data.stageIndex + 1} stageT={data.stageTimer:F1}s boss={bossState} activeBosses={data.activeBosses.Count} crowdGroups={data.crowdGroups.Count} consumed={data.consumedInteractables.Count} anchors={data.layoutAnchors.Count}");
			FlushRunLogToDisk();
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

	private static string BuildContinueSubtitle(IOSRunSaveData data, bool es)
	{
		if (data == null) return string.Empty;
		string charName = ((ECharacter)data.character).ToString();
		if (DataManager.Instance != null)
		{
			var charData = DataManager.Instance.GetCharacterData((ECharacter)data.character);
			if (charData != null)
			{
				string localizedChar = charData.GetName();
				if (!string.IsNullOrEmpty(localizedChar)) charName = localizedChar;
			}
		}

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

		int mins = Mathf.FloorToInt(Mathf.Max(0f, data.runTimer) / 60f);
		int secs = Mathf.FloorToInt(Mathf.Max(0f, data.runTimer) % 60f);
		string lvlPrefix = es ? "Nv." : "Lv.";
		return $"{charName} · {mapName} · {lvlPrefix} {Mathf.Max(1, data.level)} · {mins:00}:{secs:00}";
	}

	public static void RefreshContinueButton(MainMenu menu)
	{
#if UNITY_IOS && !UNITY_EDITOR
		if (menu == null || menu.btnPlay == null) return;
		var savedData = HasSavedRun() ? LoadSavedRun() : null;
		bool hasSave = savedData != null;
		Window menuWindow = menu.tabMenu != null ? menu.tabMenu.GetComponent<Window>() : null;

		if (!hasSave)
		{
			if (continueButtonObj != null) continueButtonObj.SetActive(false);
			if (menuWindow != null)
			{
				menuWindow.startBtn = menu.btnPlay;
				menuWindow.FindAllButtonsInWindow();
			}
			return;
		}

		if (continueButtonObj == null)
		{
			Transform parent = menu.btnPlay.transform.parent;
			continueButtonObj = UnityEngine.Object.Instantiate(menu.btnPlay.gameObject, parent);
			continueButtonObj.name = "B_Continue";
			continueButtonObj.transform.SetSiblingIndex(menu.btnPlay.transform.GetSiblingIndex());

			foreach (var loc in continueButtonObj.GetComponentsInChildren<LocalizeStringEvent>(true))
			{
				loc.OnUpdateString.RemoveAllListeners();
				loc.enabled = false;
				UnityEngine.Object.Destroy(loc);
			}

			var uiButton = continueButtonObj.GetComponent<Button>();
			if (uiButton != null)
			{
				// Replace ButtonClickedEvent to clear serialized persistent Play listener cleanly.
				uiButton.onClick = new Button.ButtonClickedEvent();
				uiButton.onClick.AddListener(() =>
				{
					if (AudioManager.Instance != null) AudioManager.Instance.PlayButtonEnter();
					var saved = LoadSavedRun();
					if (saved != null) ResumeSavedRun(saved);
					else RefreshContinueButton(menu);
				});
			}

			var normalBtn = continueButtonObj.GetComponent<MyButtonNormal>();
			if (normalBtn != null && normalBtn.background != null)
			{
				normalBtn.background.color = new Color(0.22f, 0.52f, 0.36f, 1f);
			}

			var initWrapper = continueButtonObj.GetComponent<ButtonTextWrapper>();
			continueLabelTmp = initWrapper != null && initWrapper.t_text != null
				? initWrapper.t_text
				: continueButtonObj.GetComponentInChildren<TextMeshProUGUI>(true);

			// Create a non-layout subtitle anchored to the right of Continue (does not affect ButtonTextWrapper or VerticalLayoutGroup)
			if (continueLabelTmp != null)
			{
				var subGo = new GameObject("ContinueSubtitle", typeof(RectTransform), typeof(LayoutElement));
				subGo.transform.SetParent(continueButtonObj.transform, false);
				var le = subGo.GetComponent<LayoutElement>();
				le.ignoreLayout = true;
				var subRt = (RectTransform)subGo.transform;
				subRt.anchorMin = new Vector2(1f, 0.5f);
				subRt.anchorMax = new Vector2(1f, 0.5f);
				subRt.pivot = new Vector2(0f, 0.5f);
				subRt.anchoredPosition = new Vector2(20f, 0f);
				subRt.sizeDelta = new Vector2(560f, 44f);
				continueSubtitleTmp = subGo.AddComponent<TextMeshProUGUI>();
				continueSubtitleTmp.font = continueLabelTmp.font;
				continueSubtitleTmp.fontSharedMaterial = continueLabelTmp.fontSharedMaterial;
				continueSubtitleTmp.fontSize = 24f;
				continueSubtitleTmp.alignment = TextAlignmentOptions.MidlineLeft;
				continueSubtitleTmp.enableWordWrapping = false;
				continueSubtitleTmp.color = new Color(0.92f, 0.97f, 0.92f, 0.88f);
				continueSubtitleTmp.raycastTarget = false;
			}
		}

		continueButtonObj.SetActive(true);

		bool es = IsSpanishLocale();
		string label = es ? "Continuar" : "Continue";
		if (continueLabelTmp != null)
		{
			continueLabelTmp.text = label;
			continueLabelTmp.ForceMeshUpdate();
			Vector2 pref = continueLabelTmp.GetPreferredValues(label);
			RectTransform tr = continueLabelTmp.rectTransform;
			if (pref.x > tr.sizeDelta.x)
				tr.sizeDelta = new Vector2(Mathf.Ceil(pref.x + 8f), tr.sizeDelta.y);
		}
		var wrapper = continueButtonObj.GetComponent<ButtonTextWrapper>();
		if (wrapper != null) wrapper.Refresh();

		if (continueSubtitleTmp != null)
		{
			string sub = BuildContinueSubtitle(savedData, es);
			continueSubtitleTmp.text = sub;
			Vector2 subPref = continueSubtitleTmp.GetPreferredValues(sub);
			continueSubtitleTmp.rectTransform.sizeDelta = new Vector2(Mathf.Ceil(subPref.x + 12f), 44f);
		}

		if (menu.btnPlay.transform.parent != null)
			UiUtility.RebuildUi(menu.btnPlay.transform.parent);

		var continueMyBtn = continueButtonObj.GetComponent<MyButton>();
		if (menuWindow != null && continueMyBtn != null)
		{
			menuWindow.startBtn = continueMyBtn;
			menuWindow.FindAllButtonsInWindow();
			if (menu.tabMenu != null && menu.tabMenu.activeInHierarchy)
				ButtonManager.ForceHoverButton(continueMyBtn);
		}
#endif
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
		// can never wipe timers or skip RunUnlockables/inventory/world restoration.
		activeSceneResumeData = data;
		pendingPlayerRestore = true;
		pendingTimersRestore = true;
		pendingMapSeedRestore = data.hasMapSeed;
		pendingTileSeedRestore = data.hasTileSeed;
		pendingPlayerTransformRestore = data.hasPlayerTransform;
		pendingWorldStateRestore = !data.isFinalBossStage;

		MapController.PrepareResumedRun(runConfig, data.stageIndex, data.isFinalBossStage, null);

		string sceneName = data.isFinalBossStage ? "FinalBossMap" : "GeneratedMap";
		Debug.Log($"IOSRunSaveManager: resuming saved run into {sceneName} (stage={data.stageIndex + 1}, stageT={data.stageTimer:F1}s, lvl={data.level}, seed={data.mapSeed}/{data.tileSeed}, boss={data.bossState})");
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
		EnemyManager.Instance?.summonerController?.FastForwardToStageTimer(MyTime.stageTimer, data.minibossCount);
		ApplyResumedEnemyPoolsTo(EnemyManager.Instance?.summonerController);

		if (WasRestoredThisScene)
			TriggerResumeGrace(2.5f);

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
