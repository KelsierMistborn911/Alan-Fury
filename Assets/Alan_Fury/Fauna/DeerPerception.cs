using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Восприятие угроз оленем: игрок + волки + внешние оповещения об охоте.
/// Уровни: None → Caution → Flee.
/// </summary>
public class DeerPerception : MonoBehaviour
{
    public enum ThreatLevel { None = 0, Caution = 1, Flee = 2 }

    [Header("Игрок")]
    [Tooltip("Пусто — PlayerRegistry.ResolvePrimary / тег Player.")]
    public Transform player;
    [Tooltip("Дистанция осторожности от игрока (м).")]
    public float playerCautionRange = 22f;
    [Tooltip("Дистанция бегства от игрока (м).")]
    public float playerFleeRange = 12f;

    [Header("Волки")]
    [Tooltip("Дистанция осторожности от волка (м).")]
    public float wolfCautionRange = 30f;
    [Tooltip("Дистанция бегства от волка (м).")]
    public float wolfFleeRange = 18f;
    [Tooltip("Как часто пересобирать список волков (сек).")]
    public float wolfRefreshInterval = 1.25f;

    [Header("Общее")]
    [Tooltip("Интервал пересчёта угрозы (сек).")]
    public float senseInterval = 0.2f;

    public ThreatLevel Level { get; private set; } = ThreatLevel.None;
    public Vector3 ThreatPos { get; private set; }
    public bool HasThreat => Level != ThreatLevel.None;

    readonly List<Transform> _wolves = new List<Transform>(16);
    float _senseTimer;
    float _wolfRefreshTimer;

    ThreatLevel _extLevel = ThreatLevel.None;
    Vector3 _extPos;
    float _extExpireTime = -1f;

    void Update()
    {
        float dt = Time.deltaTime;
        _senseTimer -= dt;
        _wolfRefreshTimer -= dt;
        if (_wolfRefreshTimer <= 0f)
        {
            _wolfRefreshTimer = wolfRefreshInterval;
            RefreshWolves();
        }
        if (_senseTimer > 0f) return;
        _senseTimer = senseInterval;
        Sense();
    }

    /// <summary>Внешнее оповещение от менеджера стада / stub-охоты волков.</summary>
    public void NotifyExternalThreat(Vector3 pos, ThreatLevel level, float duration = 3.5f)
    {
        if (level == ThreatLevel.None) return;
        float until = Time.time + Mathf.Max(0.5f, duration);
        if ((int)level >= (int)_extLevel || Time.time >= _extExpireTime)
        {
            _extLevel = level;
            _extPos = pos;
            _extExpireTime = until;
        }
        if ((int)level > (int)Level)
        {
            Level = level;
            ThreatPos = pos;
        }
    }

    public void EnsurePlayer()
    {
        if (player != null) return;

        Transform primary = PlayerRegistry.ResolvePrimary();
        if (primary != null)
        {
            player = primary;
            return;
        }

        if (PlayerRegistry.Instance != null && PlayerRegistry.Instance.Count > 0)
        {
            player = PlayerRegistry.Instance.GetNearest(transform.position);
            if (player != null) return;
        }

        GameObject tagged = null;
        try { tagged = GameObject.FindGameObjectWithTag("Player"); }
        catch (UnityException) { /* тег не объявлен */ }
        if (tagged != null)
        {
            player = tagged.transform;
            return;
        }

        var movers = FindObjectsOfType<PlayerMovement3D>();
        if (movers != null && movers.Length > 0)
            player = movers[0].transform;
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

    void Sense()
    {
        EnsurePlayer();
        ThreatLevel best = ThreatLevel.None;
        Vector3 bestPos = transform.position;
        float bestUrgency = -1f;

        if (_extLevel != ThreatLevel.None)
        {
            if (Time.time < _extExpireTime)
                Consider(_extLevel, _extPos, 500f, ref best, ref bestPos, ref bestUrgency);
            else
                _extLevel = ThreatLevel.None;
        }

        if (player != null)
        {
            float d = FlatDist(transform.position, player.position);
            if (d <= playerFleeRange)
                Consider(ThreatLevel.Flee, player.position, (playerFleeRange - d) + 1000f, ref best, ref bestPos, ref bestUrgency);
            else if (d <= playerCautionRange)
                Consider(ThreatLevel.Caution, player.position, playerCautionRange - d, ref best, ref bestPos, ref bestUrgency);
        }

        for (int i = 0; i < _wolves.Count; i++)
        {
            Transform w = _wolves[i];
            if (w == null) continue;
            float d = FlatDist(transform.position, w.position);
            if (d <= wolfFleeRange)
                Consider(ThreatLevel.Flee, w.position, (wolfFleeRange - d) + 1000f, ref best, ref bestPos, ref bestUrgency);
            else if (d <= wolfCautionRange)
                Consider(ThreatLevel.Caution, w.position, wolfCautionRange - d, ref best, ref bestPos, ref bestUrgency);
        }

        Level = best;
        ThreatPos = bestPos;
    }

    static void Consider(ThreatLevel level, Vector3 pos, float urgency,
        ref ThreatLevel best, ref Vector3 bestPos, ref float bestUrgency)
    {
        int li = (int)level;
        int bi = (int)best;
        if (li > bi || (li == bi && urgency > bestUrgency))
        {
            best = level;
            bestPos = pos;
            bestUrgency = urgency;
        }
    }

    /// <summary>Направление бегства от угрозы (XZ).</summary>
    public Vector3 FleeDirection()
    {
        Vector3 away = transform.position - ThreatPos;
        away.y = 0f;
        if (away.sqrMagnitude < 0.001f) away = -transform.forward;
        return away.normalized;
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
