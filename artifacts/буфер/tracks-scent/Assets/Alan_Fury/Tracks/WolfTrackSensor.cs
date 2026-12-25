using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сенсор меток маршрута для волка (новая компонента, без правок NpcPerception / WerewolfInvestigate).
/// Обнаружение: smellRadius ИЛИ видимая клетка MapGrid (конус + HasSightLos).
/// При находке вызывает perception.ReportCue(track.pos, cueRadius), чтобы существующий
/// Investigate-мозг подхватил cue без изменений. Метка (TrackMark) ≠ сам cue.
/// Работает только в зоне игрока (его гекс + соседние, TrackHexCulling); вне — скан пропускается.
/// «Следующая метка» берётся по логической цепочке TrackChain (к голове — куда ушло существо),
/// fallback — поиск по радиусу для меток без цепочки.
/// Ведение по цепочке: сенсор сам переставляет cue на NextMarkInChain, когда волк дошёл до метки,
/// а на голове цепочки — вперёд по SuggestedDirection. Пройденные метки запоминаются, чтобы
/// волк не возвращался на ту же метку по кругу. WerewolfInvestigate не меняется — он идёт к cue.
/// Найденная метка «читается»: payload расшифровывается в LastReading / LastReadText.
/// </summary>
[RequireComponent(typeof(NpcPerception))]
public class WolfTrackSensor : MonoBehaviour
{
    [Header("Ссылки")]
    public NpcPerception perception;
    public MapGrid mapGrid;

    [Header("Запах")]
    [Tooltip("Радиус обоняния метки (м). Независим от sightRange.")]
    public float smellRadius = 12f;

    [Header("Зрение метки")]
    [Tooltip("Искать метку глазами: конус perception + MapGrid.HasSightLos.")]
    public bool useSightOnMarks = true;
    [Tooltip("Высота точки метки для LOS (м над землёй).")]
    public float markEyeY = 0.35f;

    [Header("Реакция → cue Investigate")]
    [Tooltip("Радиус cue, который уходит в NpcPerception.ReportCue.")]
    public float cueRadius = 2f;
    [Tooltip("Сила метки, при которой даём направление (SuggestedDirection).")]
    [Range(0f, 1f)]
    public float strongStrength = 0.55f;
    [Tooltip("Как часто обновлять cue по той же метке (с).")]
    public float cueRefreshSeconds = 1.25f;
    [Tooltip("Fallback: если у метки нет цепочки — искать соседние в этом радиусе.")]
    public float chainSearchRadius = 18f;
    [Tooltip("Сколько меток вперёд по цепочке держать в NearbyMarks.")]
    public int chainLookahead = 8;

    [Header("Чтение следа")]
    [Tooltip("Навык чтения следа волком 0..1 (качество = сила × 0.65 + навык).")]
    [Range(0f, 1f)]
    public float readSkill = 0.6f;

    [Header("Зона игрока")]
    [Tooltip("Сканировать только если волк в гексе игрока или соседнем (TrackHexCulling).")]
    public bool onlyNearPlayerHex = true;

    [Header("Ведение по цепочке")]
    [Tooltip("Дойдя до метки, переставлять cue на следующую метку цепочки (к голове).")]
    public bool followChain = true;
    [Tooltip("Запас к радиусу cue: волк «дошёл» до метки, если ближе cueRadius + arriveSlack (как arriveSlack в WerewolfInvestigate).")]
    public float arriveSlack = 1.5f;
    [Tooltip("На голове цепочки: насколько вперёд по SuggestedDirection ставить последний cue (м).")]
    public float headLeadMeters = 6f;
    [Tooltip("Сколько секунд держать cue впереди головы, прежде чем перестать его обновлять.")]
    public float headLeadSeconds = 6f;
    [Tooltip("Сколько секунд пройденная метка не привлекает волка снова (0 — до конца сессии). Новая метка дальше по цепочке снова делает её интересной.")]
    public float visitedMemorySeconds = 90f;

    [Header("Фильтр")]
    [Tooltip("Реагировать на метки других волков.")]
    public bool detectWolfTracks = false;
    [Tooltip("Интервал скана реестра (с).")]
    public float scanInterval = 0.35f;

    [Header("Гизмо")]
    public bool drawGizmos = true;

    /// <summary>Последняя обнаруженная метка (не cue).</summary>
    public TrackMark CurrentMark { get; private set; }

    /// <summary>Направление с сильной метки (facing); zero если слабо / нет.</summary>
    public Vector3 SuggestedDirection { get; private set; }

    public bool HasMark => CurrentMark != null;

    /// <summary>Расшифровка текущей метки (payload точки).</summary>
    public TrackPoint.Reading LastReading { get; private set; }

    /// <summary>Текст, который волк «прочитал» со следа (тот же декодер, что у игрока).</summary>
    public string LastReadText { get; private set; } = "";

    /// <summary>Направление к следующей метке по цепочке (zero если нет).</summary>
    public Vector3 ChainDirection { get; private set; }

    /// <summary>Волк сейчас в зоне обработки.</summary>
    public bool InActiveArea { get; private set; }

    readonly List<TrackMark> _buf = new List<TrackMark>(16);
    readonly List<TrackMark> _chain = new List<TrackMark>(8);
    float _nextScan;
    float _nextCueRefresh;
    TrackMark _lastCued;

    // Ведение по цепочке
    readonly Dictionary<TrackMark, float> _visited = new Dictionary<TrackMark, float>();
    readonly List<TrackMark> _visitedPrune = new List<TrackMark>(8);
    TrackMark _target;
    bool _leading;
    Vector3 _leadPos;
    float _leadUntil;

    void Awake()
    {
        if (perception == null)
            perception = GetComponent<NpcPerception>();
        EnsureMapGrid();
    }

    void Start()
    {
        EnsureMapGrid();
    }

    public void EnsureMapGrid()
    {
        if (mapGrid != null && mapGrid.IsReady) return;
        if (perception != null)
        {
            perception.EnsureMapGrid();
            if (perception.mapGrid != null)
                mapGrid = perception.mapGrid;
        }
        if (mapGrid == null || !mapGrid)
            mapGrid = FindObjectOfType<MapGrid>();
    }

    void Update()
    {
        if (Time.time < _nextScan) return;
        _nextScan = Time.time + Mathf.Max(0.1f, scanInterval);

        InActiveArea = !onlyNearPlayerHex || TrackHexCulling.IsInActiveArea(transform.position);
        if (!InActiveArea)
        {
            // Вне гекса игрока и соседних — не обрабатываем
            ClearCurrent();
            return;
        }

        EnsureMapGrid();
        if (followChain && TickChainFollow())
            return;

        TrackMark found = ScanBestMark();
        if (found == null)
        {
            if (CurrentMark == null || !CanSense(CurrentMark))
                ClearCurrent();
            return;
        }

        SetCurrent(found);

        if (followChain)
            _target = found;

        // Кормим существующий Investigate через cue — без правок WerewolfInvestigate
        MaybeReportCue(found);
    }

    void SetCurrent(TrackMark m)
    {
        if (m != CurrentMark)
            ReadMark(m);
        CurrentMark = m;
        SuggestedDirection = TrackRegistry.DirectionFromStrong(m, strongStrength);

        // Цепочка: соседние метки после первой находки (хук API)
        RefreshChain(m);
    }

    // ---------- ведение по цепочке ----------

    /// <summary>
    /// true — сенсор занят ведением (идёт к текущей метке, перешёл к следующей или ведёт от головы)
    /// и обычный поиск лучшей метки в этом скане не нужен.
    /// </summary>
    bool TickChainFollow()
    {
        PruneVisited();

        // Последний отрезок: вперёд от головы по направлению следа
        if (_leading)
        {
            if (Time.time < _leadUntil && FlatDist(transform.position, _leadPos) > ArriveDist())
            {
                ReportCueAt(_leadPos);
                return true;
            }
            // Дошёл или время вышло — больше не обновляем cue, Investigate сам закончит осмотр
            _leading = false;
            _target = null;
            _lastCued = null;
            return true;
        }

        if (_target == null) return false;

        if (!_visited.ContainsKey(_target) && FlatDist(transform.position, _target.transform.position) > ArriveDist())
        {
            // Ещё идём к текущей метке — держим cue на ней, не перескакиваем на соседние
            SetCurrent(_target);
            MaybeReportCue(_target);
            return true;
        }

        // Дошли до метки (или она уже пройдена) — идём дальше по цепочке
        MarkVisited(_target);
        TrackMark next = NextUnvisitedFrom(_target);
        if (next != null)
        {
            _target = next;
            SetCurrent(next);
            ReportCueAt(next.transform.position);
            _lastCued = next;
            _nextCueRefresh = Time.time + Mathf.Max(0.2f, cueRefreshSeconds);
            return true;
        }

        // Голова цепочки: направление сильной метки, иначе направление самой метки
        SetCurrent(_target);
        Vector3 dir = SuggestedDirection;
        if (dir.sqrMagnitude < 0.0001f && _target.Point != null)
        {
            dir = _target.Point.facing;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.zero;
        }
        if (dir.sqrMagnitude > 0.0001f && headLeadMeters > 0f)
        {
            _leadPos = _target.transform.position + dir * headLeadMeters;
            _leadUntil = Time.time + Mathf.Max(0.5f, headLeadSeconds);
            _leading = true;
            ReportCueAt(_leadPos);
            return true;
        }

        _target = null;
        _lastCued = null;
        return true;
    }

    float ArriveDist()
    {
        return Mathf.Max(0.5f, cueRadius) + Mathf.Max(0f, arriveSlack);
    }

    void ReportCueAt(Vector3 pos)
    {
        if (perception == null) return;
        perception.ReportCue(pos, Mathf.Max(0.5f, cueRadius));
    }

    /// <summary>Следующая непройденная метка: по цепочке к голове (NextMarkInChain), иначе ближайшая из NearbyMarks.</summary>
    TrackMark NextUnvisitedFrom(TrackMark from)
    {
        if (from == null) return null;
        RefreshChain(from);

        if (from.Chain != null)
        {
            // _chain уже отфильтрован и идёт к голове; берём первую непройденную
            for (int i = 0; i < _chain.Count; i++)
            {
                var m = _chain[i];
                if (m != null && !IsVisited(m)) return m;
            }
            return null;
        }

        TrackMark best = null;
        float bestD = float.PositiveInfinity;
        for (int i = 0; i < _chain.Count; i++)
        {
            var m = _chain[i];
            if (m == null || m == from || IsVisited(m)) continue;
            float d = FlatDist(from.transform.position, m.transform.position);
            if (d < bestD) { bestD = d; best = m; }
        }
        return best;
    }

    void MarkVisited(TrackMark m)
    {
        if (m == null) return;
        _visited[m] = Time.time;
    }

    /// <summary>Метка пройдена и память ещё свежа; но если дальше по цепочке появилась новая метка — снова интересна.</summary>
    bool IsVisited(TrackMark m)
    {
        if (m == null) return false;
        if (!_visited.TryGetValue(m, out float t)) return false;
        if (visitedMemorySeconds > 0f && Time.time - t > visitedMemorySeconds) return false;
        if (m.Chain != null)
        {
            var next = m.NextInChain;
            if (next != null && !_visited.ContainsKey(next)) return false;
        }
        return true;
    }

    void PruneVisited()
    {
        if (_visited.Count == 0) return;
        _visitedPrune.Clear();
        foreach (var kv in _visited)
        {
            bool expired = kv.Key == null || (visitedMemorySeconds > 0f && Time.time - kv.Value > visitedMemorySeconds);
            if (expired) _visitedPrune.Add(kv.Key);
        }
        for (int i = 0; i < _visitedPrune.Count; i++)
            _visited.Remove(_visitedPrune[i]);
        _visitedPrune.Clear();
    }

    void ClearCurrent()
    {
        CurrentMark = null;
        _target = null;
        _leading = false;
        SuggestedDirection = Vector3.zero;
        ChainDirection = Vector3.zero;
        _chain.Clear();
    }

    /// <summary>Расшифровать payload метки (для мозга / отладки).</summary>
    void ReadMark(TrackMark m)
    {
        if (m == null || m.Point == null)
        {
            LastReadText = "";
            return;
        }
        LastReading = m.Point.Decode();
        float q = Mathf.Clamp01(m.Point.strength * 0.65f + readSkill);
        LastReadText = m.Point.BuildInspectText(q);
    }

    TrackMark ScanBestMark()
    {
        float range = MaxSenseRange();
        TrackRegistry.QueryInRadius(transform.position, range, _buf);
        TrackMark best = null;
        float bestScore = -1f;
        for (int i = 0; i < _buf.Count; i++)
        {
            var m = _buf[i];
            if (!IsInteresting(m)) continue;
            if (followChain && IsVisited(m)) continue;
            if (!CanSense(m)) continue;
            float s = Score(m);
            if (s > bestScore)
            {
                bestScore = s;
                best = m;
            }
        }
        return best;
    }

    float MaxSenseRange()
    {
        float sight = 0f;
        if (useSightOnMarks && perception != null)
            sight = perception.sightRange;
        return Mathf.Max(smellRadius, sight);
    }

    bool IsInteresting(TrackMark m)
    {
        if (m == null || m.Point == null) return false;
        var src = m.Point.source;
        if (src == TrackKind.Source.Wolf && !detectWolfTracks) return false;
        return true;
    }

    bool CanSense(TrackMark m)
    {
        if (m == null) return false;
        Vector3 markPos = m.transform.position;
        float dist = FlatDist(transform.position, markPos);

        // Запах: полный круг
        if (dist <= smellRadius)
            return true;

        if (!useSightOnMarks || perception == null)
            return false;

        if (dist > perception.sightRange)
            return false;

        // Конус как у NpcPerception.CanSeeTarget
        if (!perception.IsOmni)
        {
            Vector3 to = markPos - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.0001f)
            {
                Vector3 fwd = transform.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) return false;
                if (Vector3.Angle(fwd, to) > perception.viewHalfAngle)
                    return false;
            }
        }

        // LOS по MapGrid (как NpcPerception) или та же клетка
        EnsureMapGrid();
        if (mapGrid != null && mapGrid.IsReady)
        {
            Vector3 eye = perception.Eye;
            Vector3 target = markPos + Vector3.up * markEyeY;
            mapGrid.WorldToCell(eye, out int x0, out int z0);
            mapGrid.WorldToCell(target, out int x1, out int z1);
            if (x0 == x1 && z0 == z1)
                return true;
            return mapGrid.HasSightLos(eye, target);
        }

        return true;
    }

    float Score(TrackMark m)
    {
        float str = m.Point != null ? m.Point.strength : 0f;
        float dist = FlatDist(transform.position, m.transform.position);
        float distScore = 1f / (1f + dist * 0.08f);
        return str * 2f + distScore;
    }

    void MaybeReportCue(TrackMark m)
    {
        if (perception == null || m == null) return;
        bool same = m == _lastCued;
        if (same && Time.time < _nextCueRefresh) return;

        // Публичный API NpcPerception — Investigate подхватит HasCue
        perception.ReportCue(m.transform.position, Mathf.Max(0.5f, cueRadius));
        _lastCued = m;
        _nextCueRefresh = Time.time + Mathf.Max(0.2f, cueRefreshSeconds);
    }

    void RefreshChain(TrackMark from)
    {
        _chain.Clear();
        ChainDirection = Vector3.zero;
        if (from == null) return;

        // Основной путь: логическая цепочка существа, от найденной метки к голове
        if (from.Chain != null)
        {
            from.Chain.CollectTowardHead(from, Mathf.Max(1, chainLookahead), _chain);
            for (int i = _chain.Count - 1; i >= 0; i--)
                if (!IsInteresting(_chain[i])) _chain.RemoveAt(i);
            if (_chain.Count > 0)
            {
                Vector3 d = _chain[0].transform.position - from.transform.position;
                d.y = 0f;
                ChainDirection = d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.zero;
            }
            return;
        }

        // Fallback: метка без цепочки — ближайшие по радиусу
        TrackRegistry.QueryInRadius(from.transform.position, chainSearchRadius, _buf);
        for (int i = 0; i < _buf.Count; i++)
        {
            var m = _buf[i];
            if (m == null || m == from) continue;
            if (!IsInteresting(m)) continue;
            _chain.Add(m);
        }
        // nearest-neighbor в начале списка
        _chain.Sort((a, b) =>
        {
            float da = FlatDist(from.transform.position, a.transform.position);
            float db = FlatDist(from.transform.position, b.transform.position);
            return da.CompareTo(db);
        });
    }

    /// <summary>Публичный хук: метки после текущей по цепочке (к голове), для Investigate / hunt.</summary>
    public IReadOnlyList<TrackMark> NearbyMarks => _chain;

    /// <summary>Следующая метка по цепочке TrackChain (fallback — nearest-neighbor).</summary>
    public TrackMark NextMarkInChain()
    {
        if (_chain.Count == 0) return null;
        return _chain[0];
    }

    /// <summary>
    /// Хук для мозга: позиция / радиус cue + направление сильной метки.
    /// WerewolfInvestigate можно позже вызвать отсюда; сейчас cue уже ReportCue.
    /// </summary>
    public bool TryGetInvestigateHint(out Vector3 worldPos, out float radius, out Vector3 direction)
    {
        worldPos = transform.position;
        radius = cueRadius;
        direction = SuggestedDirection;
        if (CurrentMark == null) return false;
        worldPos = CurrentMark.transform.position;
        direction = SuggestedDirection;
        return true;
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        if (!drawGizmos) return;
        Gizmos.color = new Color(0.6f, 0.35f, 0.1f, 0.35f);
        Gizmos.DrawWireSphere(transform.position, smellRadius);
        if (CurrentMark != null)
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.9f);
            Gizmos.DrawLine(transform.position + Vector3.up, CurrentMark.transform.position + Vector3.up * 0.2f);
            if (SuggestedDirection.sqrMagnitude > 0.01f)
                Gizmos.DrawRay(CurrentMark.transform.position + Vector3.up * 0.2f, SuggestedDirection * 2.5f);
        }
    }
#endif
}
