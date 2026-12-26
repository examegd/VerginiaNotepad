using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppInterop.Runtime;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Gameplay;
using Sons.Gui;
using Sons.Gui.Input;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace VirginiaNotepad;

public class VirginiaNotepadUi
{
    private const int MenuRoot = 0;
    private const int MenuGo = 1;
    private const int MenuGuard = 2;
    private const int RootGo = 1;
    private const int RootGuard = 2;
    private const int RootRest = 3;
    private const int GoFollow = 10;
    private const int GoStay = 11;
    private const int GoCampfire = 12;
    private const int GoShelter = 13;
    private const int GuardBase = 20;
    private const int GuardWide = 21;
    private const int GuardMe = 22;

    private const float PromptMaxDistance = 4.5f;
    private const float PromptMinDot = 0.45f;

    private class VirginiaTapEntry
    {
        public VailActor Actor;
        public ShoulderTapActor Tap;
        public LinkUiElement Link;
        public LinkUiElement ShoulderTapIcon;
        public ShoulderTapActor.ShoulderTapElement OrigBackpack;
        public ShoulderTapActor.ShoulderTapElement CustomNotepad;
        public Texture BackpackTex;
        public Texture BackpackOutline;
        public Material BackpackMat;
        public int SelectedSlot;
        public int AppliedSlot;
        public bool HasSwitchedOnce;
        public UnityAction KeepAliveAction;
    }
    private static readonly Dictionary<IntPtr, VirginiaTapEntry> _entries = new();
    private static readonly List<IntPtr> _staleEntryKeys = new();
    private static float _nextSearchAt;
    private static int _lastLoggedCount = -1;
    private static Texture _notepadTex;
    private static Texture _notepadOutline;
    private static Material _notepadMat;
    private static GameObject _arrowsCanvasGo;
    private static Canvas _arrowsCanvas;
    private static RectTransform _leftArrowRect;
    private static RectTransform _rightArrowRect;
    private static Text _leftArrowText;
    private static Text _rightArrowText;
    private static Shadow _leftArrowShadow;
    private static Shadow _rightArrowShadow;
    private static int _arrowsWarmupFrames;
    private static bool _arrowsVisible;

    private static readonly Color ArrowTextColor = new(1f, 1f, 1f, 0.95f);
    private static readonly Color ArrowShadowColor = new(0f, 0f, 0f, 0.85f);
    private static readonly Color HiddenColor = new(1f, 1f, 1f, 0f);

    private static Quaternion _virginiaLookRot;
    private static bool _hasVirginiaLookRot;

    private static VailActor _openTargetVirginia;
    private static bool _isVirginiaMode;
    private static bool _isRestoringKelvin;
    private static bool _isConfirmingAnim;
    private static float _safetyResetAt;
    private static Robby _robby;

    public static bool IsOpen => _isVirginiaMode;
    public static bool IsConfirming => _isConfirmingAnim;
    public static bool IsVirginiaMode => _isVirginiaMode;

    public static void Create()
    {
        CreateArrowsUi();
    }

    public static void ResetTapAttachment()
    {
        _entries.Clear();
        _staleEntryKeys.Clear();
        _lastLoggedCount = -1;
        _nextSearchAt = 0f;

        _notepadTex = null;
        _notepadOutline = null;
        _notepadMat = null;

        _openTargetVirginia = null;
        _robby = null;
        _isVirginiaMode = false;
        _isConfirmingAnim = false;
        _hasVirginiaLookRot = false;

        SetArrowsVisible(false);
    }

    private static void CreateArrowsUi()
    {
        try
        {
            if (_arrowsCanvasGo != null)
                return;

            _arrowsCanvasGo = new GameObject("VirginiaNotepadArrowsCanvas");
            UnityEngine.Object.DontDestroyOnLoad(_arrowsCanvasGo);

            _arrowsCanvas = _arrowsCanvasGo.AddComponent<Canvas>();
            _arrowsCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _arrowsCanvas.sortingOrder = 50;
            _arrowsCanvas.enabled = true;
            _arrowsWarmupFrames = 2;
            _arrowsVisible = false;

            var font = FindUsableFont();

            (_leftArrowRect, _leftArrowText, _leftArrowShadow) =
                CreateArrowLabel(_arrowsCanvasGo.transform, "LeftArrow", "◀ Q", font);
            (_rightArrowRect, _rightArrowText, _rightArrowShadow) =
                CreateArrowLabel(_arrowsCanvasGo.transform, "RightArrow", "R ▶", font);
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Error creating arrows UI: {ex.Message}");
        }
    }

    private static Font FindUsableFont()
    {
        Font font = null;
        try { font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); }
        catch { }

        if (font == null)
        {
            try { font = Resources.GetBuiltinResource<Font>("Arial.ttf"); }
            catch { }
        }

        if (font == null)
        {
            try
            {
                var fonts = Resources.FindObjectsOfTypeAll<Font>();
                if (fonts != null)
                {
                    for (int i = 0; i < fonts.Length; i++)
                    {
                        if (fonts[i] != null)
                        {
                            font = fonts[i];
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        return font;
    }

    private static (RectTransform rect, Text txt, Shadow shadow) CreateArrowLabel(
        Transform parent, string name, string text, Font font)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);

        var txt = go.AddComponent<Text>();
        txt.text = text;
        txt.color = HiddenColor;
        txt.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.02f), 16, 36);
        txt.fontStyle = FontStyle.Bold;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.raycastTarget = false;
        if (font != null)
            txt.font = font;

        var shadow = go.AddComponent<Shadow>();
        shadow.effectColor = HiddenColor;
        shadow.effectDistance = new Vector2(1.5f, -1.5f);

        var rect = go.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(96f, 40f);
        rect.position = new Vector3(-2000f, -2000f, 0f);
        return (rect, txt, shadow);
    }

    private static void SetArrowsVisible(bool visible)
    {
        if (_arrowsCanvas == null || _arrowsWarmupFrames > 0)
            return;

        if (_arrowsVisible == visible && _arrowsCanvas.enabled == visible)
            return;

        _arrowsVisible = visible;
        _arrowsCanvas.enabled = visible;

        if (_leftArrowText != null)
            _leftArrowText.color = visible ? ArrowTextColor : HiddenColor;
        if (_rightArrowText != null)
            _rightArrowText.color = visible ? ArrowTextColor : HiddenColor;
        if (_leftArrowShadow != null)
            _leftArrowShadow.effectColor = visible ? ArrowShadowColor : HiddenColor;
        if (_rightArrowShadow != null)
            _rightArrowShadow.effectColor = visible ? ArrowShadowColor : HiddenColor;
    }

    private static void ProcessArrowsWarmup()
    {
        if (_arrowsWarmupFrames <= 0)
            return;

        _arrowsWarmupFrames--;
        if (_arrowsWarmupFrames == 0 && _arrowsCanvas != null)
        {
            _arrowsVisible = false;
            _arrowsCanvas.enabled = false;
        }
    }

    public static void UpdateTapToggle(VailActor _, bool __)
    {
        if (Time.time >= _nextSearchAt)
        {
            _nextSearchAt = Time.time + 3.0f;
            ScanAllTapActors();
        }

        if ((_notepadTex == null || _entries.Count == 0) && Time.time >= _nextSearchAt)
        {
            _nextSearchAt = Time.time + 3.0f;
            ScanAllTapActors();
        }

        var cam = Camera.main;
        if (cam == null)
        {
            SetArrowsVisible(false);
            return;
        }
        VirginiaTapEntry bestEntry = null;
        float bestDot = PromptMinDot;

        _staleEntryKeys.Clear();

        foreach (var kv in _entries)
        {
            var e = kv.Value;
            if (e.Actor == null || e.Tap == null || e.Link == null)
            {
                _staleEntryKeys.Add(kv.Key);
                continue;
            }

            if (e.Actor._isDead || !e.Actor.gameObject.activeInHierarchy)
                continue;

            if (!VirginiaNotepad.DoesVirginiaTrustPlayer(e.Actor))
            {
                if (e.SelectedSlot != 0)
                    SetEntrySlot(e, 0);
                continue;
            }
            if (e.HasSwitchedOnce)
                EnsureEntrySlotApplied(e, force: false);

            if (!e.Link.gameObject.activeInHierarchy)
                continue;

            if (IsPlayerLookingAt(cam, e.Actor, out float dot) && dot > bestDot)
            {
                bestDot = dot;
                bestEntry = e;
            }
        }

        for (int i = 0; i < _staleEntryKeys.Count; i++)
            _entries.Remove(_staleEntryKeys[i]);

        if (bestEntry != null)
        {
            if (Input.GetKeyDown(KeyCode.Q) || Input.GetKeyDown(KeyCode.R))
            {
                SetEntrySlot(bestEntry, bestEntry.SelectedSlot == 0 ? 1 : 0);
            }

            UpdateArrowsPosition(cam, bestEntry.Link);
        }
        else
        {
            SetArrowsVisible(false);
        }
    }

    private static bool IsPlayerLookingAt(Camera cam, VailActor actor, out float dot)
    {
        dot = -1f;
        var toActor = actor.transform.position - cam.transform.position;
        float sqrDist = toActor.sqrMagnitude;
        if (sqrDist > PromptMaxDistance * PromptMaxDistance)
            return false;

        if (sqrDist < 0.001f)
        {
            dot = 1f;
            return true;
        }

        dot = Vector3.Dot(cam.transform.forward, toActor / Mathf.Sqrt(sqrDist));
        return dot >= PromptMinDot;
    }

    private static void SetEntrySlot(VirginiaTapEntry e, int slot)
    {
        e.HasSwitchedOnce = true;
        e.SelectedSlot = slot;
        EnsureEntrySlotApplied(e, force: true);
    }

    private static void EnsureEntrySlotApplied(VirginiaTapEntry e, bool force)
    {
        if (!e.HasSwitchedOnce && e.SelectedSlot == 0)
            return;

        if (e.Tap == null || e.Link == null
            || e.Tap._interactElements is null || e.Tap._interactElements.Count == 0
            || e.OrigBackpack is null || e.CustomNotepad is null)
            return;

        bool changed = false;
        var targetElem = e.SelectedSlot == 1 ? e.CustomNotepad : e.OrigBackpack;
        var targetTex = e.SelectedSlot == 1 ? _notepadTex : e.BackpackTex;
        var targetOutline = e.SelectedSlot == 1 ? _notepadOutline : e.BackpackOutline;
        var targetMat = e.SelectedSlot == 1 ? _notepadMat : e.BackpackMat;

        var currentElem = e.Tap._interactElements[0];
        if (force || e.AppliedSlot != e.SelectedSlot || currentElem == null || currentElem.Pointer != targetElem.Pointer)
        {
            e.Tap._interactElements[0] = targetElem;
            e.Tap._lastSelectedElement = targetElem;
            changed = true;
        }

        if (targetTex != null && e.Link._texture != targetTex)
        {
            e.Link._texture = targetTex;
            e.Link._outlineTexture = targetOutline;
            e.Link._material = targetMat;
            e.Link._dirty = true;
            changed = true;
        }

        e.AppliedSlot = e.SelectedSlot;

        if (changed && e.ShoulderTapIcon != null && e.ShoulderTapIcon != e.Link)
        {
            e.ShoulderTapIcon._dirty = true;
        }
    }

    private static void UpdateArrowsPosition(Camera cam, LinkUiElement link)
    {
        if (_arrowsCanvas == null || link == null || _leftArrowRect == null || _rightArrowRect == null)
            return;

        var sp = cam.WorldToScreenPoint(link.transform.position);
        bool onScreen = sp.z > 0.1f
            && sp.x >= 0f && sp.x <= Screen.width
            && sp.y >= 0f && sp.y <= Screen.height;

        SetArrowsVisible(onScreen);

        if (onScreen && _arrowsWarmupFrames <= 0)
        {
            float spreadX = Mathf.Clamp(Screen.height * 0.055f, 44f, 110f);
            float iconLiftY = Mathf.Clamp(Screen.height * 0.01f, 6f, 18f);
            _leftArrowRect.position = new Vector3(sp.x - spreadX, sp.y + iconLiftY, 0f);
            _rightArrowRect.position = new Vector3(sp.x + spreadX, sp.y + iconLiftY, 0f);
        }
    }

    private static void ScanAllTapActors()
    {
        try
        {
            var mgr = VailActorManager._instance;
            if (mgr == null || mgr._activeActors is null)
                return;

            for (int i = 0; i < mgr._activeActors.Count; i++)
            {
                var actor = mgr._activeActors[i];
                if (actor == null) continue;

                var t = actor.GetComponentInChildren<ShoulderTapActor>(true);
                if (t == null)
                    t = actor.GetComponentInParent<ShoulderTapActor>();
                if (t == null || t._vailActor == null || t._interactElements is null)
                    continue;

                var id = t._vailActor._id.ToString();

                if (id.Contains("Virginia"))
                {
                    var ptr = t._vailActor.Pointer;
                    if (_entries.TryGetValue(ptr, out var existing) && existing.Tap != null && existing.Link != null)
                        continue;

                    for (int j = 0; j < t._interactElements.Count; j++)
                    {
                        var elem = t._interactElements[j];
                        var l = elem?._uiElement;
                        if (l == null || l._texture == null)
                            continue;

                        var entry = new VirginiaTapEntry
                        {
                            Actor = t._vailActor,
                            Tap = t,
                            Link = l,
                            OrigBackpack = elem,
                            BackpackTex = l._texture,
                            BackpackOutline = l._outlineTexture,
                            BackpackMat = l._material,
                            SelectedSlot = 0,
                            AppliedSlot = 0,
                            HasSwitchedOnce = false
                        };

                        var allLinks = t.GetComponentsInChildren<LinkUiElement>(true);
                        if (allLinks != null)
                        {
                            for (int k = 0; k < allLinks.Length; k++)
                            {
                                if (allLinks[k] != null && allLinks[k].gameObject.name == "ShoulderTapIcon")
                                {
                                    entry.ShoulderTapIcon = allLinks[k];
                                    break;
                                }
                            }
                        }

                        var capturedPtr = ptr;
                        entry.CustomNotepad = new ShoulderTapActor.ShoulderTapElement();
                        entry.CustomNotepad._uiElement = l;
                        entry.CustomNotepad._pressedAction = new UnityEvent();
                        entry.KeepAliveAction = DelegateSupport.ConvertDelegate<UnityAction>(
                            new Action(() => OnVirginiaNotepadTapped(capturedPtr))
                        );
                        entry.CustomNotepad._pressedAction.AddListener(entry.KeepAliveAction);

                        _entries[ptr] = entry;
                        break;
                    }
                }
                else if (_notepadTex == null && id.Contains("Robby"))
                {
                    for (int j = 0; j < t._interactElements.Count; j++)
                    {
                        var l = t._interactElements[j]?._uiElement;
                        if (l == null || l._texture == null)
                            continue;

                        if (l.gameObject.name == "NotepadInteractElement" || l._texture.name.Contains("RobbyPadIcon"))
                        {
                            _notepadTex = l._texture;
                            _notepadOutline = l._outlineTexture;
                            _notepadMat = l._material;
                            break;
                        }
                    }
                }
            }

            if (_entries.Count != _lastLoggedCount && _notepadTex != null)
            {
                _lastLoggedCount = _entries.Count;
                RLog.Msg($"[VirginiaNotepad] Attached Virginias: {_entries.Count}");
            }
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Error finding tap icons: {ex.Message}");
        }
    }

    private static void OnVirginiaNotepadTapped(IntPtr virginiaPtr)
    {
        if (_entries.TryGetValue(virginiaPtr, out var entry))
        {
            try { entry.Tap?.EndInteract(0.5f); } catch { }
            Open(entry.Actor);
        }
        else
        {
            Open(null);
        }
    }

    public static void Tick()
    {
        ProcessArrowsWarmup();

        if (_isVirginiaMode && _robby != null)
        {
            _robby._forcePlayerFaceRobby = false;
            if (_hasVirginiaLookRot)
                _robby._targetPlayerRotation = _virginiaLookRot;
        }

        if (_isVirginiaMode && _isConfirmingAnim && Time.time >= _safetyResetAt)
        {
            ClearVirginiaMode(_robby);
        }
    }

    public static void Open() => Open(null);

    public static void Open(VailActor targetVirginia)
    {
        if (_isVirginiaMode)
            return;

        try
        {
            _robby = UnityEngine.Object.FindObjectOfType<Robby>();
            if (_robby == null)
                return;

            SetArrowsVisible(false);

            var virginia = targetVirginia != null ? targetVirginia : VirginiaNotepad.FindVirginia();
            _openTargetVirginia = virginia;
            VirginiaNotepad.SetTalkTarget(virginia);

            var savedRobbyPos = _robby.transform.position;

            _isVirginiaMode = true;
            _isConfirmingAnim = false;

            try
            {
                if (virginia != null)
                    _robby.transform.position = virginia.transform.position;

                _robby.LocalPlayerOpenTactipad();
            }
            finally
            {
                _robby.transform.position = savedRobbyPos;
            }

            _robby._forcePlayerFaceRobby = false;

            var cam = Camera.main;
            if (virginia != null && cam != null)
            {
                var dir = virginia.transform.position - cam.transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f)
                {
                    _virginiaLookRot = Quaternion.LookRotation(dir.normalized);
                    _hasVirginiaLookRot = true;
                    _robby._targetPlayerRotation = _virginiaLookRot;
                }
            }

            if (_robby._tactiPad != null)
            {
                ApplyVirginiaMenu(_robby._tactiPad);
            }
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Error opening notepad: {ex.Message}");
            _isVirginiaMode = false;
            _isConfirmingAnim = false;
            _openTargetVirginia = null;
            VirginiaNotepad.SetTalkTarget(null);
        }
    }

    public static void Close(bool gaveOrder = false)
    {
        if (!_isVirginiaMode || _isConfirmingAnim)
            return;

        try
        {
            if (_robby != null)
            {
                _robby.LocalPlayerPadClosed(!gaveOrder, false);
            }
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Error closing notepad: {ex.Message}");
            ClearVirginiaMode(_robby);
        }
    }

    public static void ApplyVirginiaMenu(RobbyWorldUi pad)
    {
        if (pad == null)
            return;

        pad.ClearMenu();
        pad.SetAndText("");

        pad.AddCarouselMenu(MenuRoot);
        pad.AddCarouselMenu(MenuGo);
        pad.AddCarouselMenu(MenuGuard);

        pad.AddMenuItem(MenuRoot, RootGo, Localization.RootGo, MenuGo);
        pad.AddMenuItem(MenuRoot, RootGuard, Localization.RootGuard, MenuGuard);
        pad.AddMenuItem(MenuRoot, RootRest, Localization.RootRest, -1);

        pad.AddMenuItem(MenuGo, GoFollow, Localization.GoFollow, -1);
        pad.AddMenuItem(MenuGo, GoStay, Localization.GoStay, -1);
        pad.AddMenuItem(MenuGo, GoCampfire, Localization.GoCampfire, -1);
        pad.AddMenuItem(MenuGo, GoShelter, Localization.GoShelter, -1);

        pad.AddMenuItem(MenuGuard, GuardBase, Localization.GuardBase, -1);
        pad.AddMenuItem(MenuGuard, GuardWide, Localization.GuardWide, -1);
        pad.AddMenuItem(MenuGuard, GuardMe, Localization.GuardMe, -1);

        pad.SetSelectedCarousel(MenuRoot);
        pad.UpdateVisuals();
    }

    internal static void CaptureSelectedOrder(Robby robby)
    {
        if (_isConfirmingAnim)
            return;

        try
        {
            _isConfirmingAnim = true;
            _safetyResetAt = Time.time + 5.0f;

            if (robby != null && robby._tactiPad != null)
            {
                var pad = robby._tactiPad;
                int root = pad.GetSelection(MenuRoot);
                int sub = root switch
                {
                    RootGo => pad.GetSelection(MenuGo),
                    RootGuard => pad.GetSelection(MenuGuard),
                    _ => -1
                };

                VirginiaOrder order = (root, sub) switch
                {
                    (RootGo, GoFollow) => VirginiaOrder.Follow,
                    (RootGo, GoStay) => VirginiaOrder.Stay,
                    (RootGo, GoCampfire) => VirginiaOrder.GoToCampfire,
                    (RootGo, GoShelter) => VirginiaOrder.GoToShelter,

                    (RootGuard, GuardBase) => VirginiaOrder.Guard,
                    (RootGuard, GuardWide) => VirginiaOrder.GuardWide,
                    (RootGuard, GuardMe) => VirginiaOrder.Bodyguard,

                    (RootRest, _) => VirginiaOrder.Free,
                    _ => VirginiaOrder.Free
                };

                VirginiaNotepad.SetOrder(order, _openTargetVirginia);
            }
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Error reading selection: {ex.Message}");
        }
    }

    internal static void RestoreKelvinMenu(Robby robby)
    {
        if (robby == null || _isRestoringKelvin)
            return;

        try
        {
            _isRestoringKelvin = true;
            robby.BuildTactipadUI();
        }
        catch { }
        finally
        {
            _isRestoringKelvin = false;
        }
    }

    internal static void ClearVirginiaMode(Robby robby)
    {
        if (!_isVirginiaMode)
            return;

        _isVirginiaMode = false;
        _isConfirmingAnim = false;
        _hasVirginiaLookRot = false;
        _openTargetVirginia = null;
        VirginiaNotepad.SetTalkTarget(null);
        RestoreKelvinMenu(robby);
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.BuildTactipadUI))]
public static class Patch_BuildTactipadUI
{
    [HarmonyPostfix]
    public static void Postfix(Robby __instance)
    {
        if (!VirginiaNotepadUi.IsVirginiaMode)
            return;
        if (__instance._tactiPad != null)
            VirginiaNotepadUi.ApplyVirginiaMenu(__instance._tactiPad);
    }
}

[HarmonyPatch(typeof(RobbyWorldUi), nameof(RobbyWorldUi.GetPlacement))]
public static class Patch_FixSubMenuPlacement
{
    [HarmonyPostfix]
    public static void Postfix(int menuId, ref int __result)
    {
        if (!VirginiaNotepadUi.IsVirginiaMode)
            return;
        if (menuId == 0) __result = 0;
        else if (menuId >= 1 && menuId <= 2) __result = 1;
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.LocalPlayerGiveOrdersFromTactipad))]
public static class Patch_GiveOrdersFromTactipad
{
    [HarmonyPrefix]
    public static bool Prefix(Robby __instance)
    {
        if (!VirginiaNotepadUi.IsVirginiaMode)
            return true;
        VirginiaNotepadUi.CaptureSelectedOrder(__instance);
        return true;
    }
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ClientSendOrders))]
public static class Patch_BlockKelvinClientSend
{
    [HarmonyPrefix]
    public static bool Prefix() => !VirginiaNotepadUi.IsVirginiaMode;
}

[HarmonyPatch(typeof(Robby), nameof(Robby.ServerGiveOrders))]
public static class Patch_BlockKelvinServerGive
{
    [HarmonyPrefix]
    public static bool Prefix() => !VirginiaNotepadUi.IsVirginiaMode;
}

[HarmonyPatch(typeof(Robby), nameof(Robby.RunOrder))]
public static class Patch_BlockKelvinRunOrder
{
    [HarmonyPrefix]
    public static bool Prefix() => !VirginiaNotepadUi.IsVirginiaMode;
}

[HarmonyPatch(typeof(Robby), nameof(Robby.LocalPlayerPadClosed))]
public static class Patch_LocalPlayerPadClosed
{
    [HarmonyPostfix]
    public static void Postfix(Robby __instance)
    {
        VirginiaNotepadUi.ClearVirginiaMode(__instance);
    }
}
