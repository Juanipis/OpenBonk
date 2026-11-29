#if UNITY_IOS && !UNITY_EDITOR
using System.Collections.Generic;
using Assets.Scripts.Actors.Player;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Keeps iOS UI rendering at native Retina resolution while scaling 3D gameplay rendering
/// via Metal Dynamic Resolution (ScalableBufferManager), applies horizontal-only Safe Area
/// insets for the Dynamic Island, and improves in-game HUD/card/Stats/InteractText legibility.
/// </summary>
internal sealed class IOSUiReadability : MonoBehaviour
{
    private const string UiScalePrefKey = "openbonk_ios_ui_scale";
    private const float DefaultUiScale = 1.15f;

    private static IOSUiReadability instance;
    private static float user3DScale = 0.75f;
    private static float thermal3DScaleCap = 1.0f;
    private static float applied3DScale = -1f;

    private Rect lastSafeArea;
    private int lastScreenW;
    private int lastScreenH;
    private readonly List<RectTransform> safeAreaTargets = new List<RectTransform>();
    private readonly List<RectTransform> fullWidthOverrides = new List<RectTransform>();
    private readonly HashSet<int> boostedIds = new HashSet<int>();
    private GameObject graceIndicatorRoot;
    private RectTransform graceFillRect;
    private TextMeshProUGUI graceLabel;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("OpenBonkIOSUiReadability");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<IOSUiReadability>();
    }

    internal static float GetUiScale()
    {
        return Mathf.Clamp(PlayerPrefs.GetFloat(UiScalePrefKey, DefaultUiScale), 1.0f, 1.30f);
    }

    internal static void SetUiScale(float scale)
    {
        PlayerPrefs.SetFloat(UiScalePrefKey, Mathf.Clamp(scale, 1.0f, 1.30f));
        PlayerPrefs.Save();
        if (instance != null) instance.ApplyToActiveScene(true);
    }

    internal static void SetUser3DScale(float scale)
    {
        user3DScale = Mathf.Clamp(scale, 0.5f, 1.0f);
        ApplyDynamic3DScale(true);
    }

    internal static void SetThermal3DScaleCap(float cap)
    {
        thermal3DScaleCap = Mathf.Clamp(cap, 0.55f, 1.0f);
        ApplyDynamic3DScale(false);
    }

    internal static void ApplyDynamic3DScale(bool force)
    {
        float target = Mathf.Clamp(Mathf.Min(user3DScale, thermal3DScaleCap), 0.55f, 1.0f);
        if (!force && Mathf.Abs(target - applied3DScale) < 0.01f) return;
        applied3DScale = target;
        ScalableBufferManager.ResizeBuffers(target, target);
        Debug.Log($"OpenBonkIOS 3D dynamic scale={target:F2} (user={user3DScale:F2}, thermalCap={thermal3DScaleCap:F2}, screen={Screen.width}x{Screen.height})");
    }

    private void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        safeAreaTargets.Clear();
        fullWidthOverrides.Clear();
        boostedIds.Clear();
        graceIndicatorRoot = null;
        graceFillRect = null;
        graceLabel = null;
        lastSafeArea = Rect.zero;
        ApplyDynamic3DScale(true);
        ApplyToActiveScene(false);
    }

    private void Update()
    {
        if (Screen.safeArea != lastSafeArea || Screen.width != lastScreenW || Screen.height != lastScreenH)
        {
            ApplySafeArea();
        }
        UpdateGraceIndicator();
    }

    private void UpdateGraceIndicator()
    {
        var ph = MyPlayer.Instance?.inventory?.playerHealth;
        bool active = ph != null && !ph.IsDead() && ph.GraceTimeRemaining > 0.02f &&
                      GameManager.Instance != null && GameManager.Instance.IsPlaying() && !GameManager.Instance.isGameOver;
        if (!active)
        {
            if (graceIndicatorRoot != null && graceIndicatorRoot.activeSelf)
                graceIndicatorRoot.SetActive(false);
            return;
        }
        if (graceIndicatorRoot == null) CreateGraceIndicator();
        if (graceIndicatorRoot == null) return;
        if (!graceIndicatorRoot.activeSelf) graceIndicatorRoot.SetActive(true);
        if (graceFillRect != null)
            graceFillRect.anchorMax = new Vector2(ph.GraceFraction, 1f);
        if (graceLabel != null)
            graceLabel.text = IOSRunSaveManager.IsSpanishLocale()
                ? $"ESCUDO {ph.GraceTimeRemaining:0.0}s"
                : $"SHIELD {ph.GraceTimeRemaining:0.0}s";
    }

    private void CreateGraceIndicator()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid()) return;
        Transform hudParent = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "GameUI")
            {
                Transform inner = root.transform.Find("GameUI") ?? root.transform;
                hudParent = inner.Find("HUD") ?? inner;
                break;
            }
        }
        if (hudParent == null) return;

        graceIndicatorRoot = new GameObject("IOSGraceShieldIndicator", typeof(RectTransform), typeof(Image));
        graceIndicatorRoot.transform.SetParent(hudParent, false);
        var rt = (RectTransform)graceIndicatorRoot.transform;
        rt.anchorMin = new Vector2(0.5f, 1f);
        rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -92f);
        rt.sizeDelta = new Vector2(210f, 26f);
        var bg = graceIndicatorRoot.GetComponent<Image>();
        bg.color = new Color(0.05f, 0.10f, 0.16f, 0.78f);
        bg.raycastTarget = false;

        var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fillGo.transform.SetParent(graceIndicatorRoot.transform, false);
        graceFillRect = (RectTransform)fillGo.transform;
        graceFillRect.anchorMin = Vector2.zero;
        graceFillRect.anchorMax = Vector2.one;
        graceFillRect.offsetMin = new Vector2(3f, 3f);
        graceFillRect.offsetMax = new Vector2(-3f, -3f);
        var fillImg = fillGo.GetComponent<Image>();
        fillImg.color = new Color(0.24f, 0.84f, 1f, 0.88f);
        fillImg.raycastTarget = false;

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textGo.transform.SetParent(graceIndicatorRoot.transform, false);
        var textRt = (RectTransform)textGo.transform;
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;
        graceLabel = textGo.GetComponent<TextMeshProUGUI>();
        graceLabel.font = TMP_Settings.defaultFontAsset;
        graceLabel.fontSize = 18f;
        graceLabel.fontStyle = FontStyles.Bold;
        graceLabel.alignment = TextAlignmentOptions.Center;
        graceLabel.color = Color.white;
        graceLabel.raycastTarget = false;
    }

    private void ApplyToActiveScene(bool reapplying)
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid()) return;

        bool isGameplay = scene.name == "GeneratedMap" || scene.name == "FinalBossMap";
        float uiScale = GetUiScale();

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (isGameplay)
            {
                // Enable Metal dynamic resolution on main 3D scene cameras only (never UI/minimap RTs).
                foreach (Camera cam in root.GetComponentsInChildren<Camera>(true))
                {
                    if (cam != null && cam.targetTexture == null)
                        cam.allowDynamicResolution = true;
                }
            }

            if (isGameplay && root.name == "GameUI")
            {
                // GeneratedMap nests the actual gameplay canvas under GameUI/GameUI.
                Transform inner = root.transform.Find("GameUI") ?? root.transform;

                Transform hud = inner.Find("HUD");
                if (hud is RectTransform hudRt)
                {
                    RegisterSafeAreaTarget(hudRt);
                    // Keep the very top XP progress bar spanning full screen width edge-to-edge.
                    Transform xpBar = hud.Find("Top/XpBarOuter");
                    if (xpBar is RectTransform xpRt && !fullWidthOverrides.Contains(xpRt))
                        fullWidthOverrides.Add(xpRt);
                    BoostGameplayHud(hud, uiScale);
                }

                Transform encounters = inner.Find("EncounterWindows");
                if (encounters != null)
                {
                    // Do not inset EncounterWindows root so full-screen dimmed backdrops stay edge-to-edge;
                    // inset InventoryOverlay so left Inventory and right Stats clear the Dynamic Island cleanly.
                    Transform invOverlay = encounters.Find("InventoryOverlay");
                    if (invOverlay is RectTransform invRt) RegisterSafeAreaTarget(invRt);
                    if (invOverlay != null) BoostStatsAndInventoryTexts(invOverlay);

                    BoostPopupWindow(encounters.Find("LevelupScreen"), 1.08f, true);
                    BoostPopupWindow(encounters.Find("ChestOpeningWindow"), 1.10f, false);
                    BoostPopupWindow(encounters.Find("EncounterWindow"), 1.10f, false);
                    BoostPopupWindow(encounters.Find("ItemPickWindow"), 1.10f, false);
                    BoostPopupWindow(encounters.Find("MicrowaveWindow"), 1.08f, false);
                }

                Transform toi = inner.Find("TargetOfInterestUI");
                if (toi != null) BoostReadableTexts(toi, 28f, true, false);
            }
            else if (isGameplay && root.name == "InteractText")
            {
                BoostWorldInteractText(root.transform, 1.28f);
            }
            else if (!isGameplay && root.name == "UI")
            {
                Transform tabs = root.transform.Find("Tabs");
                if (tabs is RectTransform tabsRt) RegisterSafeAreaTarget(tabsRt);
            }
        }

        if (isGameplay)
        {
            foreach (Canvas canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (canvas != null && canvas.gameObject.name == "InteractText")
                    BoostWorldInteractText(canvas.transform, 1.28f);
            }
        }

        ApplySafeArea();
    }

    private void RegisterSafeAreaTarget(RectTransform rt)
    {
        if (rt != null && !safeAreaTargets.Contains(rt))
            safeAreaTargets.Add(rt);
    }

    private void ApplySafeArea()
    {
        lastSafeArea = Screen.safeArea;
        lastScreenW = Screen.width;
        lastScreenH = Screen.height;
        if (lastScreenW <= 0 || lastScreenH <= 0) return;

        // Horizontal-only safe area (protects Dynamic Island and curved landscape corners
        // without sacrificing vertical height for the hidden home indicator).
        float minX = Mathf.Clamp01(lastSafeArea.xMin / lastScreenW);
        float maxX = Mathf.Clamp01(lastSafeArea.xMax / lastScreenW);
        // Keep safe area subtle & symmetric on notched landscape devices (at most ~5.5% per side).
        float inset = Mathf.Clamp(Mathf.Max(minX, 1f - maxX), 0f, 0.055f);
        minX = inset;
        maxX = 1f - inset;

        for (int i = safeAreaTargets.Count - 1; i >= 0; i--)
        {
            RectTransform rt = safeAreaTargets[i];
            if (rt == null) { safeAreaTargets.RemoveAt(i); continue; }
            rt.anchorMin = new Vector2(minX, rt.anchorMin.y);
            rt.anchorMax = new Vector2(maxX, rt.anchorMax.y);
            rt.offsetMin = new Vector2(0f, rt.offsetMin.y);
            rt.offsetMax = new Vector2(0f, rt.offsetMax.y);
        }

        // Counter-extend full-width elements like the top XP bar so they remain edge-to-edge.
        float span = Mathf.Max(0.1f, maxX - minX);
        float bleedLeft = -minX / span;
        float bleedRight = 1f + (1f - maxX) / span;
        for (int i = fullWidthOverrides.Count - 1; i >= 0; i--)
        {
            RectTransform rt = fullWidthOverrides[i];
            if (rt == null) { fullWidthOverrides.RemoveAt(i); continue; }
            rt.anchorMin = new Vector2(bleedLeft, rt.anchorMin.y);
            rt.anchorMax = new Vector2(bleedRight, rt.anchorMax.y);
            rt.offsetMin = new Vector2(0f, rt.offsetMin.y);
            rt.offsetMax = new Vector2(0f, rt.offsetMax.y);
        }
    }

    private void BoostGameplayHud(Transform hud, float uiScale)
    {
        float factor = Mathf.Clamp(uiScale / DefaultUiScale, 0.87f, 1.15f);
        string[] scaledPanels = { "ScoreUi", "InputTip", "AlertUi", "T_Gold", "T_Silver", "T_Xp" };
        foreach (string childName in scaledPanels)
        {
            Transform child = hud.Find(childName);
            if (child == null) continue;
            BoostReadableTexts(child, 28f * factor, false, false);
        }

        Transform top = hud.Find("Top");
        if (top != null) BoostReadableTexts(top, 26f * factor, false, false);

        Transform itemsUi = hud.Find("ItemsUi");
        if (itemsUi != null) BoostReadableTexts(itemsUi, 24f * factor, false, false);
    }

    private void BoostPopupWindow(Transform panel, float scale, bool skipActionBadges)
    {
        if (panel == null) return;
        BoostReadableTexts(panel, 25f, false, skipActionBadges);
        int id = panel.GetInstanceID();
        if (boostedIds.Contains(id)) return;
        boostedIds.Add(id);

        for (int i = 0; i < panel.childCount; i++)
        {
            Transform child = panel.GetChild(i);
            if (child == null) continue;
            string n = child.name.ToLowerInvariant();
            if (n.Contains("bg") || n.Contains("background") || n.Contains("vignette") || n.Contains("overlay") || n.Contains("dim"))
                continue;
            if (child is RectTransform rt && (rt.anchorMax.y - rt.anchorMin.y) < 0.95f)
                rt.localScale *= scale;
        }
    }

    private void BoostStatsAndInventoryTexts(Transform invOverlay)
    {
        foreach (TMP_Text tmp in invOverlay.GetComponentsInChildren<TMP_Text>(true))
        {
            if (tmp == null) continue;
            int id = tmp.GetInstanceID();
            if (boostedIds.Contains(id)) continue;
            boostedIds.Add(id);
            if (tmp.enableAutoSizing)
            {
                tmp.fontSizeMin = Mathf.Min(tmp.fontSizeMax, Mathf.Max(tmp.fontSizeMin * 1.15f, 22f));
            }
            else if (tmp.fontSize > 0f && tmp.fontSize < 24f)
            {
                tmp.fontSize = Mathf.Min(24f, tmp.fontSize * 1.16f);
            }
        }
    }

    private void BoostWorldInteractText(Transform interactRoot, float multiplier)
    {
        if (interactRoot == null) return;
        int id = interactRoot.GetInstanceID();
        if (boostedIds.Contains(id)) return;
        boostedIds.Add(id);
        interactRoot.localScale *= multiplier;
        BoostReadableTexts(interactRoot, 28f, true, false);
    }

    private static bool IsActionBadgeText(TMP_Text tmp)
    {
        Transform cur = tmp.transform;
        for (int depth = 0; depth < 3 && cur != null; depth++, cur = cur.parent)
        {
            string n = cur.name.ToLowerInvariant();
            if (n.Contains("banish") || n.Contains("skip") || n.Contains("refresh") || n.Contains("reroll"))
                return true;
        }
        return false;
    }

    private void BoostReadableTexts(Transform root, float minReadableSize, bool addContrast, bool skipActionBadges)
    {
        foreach (TMP_Text tmp in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if (tmp == null) continue;
            if (skipActionBadges && IsActionBadgeText(tmp)) continue;
            int id = tmp.GetInstanceID();
            if (boostedIds.Contains(id)) continue;
            boostedIds.Add(id);

            if (tmp.enableAutoSizing)
            {
                float targetMin = Mathf.Min(tmp.fontSizeMax, Mathf.Max(tmp.fontSizeMin * 1.15f, minReadableSize));
                tmp.fontSizeMin = targetMin;
                if (tmp.fontSizeMax < minReadableSize + 6f) tmp.fontSizeMax *= 1.12f;
            }
            else if (tmp.fontSize > 0f && tmp.fontSize < minReadableSize)
            {
                tmp.fontSize = Mathf.Min(minReadableSize, tmp.fontSize * 1.18f);
            }
            // Note: never touch tmp.fontMaterial here — it clones a material per TMP, breaking batching.
        }
    }
}
#endif
