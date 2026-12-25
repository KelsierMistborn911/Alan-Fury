using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сессионный реестр следов:
///  • цепочки (TrackChain) по существам — ключ ownerId = GetInstanceID() мувера;
///  • плоский список живых меток (TrackMark) для радиус-запросов сенсора волка.
/// Очистка: <see cref="TickCleanup"/> (зовёт TrackBootstrap.Update) срезает с хвоста
/// каждой цепочки только истёкшие точки и уничтожает их метки.
/// Не связан с cue Investigate (NpcPerception.ReportCue).
/// </summary>
public static class TrackRegistry
{
    /// <summary>Время жизни точки по умолчанию (с), если цепочка не задала своё. ≤0 — следы живут до конца сессии.</summary>
    public static float DefaultPointLifetime = 0f;

    /// <summary>Интервал тика очистки по умолчанию (с).</summary>
    public static float DefaultCleanupInterval = 1f;

    static readonly List<TrackMark> _live = new List<TrackMark>(64);
    static readonly Dictionary<int, TrackChain> _chains = new Dictionary<int, TrackChain>(16);
    static readonly List<int> _emptyKeys = new List<int>(8);
    static readonly List<TrackMark> _toDestroy = new List<TrackMark>(16);
    static float _nextCleanup;

    public static IReadOnlyList<TrackMark> All => _live;

    public static int Count => _live.Count;

    public static int ChainCount => _chains.Count;

    public static IEnumerable<TrackChain> Chains => _chains.Values;

    /// <summary>Скопировать живые цепочки в список (без аллокаций перечислителя).</summary>
    public static void CopyChains(List<TrackChain> dst)
    {
        if (dst == null) return;
        dst.Clear();
        foreach (var kv in _chains)
            if (kv.Value != null) dst.Add(kv.Value);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // Enter Play Mode без domain reload — не тащить старые цепочки
        _live.Clear();
        _chains.Clear();
        _emptyKeys.Clear();
        _toDestroy.Clear();
        _nextCleanup = 0f;
    }

    // ---------- метки ----------

    public static void Register(TrackMark mark)
    {
        if (mark == null) return;
        if (_live.Contains(mark)) return;
        _live.Add(mark);
    }

    public static void Unregister(TrackMark mark)
    {
        if (ReferenceEquals(mark, null)) return;
        _live.Remove(mark);
    }

    // ---------- цепочки ----------

    public static TrackChain GetOrCreateChain(int ownerId, TrackKind.Source source)
    {
        if (_chains.TryGetValue(ownerId, out var chain) && chain != null)
        {
            chain.source = source;
            return chain;
        }
        chain = new TrackChain(ownerId, source);
        _chains[ownerId] = chain;
        return chain;
    }

    public static bool TryGetChain(int ownerId, out TrackChain chain)
    {
        return _chains.TryGetValue(ownerId, out chain) && chain != null;
    }

    /// <summary>
    /// Добавить точку в конец цепочки её владельца (point.ownerId) и связать метку.
    /// </summary>
    public static TrackChain Append(TrackPoint point, TrackMark mark)
    {
        if (point == null) return null;
        var chain = GetOrCreateChain(point.ownerId, point.source);
        chain.Append(point, mark);
        if (mark != null) Register(mark);
        return chain;
    }

    /// <summary>
    /// Тик очистки хвостов. Частота ограничена interval (≤0 → DefaultCleanupInterval).
    /// Для каждой цепочки срезает с хвоста точки, прожившие ≥ lifetime; голова остаётся.
    /// Уничтожает GO истёкших меток. Пустые цепочки удаляются из реестра.
    /// </summary>
    public static void TickCleanup(float now, float interval = -1f)
    {
        if (interval <= 0f) interval = DefaultCleanupInterval;
        if (now < _nextCleanup) return;
        _nextCleanup = now + Mathf.Max(0.1f, interval);
        CleanupNow(now);
    }

    /// <summary>Очистка без лимита частоты.</summary>
    public static void CleanupNow(float now)
    {
        _toDestroy.Clear();
        _emptyKeys.Clear();

        foreach (var kv in _chains)
        {
            var chain = kv.Value;
            if (chain == null) { _emptyKeys.Add(kv.Key); continue; }
            chain.TrimExpiredTail(now, _toDestroy);
            if (chain.IsEmpty) _emptyKeys.Add(kv.Key);
        }

        for (int i = 0; i < _emptyKeys.Count; i++)
            _chains.Remove(_emptyKeys[i]);

        for (int i = 0; i < _toDestroy.Count; i++)
        {
            var m = _toDestroy[i];
            if (m == null) continue;
            Unregister(m);
            Object.Destroy(m.gameObject);
        }
        _toDestroy.Clear();

        // Подчистить ссылки на метки, уничтоженные извне
        for (int i = _live.Count - 1; i >= 0; i--)
            if (_live[i] == null) _live.RemoveAt(i);
    }

    /// <summary>Сброс сессии: уничтожает все метки и цепочки.</summary>
    public static void ClearSession()
    {
        _toDestroy.Clear();
        foreach (var kv in _chains)
            if (kv.Value != null) kv.Value.ClearAll(_toDestroy);
        _chains.Clear();
        for (int i = 0; i < _toDestroy.Count; i++)
            if (_toDestroy[i] != null) Object.Destroy(_toDestroy[i].gameObject);
        _toDestroy.Clear();
        _live.Clear();
    }

    // ---------- запросы (сенсор волка) ----------

    /// <summary>Все метки в радиусе (плоскость XZ).</summary>
    public static void QueryInRadius(Vector3 origin, float radius, List<TrackMark> results)
    {
        if (results == null) return;
        results.Clear();
        float r2 = radius * radius;
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var m = _live[i];
            if (m == null)
            {
                _live.RemoveAt(i);
                continue;
            }
            Vector3 d = m.transform.position - origin;
            d.y = 0f;
            if (d.sqrMagnitude <= r2)
                results.Add(m);
        }
    }

    public static TrackMark FindStrongestNear(Vector3 origin, float radius)
    {
        TrackMark best = null;
        float bestStr = -1f;
        float r2 = radius * radius;
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var m = _live[i];
            if (m == null)
            {
                _live.RemoveAt(i);
                continue;
            }
            Vector3 d = m.transform.position - origin;
            d.y = 0f;
            if (d.sqrMagnitude > r2) continue;
            float s = m.Point != null ? m.Point.strength : 0f;
            if (s > bestStr)
            {
                bestStr = s;
                best = m;
            }
        }
        return best;
    }

    /// <summary>
    /// Направление от сильной метки (facing из payload). Если слабая — нулевой вектор.
    /// </summary>
    public static Vector3 DirectionFromStrong(TrackMark mark, float strengthThreshold = 0.55f)
    {
        if (mark == null || mark.Point == null) return Vector3.zero;
        if (mark.Point.strength < strengthThreshold) return Vector3.zero;
        Vector3 f = mark.Point.facing;
        f.y = 0f;
        return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.zero;
    }

    /// <summary>Ближайшая метка к точке (fallback, если у метки нет цепочки).</summary>
    public static TrackMark FindNearest(Vector3 origin, float maxRadius, TrackMark exclude = null)
    {
        TrackMark best = null;
        float bestD2 = maxRadius * maxRadius;
        for (int i = _live.Count - 1; i >= 0; i--)
        {
            var m = _live[i];
            if (m == null)
            {
                _live.RemoveAt(i);
                continue;
            }
            if (m == exclude) continue;
            Vector3 d = m.transform.position - origin;
            d.y = 0f;
            float d2 = d.sqrMagnitude;
            if (d2 <= bestD2)
            {
                bestD2 = d2;
                best = m;
            }
        }
        return best;
    }
}
