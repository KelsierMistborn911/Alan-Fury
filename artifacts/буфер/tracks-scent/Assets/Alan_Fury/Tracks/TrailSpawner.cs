using UnityEngine;

/// <summary>
/// Вешается на движущихся: игрок, волки, позже олени.
/// Копит дистанцию; каждые sampleMeters бросок шанса оставить TrackMark.
/// Шанс = noticeability * terrainFactor(MapGrid.GetCost) * baseChance * armorNoticeMult.
/// Успешный бросок → TrackPoint (время + закодированный payload + клетка/гекс)
/// добавляется в конец цепочки этого существа (TrackRegistry.Append, ключ = GetInstanceID()),
/// визуал — отдельная TrackMark через TrackFactory.Spawn.
/// Работает только в зоне игрока (его гекс + соседние, TrackHexCulling); вне зоны — игнор.
/// Не спавнит cue Investigate — только метки маршрута в TrackRegistry.
/// </summary>
public class TrailSpawner : MonoBehaviour
{
    [Header("Источник метки")]
    public TrackKind.Source source = TrackKind.Source.Unknown;

    [Header("Сэмплинг")]
    [Tooltip("Метры между бросками (клетка часто ~4 м).")]
    public float sampleMeters = 8f;
    [Tooltip("Базовый шанс успеха броска (редко).")]
    [Range(0.01f, 1f)]
    public float baseChance = 0.07f;
    [Tooltip("Мин. горизонтальная скорость, чтобы копить путь (м/с).")]
    public float minMoveSpeed = 0.35f;

    [Header("Заметность")]
    [Tooltip("Если пусто — берём PlayerStealth / NpcPerception.ReadStealth / baseNotice.")]
    public float baseNotice = 1f;
    [Tooltip("Заглушка брони: множитель заметности (>1 = шумнее / заметнее).")]
    public float armorNoticeMult = 1f;
    public PlayerStealth playerStealth;

    [Header("Карта")]
    public MapGrid mapGrid;
    [Tooltip("Стоимость клетки 1 = норма; выше → хуже проходимость → выше шанс.")]
    public float costSoftMax = 3f;

    [Header("Взаимодействие с окружением")]
    [Tooltip("След — редкое взаимодействие с окружением: полный шанс только на трудной клетке (стоимость > 1, кусты / корни), у дерева или в укрытии.")]
    public bool requireEnvironmentInteraction = true;
    [Tooltip("Множитель шанса на открытой ровной земле (0 — следов на равнине нет).")]
    [Range(0f, 1f)]
    public float openGroundChanceMult = 0.12f;

    [Header("Сила метки")]
    public float strengthFromNotice = 0.55f;
    public float strengthNoise = 0.15f;

    [Header("Цепочка")]
    [Tooltip("Время жизни одной точки цепочки (с). Хвост старше — срезается. ≤0 — следы живут до конца сессии.")]
    public float pointLifetimeSeconds = 0f;
    [Tooltip("Страховочный лимит точек в цепочке (0 = без лимита). Лишнее режется с хвоста.")]
    public int maxChainPoints = 0;
    [Tooltip("Разрыв цепочки, если от прошлой точки дальше этого (м).")]
    public float chainBreakDistance = 60f;

    [Header("Зона игрока")]
    [Tooltip("Обрабатывать только в гексе игрока и соседних (TrackHexCulling).")]
    public bool onlyNearPlayerHex = true;

    [Header("Родитель спавна")]
    public Transform spawnParent;

    float _accum;
    Vector3 _lastPos;
    bool _hasLast;
    bool _breakPending = true;
    bool _hasLastPoint;
    Vector3 _lastPointPos;

    /// <summary>Ключ цепочки этого существа.</summary>
    public int ChainOwnerId => gameObject.GetInstanceID();

    /// <summary>Сейчас в зоне игрока (обрабатывается)?</summary>
    public bool InActiveArea { get; private set; }

    void Awake()
    {
        if (playerStealth == null)
            playerStealth = GetComponent<PlayerStealth>();
        EnsureMapGrid();
        AutoSource();
    }

    void Start()
    {
        EnsureMapGrid();
        _lastPos = transform.position;
        _hasLast = true;
    }

    void AutoSource()
    {
        if (source != TrackKind.Source.Unknown) return;
        if (GetComponent<PlayerMovement3D>() != null || GetComponent<PlayerStealth>() != null)
            source = TrackKind.Source.Player;
        else if (GetComponent<NpcPerception>() != null || GetComponent<WerewolfLocomotion>() != null)
            source = TrackKind.Source.Wolf;
    }

    public void EnsureMapGrid()
    {
        if (mapGrid != null && mapGrid.IsReady) return;
        if (mapGrid != null && !mapGrid) mapGrid = null;
        var found = FindObjectOfType<MapGrid>();
        if (found != null) mapGrid = found;
    }

    void Update()
    {
        if (!_hasLast)
        {
            _lastPos = transform.position;
            _hasLast = true;
            return;
        }

        Vector3 pos = transform.position;
        Vector3 delta = pos - _lastPos;
        delta.y = 0f;
        float dist = delta.magnitude;
        _lastPos = pos;

        // Только гекс игрока + соседи; остальных игнорируем (и не копим путь)
        InActiveArea = !onlyNearPlayerHex || TrackHexCulling.IsInActiveArea(pos);
        if (!InActiveArea)
        {
            _accum = 0f;
            _breakPending = true; // по возвращении — новый отрезок цепочки
            return;
        }

        if (dist < 0.0001f) return;
        // Отсечь телепорты / спавн
        if (dist > sampleMeters * 4f) { _breakPending = true; return; }

        float speed = dist / Mathf.Max(Time.deltaTime, 0.0001f);
        if (speed < minMoveSpeed) return;

        _accum += dist;
        float step = Mathf.Max(0.5f, sampleMeters);
        while (_accum >= step)
        {
            _accum -= step;
            TryLeaveMark(pos, delta.normalized);
        }
    }

    void TryLeaveMark(Vector3 at, Vector3 moveDir)
    {
        EnsureMapGrid();

        float notice = ResolveNoticeability();
        float terrain = TerrainFactor(at);
        float chance = notice * terrain * baseChance * Mathf.Max(0.05f, armorNoticeMult);
        // Открытая земля — лишь редкий запасной шанс; основная причина следа — окружение
        if (requireEnvironmentInteraction && !IsEnvironmentInteraction(at))
            chance *= Mathf.Clamp01(openGroundChanceMult);
        chance = Mathf.Clamp01(chance);

        if (Random.value > chance) return;

        var interaction = RollInteraction(terrain);
        float strength = Mathf.Clamp01(notice * strengthFromNotice + Random.Range(0f, strengthNoise));

        bool hasCell = false;
        int cx = 0, cz = 0;
        if (mapGrid != null && mapGrid.IsReady)
        {
            mapGrid.WorldToCell(at, out cx, out cz);
            hasCell = true;
        }

        Vector3 facing = moveDir;
        facing.y = 0f;
        if (facing.sqrMagnitude < 0.0001f)
        {
            facing = transform.forward;
            facing.y = 0f;
        }

        var point = new TrackPoint(
            source,
            interaction,
            strength,
            at,
            facing.sqrMagnitude > 0.0001f ? facing.normalized : Vector3.forward,
            hasCell,
            cx,
            cz);
        point.spawnedAt = Time.time;
        point.ownerId = ChainOwnerId;
        if (TrackHexCulling.TryWorldToHex(at, out int hq, out int hr))
            point.SetHex(hq, hr);

        bool farFromLast = _hasLastPoint && FlatDist(_lastPointPos, at) > Mathf.Max(sampleMeters, chainBreakDistance);
        point.SetBreakBefore(_breakPending || farFromLast);

        // Визуал без изменений — отдельная метка
        var mark = TrackFactory.Spawn(point, spawnParent);

        // Логика — в конец цепочки этого существа
        var chain = TrackRegistry.GetOrCreateChain(ChainOwnerId, source);
        chain.pointLifetimeSeconds = pointLifetimeSeconds;
        chain.maxPoints = maxChainPoints;
        TrackRegistry.Append(point, mark);

        _breakPending = false;
        _hasLastPoint = true;
        _lastPointPos = at;
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    float ResolveNoticeability()
    {
        if (playerStealth == null)
            playerStealth = GetComponent<PlayerStealth>();

        if (playerStealth != null)
            return Mathf.Max(0.05f, playerStealth.Noticeability);

        // Попытка через тот же хук, что NpcPerception (рефлексия PlayerStealth)
        NpcPerception.ReadStealth(transform, out float notice, out _);
        if (GetComponent<PlayerStealth>() != null)
            return Mathf.Max(0.05f, notice);

        // Волк / гуманоид без PlayerStealth — сериализованная база
        return Mathf.Max(0.05f, baseNotice);
    }

    float TerrainFactor(Vector3 world)
    {
        if (mapGrid == null || !mapGrid.IsReady) return 1f;
        mapGrid.WorldToCell(world, out int cx, out int cz);
        float cost = mapGrid.GetCost(cx, cz);
        // 1 = норма; выше cost → выше шанс (кусты / топь)
        float t = Mathf.Clamp(cost, 0.5f, Mathf.Max(1f, costSoftMax));
        return t;
    }

    /// <summary>Клетка — взаимодействие с окружением: труднопроходимая (cost > 1), дерево / ствол или укрытие.</summary>
    bool IsEnvironmentInteraction(Vector3 world)
    {
        if (mapGrid == null || !mapGrid.IsReady) return false;
        mapGrid.WorldToCell(world, out int cx, out int cz);
        if (mapGrid.GetCost(cx, cz) > 1.01f) return true;
        var flags = mapGrid.GetFlags(cx, cz);
        if ((flags & (MapGrid.OccupancyFlags.Tree | MapGrid.OccupancyFlags.TreeTrunk)) != 0) return true;
        return mapGrid.HasSightCover(cx, cz);
    }

    static TrackKind.Interaction RollInteraction(float terrainFactor)
    {
        float r = Random.value;
        if (terrainFactor >= 1.6f)
        {
            // Плохая проходимость — чаще Flatten / Break
            if (r < 0.45f) return TrackKind.Interaction.Flatten;
            if (r < 0.8f) return TrackKind.Interaction.Break;
            return TrackKind.Interaction.Drop;
        }
        if (r < 0.5f) return TrackKind.Interaction.Flatten;
        if (r < 0.75f) return TrackKind.Interaction.Drop;
        return TrackKind.Interaction.Break;
    }
}
