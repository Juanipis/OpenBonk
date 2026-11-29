using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Managers;
using Assets.Scripts.UI.Localization;
using UnityEngine;

public class InteractableBossSpawner : BaseInteractable
{
	public GameObject minimapIcon;
	private List<Enemy> bossEnemies;
	public static Action A_BossSpawned;
	public static Action<bool> A_BossDefeated;
	public static Action<bool> A_BossStateRestored;
	public static Action<int> A_NumBossesDefeated;
	public GameObject preventObjectsSpawningHere;
	public GameObject portal;
	private int numBossesDefeated;
	private bool bossDefeated;
	private bool portalOpened;
	public GameObject bossCurseFx;

	public bool IsBossDefeated => bossDefeated;
	public bool IsPortalOpened => portalOpened;
	public bool IsBossFighting => bossEnemies != null && bossEnemies.Count > 0;

	public bool AreAllFightingBossesDeadOrDying()
	{
		if (bossEnemies == null || bossEnemies.Count == 0) return false;
		for (int i = 0; i < bossEnemies.Count; i++)
		{
			var b = bossEnemies[i];
			if (b != null && !b.IsDead() && !b.IsDeadOrDyingNextFrame()) return false;
		}
		return true;
	}

	public bool WouldOpenPortalOnDefeat()
	{
		bool completesRun = MapController.IsTierFinalStage() && MapController.currentStage?.stageTimeline?.boss is OpenBonkMapEnemyData;
		return CanSpawnPortal() || completesRun;
	}

	private void Awake()
	{
		Enemy.A_EnemyReleasedFromPool += OnEnemyReleasedFromPool;
		DetectInteractables.A_Interacted += OnInteractable;
	}

	private new void OnDestroy()
	{
		Enemy.A_EnemyReleasedFromPool -= OnEnemyReleasedFromPool;
		DetectInteractables.A_Interacted -= OnInteractable;
		base.OnDestroy();
	}

	private new void Start()
	{
		base.Start();
		preventObjectsSpawningHere.SetActive(false);
	}

	private void OnEnemyReleasedFromPool(Enemy enemy)
	{
		if (bossEnemies == null || !bossEnemies.Remove(enemy)) return;
		if (enemy.enemyData is OpenBonkMapEnemyData && !enemy.IsDead()) return;
		numBossesDefeated++;
		if (bossEnemies.Count != 0) return;
		PickupManager.Instance.PickupAllXp();
		bool opensPortal = CanSpawnPortal();
		var external = MapController.currentMap as OpenBonkExternalMapData;
		bool completesRun = MapController.IsTierFinalStage() && MapController.currentStage.stageTimeline.boss is OpenBonkMapEnemyData;
		if (external != null && external.bossRewards.TryGetValue(MapController.currentStage, out var reward))
			MyPlayer.Instance?.inventory?.itemInventory.AddItem(reward);
		if (opensPortal || completesRun)
		{
			if (completesRun && portal.TryGetComponent<InteractablePortal>(out var exit)) exit.completesExternalRun = true;
			portal.SetActive(true);
			if (GameManager.Instance.uiManager != null && GameManager.Instance.uiManager.objectiveArrow != null)
				GameManager.Instance.uiManager.objectiveArrow.SetTarget(portal.transform, Vector3.up * 2f, 8f, 60f);
		}
		bossDefeated = true;
		portalOpened = opensPortal || completesRun;
		A_BossDefeated?.Invoke(portalOpened);
		A_NumBossesDefeated?.Invoke(numBossesDefeated);
	}

	public void RestoreDefeated(bool opensPortal)
	{
		bossDefeated = true;
		portalOpened = opensPortal;
		bossEnemies = new List<Enemy>();
		if (minimapIcon != null) minimapIcon.SetActive(false);
		gameObject.tag = "Untagged";
		if (GameManager.Instance != null && GameManager.Instance.bossCurses > 0 && bossCurseFx != null)
			bossCurseFx.SetActive(true);
		if (opensPortal && portal != null)
		{
			bool completesRun = MapController.IsTierFinalStage() && MapController.currentStage?.stageTimeline?.boss is OpenBonkMapEnemyData;
			if (completesRun && portal.TryGetComponent<InteractablePortal>(out var exit)) exit.completesExternalRun = true;
			portal.SetActive(true);
			if (GameManager.Instance != null && GameManager.Instance.uiManager != null && GameManager.Instance.uiManager.objectiveArrow != null)
				GameManager.Instance.uiManager.objectiveArrow.SetTarget(portal.transform, Vector3.up * 2f, 8f, 60f);
		}
		A_BossStateRestored?.Invoke(opensPortal);
	}

	public void RestoreCurseVisualIfNeeded()
	{
		if (GameManager.Instance != null && GameManager.Instance.bossCurses > 0 && bossCurseFx != null)
			bossCurseFx.SetActive(true);
	}

	public void RestoreFightingBosses(List<IOSRunSaveBoss> savedStageBosses)
	{
		if (savedStageBosses == null || savedStageBosses.Count == 0 || EnemyManager.Instance == null) return;
		bossEnemies = new List<Enemy>(savedStageBosses.Count);
		EnemyManager.Instance.summonerController?.stageSummoner?.SetSlowmode(0.5f, 30f);
		foreach (var sb in savedStageBosses)
		{
			if (sb == null) continue;
			Vector3 pos = IOSRunSaveManager.ResolveSafeBossRestorePosition(new Vector3(sb.posX, sb.posY, sb.posZ), transform.position);
			Enemy boss = EnemyManager.Instance.SpawnBoss((Actors.Enemies.EEnemy)sb.eEnemy, -1, EEnemyFlag.StageBoss, pos);
			if (boss != null)
			{
				boss.RestoreSavedHealth(sb.hp, sb.maxHp);
				bossEnemies.Add(boss);
			}
		}
		if (bossEnemies.Count == 0)
		{
			bossEnemies = null;
			return;
		}
		if (minimapIcon != null) minimapIcon.SetActive(false);
		gameObject.tag = "Untagged";
		RestoreCurseVisualIfNeeded();
		A_BossSpawned?.Invoke();
	}

	private bool CanSpawnPortal()
	{
		return !MapController.IsLastStage() && MapController.index < MapController.runConfig.mapTierIndex;
	}

	public override bool Interact()
	{
		if (bossEnemies != null) return false;
		Vector3 direction = transform.position - GameManager.Instance.GetPlayer().transform.position;
		direction.y = 0f;
		var external = MapController.currentMap as OpenBonkExternalMapData;
		bool centered = external?.GetRooftops(MapController.currentStage) != null ||
			external?.arenaLandmarks.ContainsKey(MapController.currentStage) == true;
		Vector3 center = centered ? transform.position : transform.position + direction.normalized * 7f;
		bossEnemies = EnemyManager.Instance.summonerController.SpawnStageBoss(center);
		if (bossEnemies.Count == 0) { bossEnemies = null; return false; }
		minimapIcon.SetActive(false);
		gameObject.tag = "Untagged";
		A_BossSpawned?.Invoke();
		return true;
	}

	private void OnInteractable(BaseInteractable interactable, bool success)
	{
		if (success && interactable is InteractableShrineCursed && bossCurseFx != null)
			bossCurseFx.SetActive(true);
	}
	public override string GetInteractString() => LocalizationUtility.GetLocalizedString("Game_Interactables", "SPAWN_BOSS");
}
