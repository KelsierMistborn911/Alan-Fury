using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Фауна-наблюдатель реакции волков на оленей (Notice / ChaseStub) без правок скриптов волков.
/// Отслеживает сближение WerewolfBrain / WerewolfLocomotion со стадом, логирует переходы,
/// рисует гизмо и дёргает FaunaHerdManager.NotifyHuntNearby с кулдауном.
/// </summary>
public class DeerWolfHuntStub : MonoBehaviour
{
    public enum StubState { Idle = 0, Notice = 1, ChaseStub = 2 }

    [Header("Ссылки")]
    public FaunaHerdManager herd;

    [Header("Дистанции реакции волка (м)")]
    [Tooltip("Волк замечает оленя (Notice).")]
    public float noticeRange = 36f;
    [Tooltip("Волк переходит в stub-преследование (ChaseStub → NotifyHuntNearby).")]
    public float chaseStubRange = 22f;
    [Tooltip("Гистерезис при выходе из состояния (м).")]
    public float hysteresis = 4f;

    [Header("Частота / логи")]
    [Tooltip("Как часто проверять дистанции (сек).")]
    public float checkInterval = 0.5f;
    [Tooltip("Как часто обновлять список волков в сцене (сек).")]
    public float wolfRefreshInterval = 1.5f;
    [Tooltip("Минимальный интервал между логами одного волка (сек).")]
    public float logCooldown = 6f;
    public bool logTransitions = true;
    public bool drawGizmos = true;

    struct WolfTrack
    {
        public Transform wolf;
        public DeerBrain targetDeer;
        public StubState state;
        public float lastLogTime;
        public float distance;
    }

    readonly List<Transform> _wolves = new List<Transform>(16);
    readonly Dictionary<int, WolfTrack> _tracks = new Dictionary<int, WolfTrack>(16);
    readonly List<int> _removeKeys = new List<int>(16);

    float _checkTimer;
    float _refreshTimer;

    void Awake()
    {
        if (herd == null) herd = GetComponent<FaunaHerdManager>();
    }

    void Update()
    {
        if (herd == null) herd = FaunaHerdManager.Instance;
        if (herd == null || herd.AliveCount == 0) return;

        float dt = Time.deltaTime;
        _refreshTimer -= dt;
        if (_refreshTimer <= 0f)
        {
            _refreshTimer = Mathf.Max(0.5f, wolfRefreshInterval);
            RefreshWolves();
        }

        _checkTimer -= dt;
        if (_checkTimer > 0f) return;
        _checkTimer = Mathf.Max(0.1f, checkInterval);
        EvaluateWolves();
    }

    void RefreshWolves()
    {
        _wolves.Clear();
        var brains = FindObjectsOfType<WerewolfBrain>();
        if (brains != null)
        {
            for (int i = 0; i < brains.Length; i++)
            {
                if (brains[i] == null || !brains[i].isActiveAndEnabled) continue;
                _wolves.Add(brains[i].transform);
            }
        }
        if (_wolves.Count == 0)
        {
            var locos = FindObjectsOfType<WerewolfLocomotion>();
            if (locos != null)
            {
                for (int i = 0; i < locos.Length; i++)
                {
                    if (locos[i] == null || !locos[i].isActiveAndEnabled) continue;
                    _wolves.Add(locos[i].transform);
                }
            }
        }
    }

    void EvaluateWolves()
    {
        IReadOnlyList<DeerBrain> deerList = herd.Herd;
        if (deerList == null || deerList.Count == 0) return;

        // Чистим уничтоженных волков из словаря.
        _removeKeys.Clear();
        foreach (var kv in _tracks)
        {
            if (kv.Value.wolf == null) _removeKeys.Add(kv.Key);
        }
        for (int i = 0; i < _removeKeys.Count; i++)
            _tracks.Remove(_removeKeys[i]);

        float now = Time.time;
        for (int i = 0; i < _wolves.Count; i++)
        {
            Transform w = _wolves[i];
            if (w == null) continue;

            DeerBrain nearestDeer = null;
            float bestSqr = float.MaxValue;
            Vector3 wPos = w.position;

            for (int d = 0; d < deerList.Count; d++)
            {
                DeerBrain deer = deerList[d];
                if (deer == null) continue;
                Vector3 diff = deer.transform.position - wPos;
                diff.y = 0f;
                float s = diff.sqrMagnitude;
                if (s < bestSqr)
                {
                    bestSqr = s;
                    nearestDeer = deer;
                }
            }

            if (nearestDeer == null) continue;
            float dist = Mathf.Sqrt(bestSqr);
            int id = w.GetInstanceID();

            _tracks.TryGetValue(id, out WolfTrack tr);
            StubState prev = tr.state;
            StubState next = ComputeNextState(prev, dist);

            tr.wolf = w;
            tr.targetDeer = nearestDeer;
            tr.state = next;
            tr.distance = dist;

            if (next != prev)
            {
                if (logTransitions && (now - tr.lastLogTime >= logCooldown || next == StubState.ChaseStub))
                {
                    tr.lastLogTime = now;
                    if (next == StubState.Notice)
                        Debug.Log($"[DeerWolfHuntStub] Волк '{w.name}' заметил оленя '{nearestDeer.name}' (Notice, {dist:0.1} м).");
                    else if (next == StubState.ChaseStub)
                        Debug.Log($"[DeerWolfHuntStub] Волк '{w.name}' → ChaseStub на оленя '{nearestDeer.name}' ({dist:0.1} м).");
                }
            }

            if (next == StubState.ChaseStub)
                herd.NotifyHuntNearby(wPos);

            _tracks[id] = tr;
        }
    }

    StubState ComputeNextState(StubState prev, float dist)
    {
        switch (prev)
        {
            case StubState.ChaseStub:
                if (dist <= chaseStubRange + hysteresis) return StubState.ChaseStub;
                if (dist <= noticeRange + hysteresis) return StubState.Notice;
                return StubState.Idle;
            case StubState.Notice:
                if (dist <= chaseStubRange) return StubState.ChaseStub;
                if (dist <= noticeRange + hysteresis) return StubState.Notice;
                return StubState.Idle;
            default:
                if (dist <= chaseStubRange) return StubState.ChaseStub;
                if (dist <= noticeRange) return StubState.Notice;
                return StubState.Idle;
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || _tracks.Count == 0) return;
        foreach (var kv in _tracks)
        {
            WolfTrack tr = kv.Value;
            if (tr.state == StubState.Idle || tr.wolf == null || tr.targetDeer == null) continue;
            Gizmos.color = tr.state == StubState.ChaseStub
                ? new Color(1f, 0.2f, 0.15f, 0.9f)
                : new Color(1f, 0.85f, 0.15f, 0.85f);
            Vector3 a = tr.wolf.position + Vector3.up * 1.2f;
            Vector3 b = tr.targetDeer.transform.position + Vector3.up * 1.2f;
            Gizmos.DrawLine(a, b);
            Gizmos.DrawWireSphere(a, tr.state == StubState.ChaseStub ? 1.4f : 0.9f);
        }
    }
}
