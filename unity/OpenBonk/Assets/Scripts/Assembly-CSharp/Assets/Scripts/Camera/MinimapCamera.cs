using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Actors.Player;
using UnityEngine;

namespace Assets.Scripts.Camera
{
	public class MinimapCamera : MonoBehaviour
	{
		public Transform playerIcon;

		public Transform arrowPrefab;

		public GameObject enemyIconPrefab;

		public bool staticOrientation = true;

		private Vector3 staticRotation = new Vector3(90f, 0f, 0f);

		public UnityEngine.Camera minimapCamera;

		private bool bossSpotted;

		private Transform bossSpawner;

		public static Action<float> A_RotationUpdated;

		private Quaternion lastRotation;

		private Color bossColor = new Color(1f, 0f, 0f, 1f);

		private Color portalColor = new Color(0f, 162f / 255f, 1f, 1f);

		private Dictionary<Transform, MinimapArrow> arrowDict = new Dictionary<Transform, MinimapArrow>();

		private Dictionary<Enemy, GameObject> enemyIconDictionary = new Dictionary<Enemy, GameObject>();

		private readonly List<Transform> deadArrowKeys = new List<Transform>();

		private float nextBossFindTime;

		private int bossFindAttempts;

		private float baseArrowScale = 25f;

		private bool pendingRestoreBossSpotted;

#if UNITY_IOS && !UNITY_EDITOR
		private const float MinimapRenderInterval = 0.05f; // 20 Hz on iOS
		private float minimapRenderAccum = 1f;
		private float lastRenderedOrtho = -1f;
#endif

		public bool IsBossSpotted => bossSpotted;

		public void RestoreBossSpotted()
		{
			if (bossSpotted) return;
			if (bossSpawner != null)
			{
				AddArrow(bossSpawner, bossColor);
				bossSpotted = true;
				pendingRestoreBossSpotted = false;
			}
			else
			{
				pendingRestoreBossSpotted = true;
			}
		}

		private void Start()
		{
			if (arrowPrefab != null && arrowPrefab.localScale.x > 0.01f) baseArrowScale = arrowPrefab.localScale.x;
			OpenBonkMinimapPolicy.Apply(minimapCamera);
			TryFindBossSpawner();
			nextBossFindTime = Time.time + 1f;
			InteractableBossSpawner.A_BossSpawned += OnBossSpawnerInteract;
			InteractableBossSpawner.A_BossDefeated += OnBossSpawnerCompleted;
			InteractableBossSpawner.A_BossStateRestored += OnBossSpawnerCompleted;
			Enemy.A_TargetOfInterestSpawn += OnEnemySpawn;
			Enemy.A_EnemyReleasedFromPool += OnEnemyDied;
#if UNITY_IOS && !UNITY_EDITOR
			if (minimapCamera != null)
			{
				minimapCamera.enabled = false;
				minimapRenderAccum = MinimapRenderInterval;
			}
#endif
		}

		private void OnDestroy()
		{
			InteractableBossSpawner.A_BossSpawned -= OnBossSpawnerInteract;
			InteractableBossSpawner.A_BossDefeated -= OnBossSpawnerCompleted;
			InteractableBossSpawner.A_BossStateRestored -= OnBossSpawnerCompleted;
			Enemy.A_TargetOfInterestSpawn -= OnEnemySpawn;
			Enemy.A_EnemyReleasedFromPool -= OnEnemyDied;
		}

		private void OnEnemySpawn(Enemy enemy)
		{
			AddArrow(enemy.transform, bossColor);
		}

		private void OnEnemyDied(Enemy enemy)
		{
			if (arrowDict.ContainsKey(enemy.transform)) RemoveArrow(enemy.transform);
			if (enemyIconDictionary.ContainsKey(enemy)) RemoveEnemyMinimapIcon(enemy);
		}

		private void TryFindBossSpawner()
		{
			if (bossSpawner != null) return;
			Component found = FindAnyObjectByType<InteractableBossSpawner>();
			if (found == null) found = FindAnyObjectByType<InteractableBossSpawnerFinal>();
			if (found == null) found = FindAnyObjectByType<InteractableCrypt>();
			if (found != null)
			{
				bossSpawner = found.transform;
				if (pendingRestoreBossSpotted && !bossSpotted)
				{
					AddArrow(bossSpawner, bossColor);
					bossSpotted = true;
					pendingRestoreBossSpotted = false;
				}
			}
		}

#if UNITY_IOS && !UNITY_EDITOR
		private void OnApplicationFocus(bool hasFocus)
		{
			if (hasFocus) minimapRenderAccum = MinimapRenderInterval;
		}

		private void LateUpdate()
		{
			if (minimapCamera == null || !minimapCamera.gameObject.activeInHierarchy) return;
			if (MyPlayer.Instance?.inventory?.playerHealth != null && MyPlayer.Instance.inventory.playerHealth.IsDead()) return;
			minimapRenderAccum += Time.unscaledDeltaTime;
			bool orthoChanged = Mathf.Abs(minimapCamera.orthographicSize - lastRenderedOrtho) > 0.01f;
			if (minimapRenderAccum >= MinimapRenderInterval || orthoChanged)
			{
				minimapRenderAccum = 0f;
				lastRenderedOrtho = minimapCamera.orthographicSize;
				minimapCamera.Render();
			}
		}
#endif

		private void Update()
		{
			if (MyPlayer.Instance != null && minimapCamera != null)
			{
				MyPlayer player = MyPlayer.Instance;
				if (player.inventory != null && player.inventory.playerHealth != null && player.inventory.playerHealth.IsDead())
				{
					if (GameManager.Instance?.IsRetryPending != true && transform.parent != null) transform.parent = null;
					return;
				}
				if (player.playerInput != null && playerIcon != null)
				{
					playerIcon.rotation = Quaternion.Euler(90f, player.playerInput.cameraRotation.y, 0f);
					if (SaveManager.Instance != null && SaveManager.Instance.config != null && SaveManager.Instance.config.cfGameSettings != null && SaveManager.Instance.config.cfGameSettings.minimap_rotation != 0)
						DynamicOrientation();
					else StaticOrientation();
				}
				TrySpotBossSpawner();
				UpdateArrows();
				UpdateEnemyMinimapIcons();
				lastRotation = transform.rotation;
			}
		}

		private void StaticOrientation()
		{
			transform.rotation = Quaternion.Euler(staticRotation);
			A_RotationUpdated?.Invoke(staticRotation.y);
		}

		private void DynamicOrientation()
		{
			transform.rotation = Quaternion.Euler(90f, MyPlayer.Instance.playerInput.cameraRotation.y, 0f);
			A_RotationUpdated?.Invoke(MyPlayer.Instance.playerMovement.orientation.eulerAngles.y);
		}

		private void UpdateArrows()
		{
			if (arrowDict.Count == 0 || MyPlayer.Instance == null || minimapCamera == null) return;
			Vector3 playerPosition = MyPlayer.Instance.transform.position;
			playerPosition.y = 0f;
			float ortho = minimapCamera.orthographicSize;
			float threshold = ortho * 0.95f;
			float arrowScale = baseArrowScale * Mathf.Max(1f, ortho / 110f);
			deadArrowKeys.Clear();

			foreach (var pair in arrowDict)
			{
				MinimapArrow arrow = pair.Value;
				if (arrow == null || arrow.target == null)
				{
					deadArrowKeys.Add(pair.Key);
					continue;
				}
				Vector3 targetPosition = arrow.target.position;
				targetPosition.y = 0f;
				float distance = Vector3.Distance(playerPosition, targetPosition);
				if (distance < threshold)
				{
					if (arrow.gameObject.activeSelf) arrow.gameObject.SetActive(false);
					continue;
				}
				if (!arrow.gameObject.activeSelf) arrow.gameObject.SetActive(true);
				Vector3 direction = arrow.target.position - transform.position;
				direction.y = 0f;
				if (direction.sqrMagnitude < 0.0001f) continue;
				// Quad mesh lies in local XY facing -Z; LookRotation(down, direction) lays it flat in XZ
				// facing up toward the top-down minimap camera with its +Y chevron pointing at the target.
				arrow.transform.rotation = Quaternion.LookRotation(Vector3.down, direction);
				arrow.transform.position = transform.position + direction.normalized * (ortho * 0.8f) + Vector3.down * 20f;
				arrow.transform.localScale = Vector3.one * arrowScale;
			}

			for (int i = 0; i < deadArrowKeys.Count; i++) RemoveArrow(deadArrowKeys[i]);
		}

		private void UpdateEnemyMinimapIcons()
		{
			foreach (var pair in enemyIconDictionary)
				if (pair.Key != null && pair.Value != null) pair.Value.transform.position = pair.Key.renderer.transform.position;
		}

		private void TrySpotBossSpawner()
		{
			if (bossSpawner == null)
			{
				if (bossFindAttempts < 20 && Time.time >= nextBossFindTime)
				{
					bossFindAttempts++;
					nextBossFindTime = Time.time + 1f;
					TryFindBossSpawner();
				}
				if (bossSpawner == null) return;
			}
			if (bossSpotted) return;
			Vector3 playerPosition = MyPlayer.Instance.transform.position;
			Vector3 bossPosition = bossSpawner.position;
			playerPosition.y = bossPosition.y = 0f;
			if (Vector3.Distance(playerPosition, bossPosition) < minimapCamera.orthographicSize)
			{
				AddArrow(bossSpawner, bossColor);
				bossSpotted = true;
			}
		}

		public void AddArrow(Transform target, Color color)
		{
			if (arrowDict.TryGetValue(target, out var existing))
			{
				existing.Set(target, color);
				return;
			}
			MinimapArrow arrow = Instantiate(arrowPrefab).GetComponent<MinimapArrow>();
			arrow.Set(target, color);
			arrow.transform.SetParent(null);
			arrow.gameObject.SetActive(true);
			arrowDict.Add(target, arrow);
		}

		public void RemoveArrow(Transform transform)
		{
			if (!arrowDict.TryGetValue(transform, out MinimapArrow arrow)) return;
			if (arrow != null) Destroy(arrow.gameObject);
			arrowDict.Remove(transform);
		}

		public void AddEnemyMinimapIcon(Enemy enemy, Material iconMaterial, float sizeMultiplier)
		{
			GameObject icon = Instantiate(enemyIconPrefab);
			icon.GetComponent<MeshRenderer>().sharedMaterial = iconMaterial;
			icon.transform.SetParent(null);
			icon.SetActive(true);
			icon.transform.localScale *= sizeMultiplier;
			enemyIconDictionary.Add(enemy, icon);
		}

		public void RemoveEnemyMinimapIcon(Enemy enemy)
		{
			if (!enemyIconDictionary.TryGetValue(enemy, out GameObject icon)) return;
			Destroy(icon);
			enemyIconDictionary.Remove(enemy);
		}

		private void OnBossSpawnerInteract()
		{
			bossSpotted = true;
			if (bossSpawner != null) RemoveArrow(bossSpawner);
		}

		private void OnBossSpawnerCompleted(bool openedPortal)
		{
			if (bossSpawner == null || !openedPortal) return;
			Transform portalTarget = bossSpawner;
			if (bossSpawner.TryGetComponent<InteractableBossSpawner>(out var spawner) && spawner.portal != null)
				portalTarget = spawner.portal.transform;
			AddArrow(portalTarget, portalColor);
		}
	}
}
