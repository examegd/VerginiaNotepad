using System;
using System.Collections.Generic;
using System.Reflection;
using RedLoader;
using Sons.Ai.Vail;
using Sons.Ai.Vail.StimuliTypes;
using Sons.StatSystem;
using SonsSdk;
using UnityEngine;
using HarmonyLib;

namespace VirginiaNotepad;

public enum VirginiaOrder
{
    Free,
    Follow,
    Stay,
    Guard,
    GuardWide,
    Bodyguard,
    GoToCampfire,
    GoToShelter
}

public class VirginiaNotepad : SonsMod
{
    private class VirginiaState
    {
        public VailActor Actor;
        public VirginiaOrder Order = VirginiaOrder.Free;
        public Vector3 AnchorPos;
        public Vector3 PatrolTarget;
        public bool HasPatrolTarget;
        public float PatrolPauseUntil;
        public float NextTickTime;
        public float GuardRadius = 18f;

        public bool TrustsPlayer = true;
        public float NextTrustCheckAt;

        public bool PendingEmote;
        public float PendingEmoteAt;
        public VirginiaEmoteStimuli.EmoteType PendingEmoteType;
        public bool EmoteResetPending;
        public float EmoteResetAt;
    }

    public static VirginiaOrder CurrentOrder { get; private set; } = VirginiaOrder.Free;

    private static readonly Dictionary<IntPtr, VirginiaState> _states = new();
    private static readonly List<IntPtr> _staleKeys = new();
    
    private static VailActor _cachedVirginia;
    private static VailActor _talkVirginia;
    private static float _nextVirginiaSearchAt;
    private static bool _interruptMethodsInit;
    private static MethodInfo _mInterruptCurrentAction;
    private static object _interruptReasonValue;
    private static MethodInfo _mCancelFindPath;
    private static MethodInfo _mSetShouldChangeState;
    private static bool _interruptTakesBool;
    private static MethodInfo _mEndCurrentAction;
    private static MethodInfo _mClearActiveAction;

    private static MethodInfo _mResetWaypointProgress;
    private static MethodInfo _mClearImmediateStimuli;

    private const float EnemyEngageDistance = 4.5f;
    private static bool _hasTalkFreezePos;
    private static Vector3 _talkFreezePos;

    public VirginiaNotepad()
    {
        HarmonyPatchAll = true;
    }

    protected override void OnInitializeMod()
    {
        Config.Init();
    }
    public static bool IsVirginiaOnOrder(VailActor actor)
    {
        if (actor == null) return false;
        return _states.TryGetValue(actor.Pointer, out var s) && s.Order != VirginiaOrder.Free;
    }

    protected override void OnSdkInitialized()
    {
        VirginiaNotepadUi.Create();
        SdkEvents.OnInWorldUpdate.Subscribe(OnWorldUpdate);
        RLog.Msg("[VirginiaNotepad] v1.0.0 ready.");
    }

    protected override void OnGameStart()
    {
        CurrentOrder = VirginiaOrder.Free;
        _states.Clear();
        _staleKeys.Clear();
        _cachedVirginia = null;
        _talkVirginia = null;
        _nextVirginiaSearchAt = 0f;
        _hasTalkFreezePos = false;
        VirginiaNotepadUi.ResetTapAttachment();
    }

    public static void SetTalkTarget(VailActor virginia)
    {
        _talkVirginia = virginia;
        _hasTalkFreezePos = false;
    }

    public static bool DoesVirginiaTrustPlayer(VailActor virginia)
    {
        if (virginia == null)
            return false;

        var s = GetOrCreateState(virginia);
        if (Time.time >= s.NextTrustCheckAt)
        {
            s.NextTrustCheckAt = Time.time + 3.0f;
            if (TryGetStat(virginia, "Sentiment", out float sentiment))
            {
                s.TrustsPlayer = sentiment >= WorldSimActor.LikesPlayerThreshold2;
            }
        }
        return s.TrustsPlayer;
    }

    private static VirginiaState GetOrCreateState(VailActor virginia)
    {
        var key = virginia.Pointer;
        if (!_states.TryGetValue(key, out var state))
        {
            state = new VirginiaState { Actor = virginia };
            _states[key] = state;
        }
        else
        {
            state.Actor = virginia;
        }
        return state;
    }

    private static void InitInterruptMethods()
{
    if (_interruptMethodsInit)
        return;
    _interruptMethodsInit = true;

    var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    var t = typeof(VailActor);

    _mCancelFindPath = t.GetMethod("CancelFindPath", flags, null, Type.EmptyTypes, null);
    _mSetShouldChangeState = t.GetMethod("SetShouldChangeState", flags, null, Type.EmptyTypes, null);

    var methods = t.GetMethods(flags);
    for (int i = 0; i < methods.Length; i++)
    {
        var m = methods[i];
        if (m.Name != "InterruptCurrentAction") continue;
        var pars = m.GetParameters();
        if (pars.Length != 1) continue;

        _mInterruptCurrentAction = m;
        var reasonType = pars[0].ParameterType;

        if (reasonType.IsEnum)
        {
            var names = Enum.GetNames(reasonType);
            var values = Enum.GetValues(reasonType);
            string pickedName = null;
for (int k = 0; k < names.Length; k++)
{
    if (names[k] == "Priority")
    {
        _interruptReasonValue = values.GetValue(k);
        pickedName = names[k];
        break;
    }
}

if (_interruptReasonValue == null && values.Length > 0)
{
    _interruptReasonValue = values.GetValue(0);
    pickedName = names[0];
}
            string[] preferred =
            {
                "Force", "Order", "Command", "Player", "Manual",
                "Cancel", "Stop", "Override", "HighPriority", "State", "New", "Other"
            };

            for (int p = 0; p < preferred.Length && _interruptReasonValue == null; p++)
            {
                for (int k = 0; k < names.Length; k++)
                {
                    if (names[k].IndexOf(preferred[p], StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _interruptReasonValue = values.GetValue(k);
                        pickedName = names[k];
                        break;
                    }
                }
            }

            if (_interruptReasonValue == null && values.Length > 0)
            {
                int idx = 0;
                for (int k = 0; k < names.Length; k++)
                {
                    if (!names[k].Equals("None", StringComparison.OrdinalIgnoreCase))
                    {
                        idx = k;
                        break;
                    }
                }
                _interruptReasonValue = values.GetValue(idx);
                pickedName = names[idx];
            }

            RLog.Msg($"[VirginiaNotepad] InterruptReason values: {string.Join(", ", names)} -> picked: {pickedName}");
        }
        break;
    }
}

private static void ForceInterruptAction(VailActor virginia)
{
    if (virginia == null)
        return;

    InitInterruptMethods();
    if (_mInterruptCurrentAction != null && _interruptReasonValue != null)
    {
        try { _mInterruptCurrentAction.Invoke(virginia, new[] { _interruptReasonValue }); }
        catch (Exception ex) { RLog.Msg($"[VirginiaNotepad] InterruptCurrentAction error: {ex.Message}"); }
    }

    try { _mCancelFindPath?.Invoke(virginia, null); } catch { }
    try { _mSetShouldChangeState?.Invoke(virginia, null); } catch { }
    TryClearPath(virginia);
}

    private static void OnWorldUpdate()
    {
        VirginiaNotepadUi.Tick();
        TickPendingEmotes();
        if (VirginiaNotepadUi.IsOpen && !VirginiaNotepadUi.IsConfirming)
        {
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                VirginiaNotepadUi.Close(gaveOrder: false);
                return;
            }

            var talkV = _talkVirginia != null ? _talkVirginia : FindVirginia();
            var talkCam = Camera.main;
            if (talkV != null)
            {
                if (!_hasTalkFreezePos)
                {
                    _hasTalkFreezePos = true;
                    _talkFreezePos = talkV.transform.position;
                    TryClearPath(talkV);
                }

                var pos = talkV.transform.position;
                pos.x = _talkFreezePos.x;
                pos.z = _talkFreezePos.z;
                talkV.transform.position = pos;

                if (talkCam != null)
                {
                    var lookDir = talkCam.transform.position - pos;
                    lookDir.y = 0f;
                    if (lookDir.sqrMagnitude > 0.01f)
                    {
                        var targetRot = Quaternion.LookRotation(lookDir.normalized);
                        talkV.transform.rotation = Quaternion.Slerp(talkV.transform.rotation, targetRot, Time.deltaTime * 8f);
                    }
                }
            }
            return;
        }
        _hasTalkFreezePos = false;
        VirginiaNotepadUi.UpdateTapToggle(null, true);
        TickAllStates();
    }

    private static void TickPendingEmotes()
    {
        if (_states.Count == 0)
            return;

        foreach (var kv in _states)
        {
            var s = kv.Value;
            if (!s.PendingEmote || Time.time < s.PendingEmoteAt)
                continue;

            s.PendingEmote = false;
            if (s.Actor != null && s.Actor.gameObject.activeInHierarchy && !s.Actor._isDead)
                SpawnEmote(s.Actor, s.PendingEmoteType);
        }
    }

    private static void TickAllStates()
    {
        if (_states.Count == 0)
            return;

        _staleKeys.Clear();

        foreach (var kv in _states)
        {
            var s = kv.Value;
            if (s.Actor == null || s.Actor._isDead)
            {
                _staleKeys.Add(kv.Key);
                continue;
            }

            if (s.Order == VirginiaOrder.Free || !s.Actor.gameObject.activeInHierarchy)
                continue;

            if (Time.time < s.NextTickTime)
                continue;

            s.NextTickTime = Time.time + 0.5f;

            switch (s.Order)
            {
                case VirginiaOrder.Follow:
                    TickFollow(s);
                    break;

                case VirginiaOrder.Stay:
                case VirginiaOrder.GoToCampfire:
                case VirginiaOrder.GoToShelter:
                    TickStay(s);
                    break;

                case VirginiaOrder.Guard:
                case VirginiaOrder.GuardWide:
                    TickGuard(s);
                    break;

                case VirginiaOrder.Bodyguard:
                    TickBodyguard(s);
                    break;
            }
        }

        for (int i = 0; i < _staleKeys.Count; i++)
            _states.Remove(_staleKeys[i]);
    }

private static void TickFollow(VirginiaState s)
{
    var cam = Camera.main;
    if (cam == null) return;

    var v = s.Actor;
    float dist = Vector3.Distance(v.transform.position, cam.transform.position);
    if (dist <= 2.4f) return;

    var target = cam.transform.position - cam.transform.forward * 1.8f;
    target.y = cam.transform.position.y - 1.5f;

    bool needsRepath = !v._hasPath
        || v._pathNodes is null
        || v._pathNodes.Count == 0
        || Vector3.Distance(v._activePathTargetPos, target) > 2.0f;

    if (needsRepath)
    {
        MoveVirginiaTo(v, target);
    }
}

    private static void TickStay(VirginiaState s)
{
    var v = s.Actor;
    float dist = Vector3.Distance(v.transform.position, s.AnchorPos);
    if (dist > 1.8f)
    {
        MoveVirginiaTo(v, s.AnchorPos);
    }
    else if (v._hasPath)
    {
        TryClearPath(v);
    }
}

private static void TickGuard(VirginiaState s)
{
    var v = s.Actor;
    var enemy = FindClosestEnemyInRadius(v, s.AnchorPos, s.GuardRadius + 4f);
    if (enemy != null)
    {   try { v.SetIsScared(false); v.SetIsAngry(true); } catch { }
        TrySetStatNormalized(v, "Fear", 0f);
        TrySetStatNormalized(v, "Anger", 1f);
        s.HasPatrolTarget = false;
        var enemyPos = enemy.transform.position;
        float distToEnemy = Vector3.Distance(v.transform.position, enemyPos);
        if (distToEnemy > EnemyEngageDistance)
        {
            var dir = (v.transform.position - enemyPos).normalized;
            var engagePos = enemyPos + dir * (EnemyEngageDistance - 0.5f);
            engagePos.y = enemyPos.y;
            if (!v._hasPath || Vector3.Distance(v._activePathTargetPos, engagePos) > 2.0f)

                MoveVirginiaTo(v, engagePos);
        }
        return;
    }
    try { v.SetIsScared(false); v.SetIsAngry(false); } catch { }
    TrySetStatNormalized(v, "Fear", 0f);

    float distFromBase = Vector3.Distance(v.transform.position, s.AnchorPos);
    if (distFromBase > s.GuardRadius + 2f)
    {
        s.HasPatrolTarget = false;
        MoveVirginiaTo(v, s.AnchorPos);
        return;
    }

    if (Time.time < s.PatrolPauseUntil)
        return;

    if (!s.HasPatrolTarget)
    {
        var angle = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
        var radius = UnityEngine.Random.Range(4f, s.GuardRadius * 0.7f);
        s.PatrolTarget = s.AnchorPos + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        s.PatrolTarget.y = v.transform.position.y;
        s.HasPatrolTarget = true;

        MoveVirginiaTo(v, s.PatrolTarget);
        return;
    }

    float distToPatrol = Vector3.Distance(v.transform.position, s.PatrolTarget);
    if (distToPatrol <= 2.4f)
    {
        s.HasPatrolTarget = false;
        s.PatrolPauseUntil = Time.time + UnityEngine.Random.Range(4.5f, 7.5f);
        TryClearPath(v);
    }
    else if (!v._hasPath || v._pathNodes is null || v._pathNodes.Count == 0)
    {
        MoveVirginiaTo(v, s.PatrolTarget);
    }
}

private static void TickBodyguard(VirginiaState s)
{
    var cam = Camera.main;
    if (cam == null) return;

    var v = s.Actor;
    var enemy = FindClosestEnemyInRadius(v, cam.transform.position, 16f);
    if (enemy != null)
    {   
        try { v.SetIsScared(false); v.SetIsAngry(true); } catch { }
        TrySetStatNormalized(v, "Fear", 0f);
        TrySetStatNormalized(v, "Anger", 1f);
        var enemyPos = enemy.transform.position;
        float d = Vector3.Distance(v.transform.position, enemyPos);
        if (d > EnemyEngageDistance)
        {
            var dir = (v.transform.position - enemyPos).normalized;
            var engagePos = enemyPos + dir * (EnemyEngageDistance - 0.5f);
            engagePos.y = enemyPos.y;
            MoveVirginiaTo(v, engagePos);
        }
        return;
    }
    try { v.SetIsScared(false); v.SetIsAngry(false); } catch { }
    TrySetStatNormalized(v, "Fear", 0f);
    TickFollow(s);
}

    public static void SetOrder(VirginiaOrder order, VailActor target = null)
    {
        var virginia = target != null ? target : (_talkVirginia != null ? _talkVirginia : FindVirginia());
        CurrentOrder = order;

        if (virginia == null)
            return;

        var s = GetOrCreateState(virginia);
        s.NextTickTime = 0f;
        s.HasPatrolTarget = false;
        s.PatrolPauseUntil = 0f;
        s.PendingEmote = true;
        s.PendingEmoteAt = Time.time + 0.1f;
        s.Order = order;
        if (order != VirginiaOrder.Free && virginia._activeThought != null)
        {
            InitInterruptMethods();
            if (_mInterruptCurrentAction != null && _interruptReasonValue != null)
            {
                try { _mInterruptCurrentAction.Invoke(virginia, new[] { _interruptReasonValue }); } catch { }
            }
        }
        var vAnim = virginia.GetComponentInChildren<Animator>();
        if (vAnim != null)
        {
            vAnim.SetBool("DanceToMusic", false);
            vAnim.SetBool("FirstDance", false);
            vAnim.SetBool("DanceTree", false);
        }
        TryClearPath(virginia);

        switch (order)
        {
            case VirginiaOrder.Follow:
            case VirginiaOrder.Bodyguard:
                break;
            case VirginiaOrder.Stay:
                s.AnchorPos = virginia.transform.position;
                break;

            case VirginiaOrder.Guard:
                if (TryFindPlayerBase(virginia.transform.position, out var baseCenter, out var baseRadius))
                {
                    s.AnchorPos = baseCenter;
                    s.GuardRadius = baseRadius;
                }
                else
                {
                    s.AnchorPos = virginia.transform.position;
                    s.GuardRadius = 18f;
                }
                MoveVirginiaTo(virginia, s.AnchorPos);
                RLog.Msg($"[VirginiaNotepad] Guarding base at ({s.AnchorPos.x:F1}, {s.AnchorPos.z:F1}), radius={s.GuardRadius:F1}m");
                break;

            case VirginiaOrder.GuardWide:
                s.GuardRadius = 35f;
                s.AnchorPos = virginia.transform.position;
                break;

                       case VirginiaOrder.GoToCampfire:
                if (TryFindCampfire(virginia.transform.position, out var firePos))
                {
                    s.AnchorPos = firePos;
                    MoveVirginiaTo(virginia, s.AnchorPos);
                }
                else
                {
                    s.Order = VirginiaOrder.Free;
                    CurrentOrder = VirginiaOrder.Free;
                    return;
                }
                break;

            case VirginiaOrder.GoToShelter:
                if (TryFindShelter(virginia.transform.position, out var bedPos))
                {
                    s.AnchorPos = bedPos;
                    MoveVirginiaTo(virginia, s.AnchorPos);
                }
                else
                {
                    s.Order = VirginiaOrder.Free;
                    CurrentOrder = VirginiaOrder.Free;
                    return;
                }
                break;

            case VirginiaOrder.Free:
                try { virginia.SetIsScared(false); virginia.SetIsAngry(false); } catch { }
                break;
        }

        s.PendingEmoteType = order switch
        {
            VirginiaOrder.Stay or VirginiaOrder.GoToCampfire or VirginiaOrder.GoToShelter
                => VirginiaEmoteStimuli.EmoteType.Nod,
            VirginiaOrder.Free
                => VirginiaEmoteStimuli.EmoteType.Happy,
            _ => VirginiaEmoteStimuli.EmoteType.ThumbsUp
        };
        s.PendingEmote = true;
        s.PendingEmoteAt = Time.time + 0.2f;
        RLog.Msg($"[VirginiaNotepad] Order set: {order}");
    }

    private static void SpawnEmote(VailActor virginia, VirginiaEmoteStimuli.EmoteType emote)
    {
        try
        {
            VirginiaEmoteStimuli.Spawn(virginia.transform.position, emote, 4.5f, 15f);
        }
        catch { }
    }

    private static void TryClearPath(VailActor virginia)
    {
        try
        {
            if (virginia._hasPath)
                virginia.ClearPath();
            virginia._hasPath = false;
            virginia._pathIndex = 0;
        }
        catch { }
    }

    private static void MoveVirginiaTo(VailActor virginia, Vector3 target)
    {
        try
        {
            var start = virginia.transform.position;

            if (virginia._vailPath is not null)
                virginia._vailPath.CreateStraightPath(start, target);

            if (virginia._pathNodes is not null)
            {
                virginia._pathNodes.Clear();
                virginia._pathNodes.Add(start);
                virginia._pathNodes.Add(target);
                virginia._pathIndex = 0;
                virginia._hasPath = true;
            }

            virginia.SetActivePathTarget(target, true);
            virginia._pathIndex = 0;
            virginia.StartPathMove();

            var dir = target - start;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.05f)
            {
                var look = Quaternion.LookRotation(dir.normalized);
                virginia.transform.rotation = Quaternion.Slerp(virginia.transform.rotation, look, 0.35f);
            }
        }
        catch (Exception ex)
        {
            RLog.Msg($"[VirginiaNotepad] Move error: {ex.Message}");
        }
    }
    private static bool TryFindCampfire(Vector3 origin, out Vector3 result)
    {
        if (TryFindClosest<PlayerCampFireStimuli>(origin, 500f, out result))
            return true;
        return TryFindClosest<CampFireStimuli>(origin, 200f, out result);
    }

    private static bool TryFindShelter(Vector3 origin, out Vector3 result)
    {
        if (TryFindClosest<PlayerShelter>(origin, 500f, out result))
            return true;
        if (TryFindClosest<PlayerTarpShelter>(origin, 500f, out result))
            return true;
        if (TryFindClosest<BedStimuli>(origin, 500f, out result))
            return true;
        return TryFindClosest<HomeStimuli>(origin, 500f, out result);
    }

    private static bool TryFindPlayerBase(Vector3 origin, out Vector3 center, out float radius)
    {
        center = origin;
        radius = 18f;
        if (!TryFindClosest<PlayerStructureStimuli>(origin, 300f, out var seed))
            return TryFindShelter(origin, out center) || TryFindCampfire(origin, out center);

        var all = UnityEngine.Object.FindObjectsOfType<PlayerStructureStimuli>();
        if (all == null || all.Length == 0)
        {
            center = seed;
            return true;
        }
        Vector3 sum = Vector3.zero;
        int count = 0;
        var cluster = new List<Vector3>();

        for (int i = 0; i < all.Length; i++)
        {
            var st = all[i];
            if (st == null || !st.gameObject.activeInHierarchy) continue;
            var p = st.transform.position;
            if (Vector3.Distance(seed, p) <= 45f)
            {
                sum += p;
                cluster.Add(p);
                count++;
            }
        }

        if (count == 0)
        {
            center = seed;
            return true;
        }

        center = sum / count;
        float maxDist = 0f;
        for (int i = 0; i < cluster.Count; i++)
        {
            float d = Vector3.Distance(center, cluster[i]);
            if (d > maxDist) maxDist = d;
        }

        radius = Mathf.Clamp(maxDist + 8f, 16f, 40f);
        return true;
    }
    private static bool TryFindClosest<T>(Vector3 origin, float maxDist, out Vector3 result) where T : Component
    {
        result = origin;
        var all = UnityEngine.Object.FindObjectsOfType<T>();
        if (all == null || all.Length == 0) return false;

        float best = maxDist;
        bool found = false;
        for (int i = 0; i < all.Length; i++)
        {
            var c = all[i];
            if (c == null || !c.gameObject.activeInHierarchy) continue;
            float d = Vector3.Distance(origin, c.transform.position);
            if (d < best)
            {
                best = d;
                result = c.transform.position;
                found = true;
            }
        }
        return found;
    }

    private static VailActor FindClosestEnemyInRadius(VailActor virginia, Vector3 center, float radius)
    {
        var manager = VailActorManager._instance;
        if (manager is null || manager._activeActors is null)
            return null;

        VailActor best = null;
        float bestDist = radius;

        for (int i = 0; i < manager._activeActors.Count; i++)
        {
            var actor = manager._activeActors[i];
            if (actor == null || actor.Pointer == virginia.Pointer || !actor.gameObject.activeInHierarchy) continue;

            if (actor._isDead) continue;
            try { if (actor.IsDead()) continue; } catch { }

            var idText = actor._id.ToString();
            if (idText.Contains("Virginia") || idText.Contains("Robby"))
                continue;

            bool isEnemy = IsEnemyId(idText);
            if (!isEnemy && actor._actorStimuli is not null)
            {
                try { isEnemy = virginia.IsEnemy(actor._actorStimuli); } catch { }
            }
            if (!isEnemy) continue;

            float d = Vector3.Distance(center, actor.transform.position);
            if (d < bestDist)
            {
                bestDist = d;
                best = actor;
            }
        }

        return best;
    }

    private static bool IsEnemyId(string idText)
    {
        return idText.Contains("Cannibal")
            || idText.Contains("Creepy")
            || idText.Contains("Mutant")
            || idText.Contains("Muddy")
            || idText.Contains("Demon")
            || idText.Contains("Puffy")
            || idText.Contains("Fingers")
            || idText.Contains("Twins")
            || idText.Contains("Slinky")
            || idText.Contains("Baby")
            || idText.Contains("John");
    }

    private static StatsManager GetVirginiaStatsManager(VailActor virginia)
    {
        if (virginia._statsManager is not null)
        {
            var sm = virginia._statsManager.GetStatsManager();
            if (sm is not null && sm._stats is not null)
                return sm;
        }

        var wsa = virginia.GetWorldSimActor();
        if (wsa is not null && wsa._statsManager is not null && wsa._statsManager._stats is not null)
            return wsa._statsManager;

        return null;
    }
    private static void TrySetStatNormalized(VailActor virginia, string namePart, float value01)
    {
        var sm = GetVirginiaStatsManager(virginia);
        if (sm is null || sm._stats is null) return;

        for (int i = 0; i < sm._stats.Count; i++)
        {
            var s = sm._stats[i];
            if (s is null) continue;
            var sn = !string.IsNullOrEmpty(s._statName) ? s._statName : s.GetIl2CppType().Name;
            if (sn.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                float target = Mathf.Lerp(s._min, s._max, Mathf.Clamp01(value01));
                s._currentValue = target;
                return;
            }
        }
    }
    private static bool TryGetStat(VailActor virginia, string namePart, out float value)
    {
        value = -1f;
        var sm = GetVirginiaStatsManager(virginia);
        if (sm is null || sm._stats is null) return false;

        for (int i = 0; i < sm._stats.Count; i++)
        {
            var s = sm._stats[i];
            if (s is null) continue;
            var sn = !string.IsNullOrEmpty(s._statName) ? s._statName : s.GetIl2CppType().Name;
            if (sn.IndexOf(namePart, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                float max = s._max > 0f ? s._max : 1f;
                value = max > 1f ? s._currentValue / max : s._currentValue;
                return true;
            }
        }
        return false;
    }

    public static VailActor FindVirginia()
    {
        var cam = Camera.main;
        if (_cachedVirginia != null && _cachedVirginia.gameObject.activeInHierarchy
            && !_cachedVirginia._isDead && Time.time < _nextVirginiaSearchAt)
        {
            return _cachedVirginia;
        }

        _nextVirginiaSearchAt = Time.time + 1.0f;

        var manager = VailActorManager._instance;
        if (manager is null || manager._activeActors is null)
            return _cachedVirginia;

        VailActor best = null;
        float bestDist = float.MaxValue;

        for (int i = 0; i < manager._activeActors.Count; i++)
        {
            var actor = manager._activeActors[i];
            if (actor == null || !actor.gameObject.activeInHierarchy || actor._isDead)
                continue;

            if (!actor._id.ToString().Contains("Virginia"))
                continue;

            float d = cam != null ? Vector3.Distance(actor.transform.position, cam.transform.position) : 0f;
            if (d < bestDist)
            {
                bestDist = d;
                best = actor;
            }
        }

        _cachedVirginia = best;
        return _cachedVirginia;
    }
}
[HarmonyPatch(typeof(VailActor), nameof(VailActor.PerformAction))]
public static class Patch_BlockLeisureThoughts
{
    private static readonly HashSet<string> _logged = new();

    [HarmonyPrefix]
    public static bool Prefix(VailActor __instance, Thought thought)
    {
        if (!VirginiaNotepad.IsVirginiaOnOrder(__instance) || thought == null)
            return true;

        var msg = thought._thoughtMessage ?? "";
        var target = thought._stimuliTargetId ?? "";
        var combined = (msg + " " + target).ToLowerInvariant();
        if (combined.Contains("combat") || combined.Contains("attack") || combined.Contains("shoot")
            || combined.Contains("fire") || combined.Contains("weapon") || combined.Contains("aim")
            || combined.Contains("enemy") || combined.Contains("cannibal") || combined.Contains("mutant")
            || combined.Contains("creepy") || combined.Contains("muddy") || combined.Contains("demon")
            || combined.Contains("hit") || combined.Contains("damage") || combined.Contains("stagger")
            || combined.Contains("knock") || combined.Contains("dead") || combined.Contains("death")
            || combined.Contains("emote") || combined.Contains("thumb") || combined.Contains("nod")
            || combined.Contains("happy") || combined.Contains("react") || combined.Contains("defend")
            || combined.Contains("revive") || combined.Contains("heal"))
        {
            return true;
        }
        if (combined.Contains("wash") || combined.Contains("clean") || combined.Contains("drink")
            || combined.Contains("water") || combined.Contains("river") || combined.Contains("lake")
            || combined.Contains("eat") || combined.Contains("food") || combined.Contains("corpse")
            || combined.Contains("body") || combined.Contains("dance") || combined.Contains("music")
            || combined.Contains("sit") || combined.Contains("sleep") || combined.Contains("rest")
            || combined.Contains("swim") || combined.Contains("bath") || combined.Contains("beckon")
            || combined.Contains("gift") || combined.Contains("present") || combined.Contains("wander")
            || combined.Contains("idle"))
        {
            return false;
        }
        return true;
    }
}