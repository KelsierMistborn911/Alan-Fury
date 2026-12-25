using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Логическая цепочка (полилиния) следов одного существа.
/// Визуально — отдельные TrackMark, внутри — упорядоченный список точек:
///   индекс 0 = хвост (самая старая), последний = голова (самая новая).
/// Новая точка всегда добавляется в голову (<see cref="Append"/>).
/// Старые точки срезаются с хвоста по времени (<see cref="TrimExpiredTail"/>), по одной,
/// а не вся цепочка разом.
/// Ключ цепочки — ownerId = GetInstanceID() существа с TrailSpawner.
/// </summary>
public class TrackChain
{
    public readonly int ownerId;
    public TrackKind.Source source;

    /// <summary>Время жизни одной точки (с). ≤0 → TrackRegistry.DefaultPointLifetime; если и оно ≤0 — без истечения (до конца сессии).</summary>
    public float pointLifetimeSeconds = -1f;

    /// <summary>Жёсткий лимит точек (страховка). ≤0 — без лимита. Лишнее тоже режется с хвоста.</summary>
    public int maxPoints = 0;

    readonly List<TrackPoint> _points = new List<TrackPoint>(32);
    readonly List<TrackMark> _marks = new List<TrackMark>(32);
    int _nextSeq;

    /// <summary>Растёт при любом изменении цепочки (Append / Trim / Detach / Clear / раскрытие) — визуал перестраивается по нему.</summary>
    public int Version { get; private set; }

    public TrackChain(int ownerId, TrackKind.Source source)
    {
        this.ownerId = ownerId;
        this.source = source;
    }

    public int Count => _points.Count;
    public bool IsEmpty => _points.Count == 0;

    public IReadOnlyList<TrackPoint> Points => _points;
    public IReadOnlyList<TrackMark> Marks => _marks;

    public TrackPoint Tail => _points.Count > 0 ? _points[0] : null;
    public TrackPoint Head => _points.Count > 0 ? _points[_points.Count - 1] : null;
    public TrackMark HeadMark => _marks.Count > 0 ? _marks[_marks.Count - 1] : null;

    public float Lifetime => pointLifetimeSeconds > 0f ? pointLifetimeSeconds : TrackRegistry.DefaultPointLifetime;

    /// <summary>Добавить точку в голову цепочки. mark может быть null (только данные).</summary>
    public void Append(TrackPoint point, TrackMark mark)
    {
        if (point == null) return;
        point.ownerId = ownerId;
        point.seq = _nextSeq++;
        // Первая точка цепочки (или после полной очистки) — начало нового отрезка
        if (_points.Count == 0)
            point.SetBreakBefore(true);
        _points.Add(point);
        _marks.Add(mark);
        if (mark != null)
            mark.BindChain(this);
        Version++;
    }

    /// <summary>
    /// Срезать с хвоста точки, у которых (now - spawnedAt) ≥ lifetime (при lifetime ≤0 по возрасту не режем), плюс лишние сверх maxPoints.
    /// Идёт с хвоста и останавливается на первой «живой» точке — голова не трогается.
    /// Удалённые метки складываются в removed (их уничтожает реестр).
    /// </summary>
    public int TrimExpiredTail(float now, List<TrackMark> removed)
    {
        float life = Lifetime;
        int n = 0;
        int count = _points.Count;
        while (n < count)
        {
            var p = _points[n];
            bool overCap = maxPoints > 0 && (count - n) > maxPoints;
            bool expired = p == null || (life > 0f && (now - p.spawnedAt) >= life);
            if (!expired && !overCap) break;
            n++;
        }
        if (n == 0) return 0;

        for (int i = 0; i < n; i++)
        {
            var m = _marks[i];
            if (m != null && removed != null)
                removed.Add(m);
        }
        _points.RemoveRange(0, n);
        _marks.RemoveRange(0, n);

        // Новый хвост — начало отрезка
        if (_points.Count > 0 && _points[0] != null)
            _points[0].SetBreakBefore(true);
        Version++;
        return n;
    }

    /// <summary>Отвязать метку, уничтоженную извне (выгрузка сцены и т.п.). Точка остаётся до истечения.</summary>
    public void DetachMark(TrackMark mark)
    {
        if (mark == null) return;
        int i = _marks.IndexOf(mark);
        if (i >= 0) { _marks[i] = null; Version++; }
    }

    public int IndexOf(TrackMark mark)
    {
        if (mark == null) return -1;
        return _marks.IndexOf(mark);
    }

    /// <summary>
    /// Следующая (более новая, к голове) метка — туда, куда ушло существо.
    /// null, если это голова или дальше разрыв цепочки.
    /// </summary>
    public TrackMark NextTowardHead(TrackMark from)
    {
        int i = IndexOf(from);
        if (i < 0) return null;
        for (int j = i + 1; j < _marks.Count; j++)
        {
            var p = _points[j];
            if (p == null || p.breakBefore) return null;
            if (_marks[j] != null) return _marks[j];
        }
        return null;
    }

    /// <summary>Предыдущая (более старая, к хвосту) метка. null на хвосте или разрыве.</summary>
    public TrackMark PrevTowardTail(TrackMark from)
    {
        int i = IndexOf(from);
        if (i <= 0) return null;
        for (int j = i - 1; j >= 0; j--)
        {
            var cur = _points[j + 1];
            if (cur == null || cur.breakBefore) return null;
            if (_marks[j] != null) return _marks[j];
        }
        return null;
    }

    /// <summary>
    /// Метки от from к голове (без from) в порядке цепочки, до разрыва или max штук.
    /// </summary>
    public void CollectTowardHead(TrackMark from, int max, List<TrackMark> results)
    {
        if (results == null) return;
        int i = IndexOf(from);
        if (i < 0) return;
        for (int j = i + 1; j < _marks.Count && (max <= 0 || results.Count < max); j++)
        {
            var p = _points[j];
            if (p == null || p.breakBefore) break;
            if (_marks[j] != null) results.Add(_marks[j]);
        }
    }

    /// <summary>Убрать все точки (используется только при сбросе сессии).</summary>
    public void ClearAll(List<TrackMark> removed)
    {
        if (removed != null)
            for (int i = 0; i < _marks.Count; i++)
                if (_marks[i] != null) removed.Add(_marks[i]);
        _points.Clear();
        _marks.Clear();
        Version++;
    }

    /// <summary>
    /// Раскрыть метку и по neighbours соседей в каждую сторону (до разрыва breakBefore) на seconds секунд.
    /// Раскрытые метки видны всегда и соединяются мягкой линией (TrackChainVisual).
    /// </summary>
    public void RevealAround(TrackMark center, int neighbours, float seconds)
    {
        if (center == null) return;
        int i = IndexOf(center);
        center.Reveal(seconds);
        if (i < 0) return;
        neighbours = Mathf.Max(0, neighbours);

        int taken = 0;
        for (int j = i + 1; j < _marks.Count && taken < neighbours; j++)
        {
            var p = _points[j];
            if (p == null || p.breakBefore) break;
            if (_marks[j] == null) continue;
            _marks[j].Reveal(seconds);
            taken++;
        }

        taken = 0;
        for (int j = i - 1; j >= 0 && taken < neighbours; j--)
        {
            var cur = _points[j + 1];
            if (cur == null || cur.breakBefore) break;
            if (_marks[j] == null) continue;
            _marks[j].Reveal(seconds);
            taken++;
        }
        Version++;
    }
}
