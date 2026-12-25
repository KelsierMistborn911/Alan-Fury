using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сцена-синглтон фауны (первое оленье стадо).
/// Поддерживает как гекс-стрим (LocationStream + MapGrid.Streaming), так и классический Pathfinder.
/// Строит тропы Road + визуальную тропу → спавнит herdSize оленей (префаб с безопасным fallback на капсулы).
/// Охота волков: NotifyHuntNearby + AudioClip + DeerWolfHuntStub.
/// </summary>
public class FaunaHerdManager : MonoBehaviour
{
    public static FaunaHerdManager Instance { get; private set; }

    [Header("Навигация / карта")]
    [Tooltip("Общий Pathfinder. Пусто — FindObjectOfType один раз.")]
    public Pathfinder pathfinder;
    [Tooltip("MapGrid для штампа троп. Пусто — с pathfinder / FindObjectOfType.")]
    public MapGrid mapGrid;
    [Tooltip("Стрим мира (hex). Пусто — FindObjectOfType.")]
    public LocationStream locationStream;
    [Tooltip("Сеть троп. Пусто — GetComponent / создадим на этом GO.")]
    public DeerTrailNetwork trails;
    [Tooltip("Наблюдатель охоты волков на оленей (stub). Пусто — создадим на этом GO.")]
    public DeerWolfHuntStub wolfHuntStub;

    [Header("Спавн стада")]
    [Tooltip("Префаб оленя (Deer_001 или вариант с CC+Animator). На нём после спавна добавятся Brain/Loco/Perception.")]
    public GameObject deerPrefab;
    [Tooltip("Размер стада на старте сессии (3–5).")]
    [Range(3, 5)] public int herdSize = 4;
    [Tooltip("Радиус разброса спавна вокруг первой точки выпаса (м).")]
    public float spawnRadius = 6f;
    [Tooltip("Автоспавн одного стада после готовности карты.")]
    public bool spawnOnStart = true;
    [Tooltip("Таймаут ожидания готовности карты (сек). 0 = без лимита.")]
    public float pathfinderWaitTimeout = 120f;

    [Header("Охота (stub)")]
    [Tooltip("Звук охоты волков на оленей (опционально).")]
    public AudioClip huntSound;
    [Tooltip("Громкость stub-звука охоты.")]
    [Range(0f, 1f)] public float huntVolume = 0.7f;
    [Tooltip("Минимальный интервал между воспроизведениями охоты (сек).")]
    public float huntCooldown = 8f;
    [Tooltip("Радиус оповещения стада при охоте волка рядом (м).")]
    public float huntAlertRadius = 45f;

    [Header("Отладка")]
    public bool logLifecycle = true;

    [Header("Отладка визуала")]
    [Tooltip("TRUE — спавнить яркие капсулы вместо deerPrefab (видно без префаба/аниматора).")]
    public bool useDebugCapsules = true;
    [Tooltip("Высота debug-капсулы (м).")]
    public float capsuleHeight = 2.2f;
    [Tooltip("Радиус debug-капсулы (м).")]
    public float capsuleRadius = 0.55f;
    [Tooltip("Яркий цвет капсулы (magenta / neon).")]
    public Color capsuleColor = new Color(1f, 0.15f, 0.85f, 1f);

    readonly List<DeerBrain> _herd = new List<DeerBrain>(8);
    AudioSource _huntSource;
    float _lastHuntTime = -999f;
    bool _spawned;
    bool _lookedUp;

    public IReadOnlyList<DeerBrain> Herd => _herd;
    public int AliveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _herd.Count; i++)
                if (_herd[i] != null) n++;
            return n;
        }
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("[FaunaHerdManager] Дубликат — уничтожаем этот компонент.");
            Destroy(this);
            return;
        }
        Instance = this;
        EnsureRefs();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        if (spawnOnStart)
            StartCoroutine(CoBootstrapAndSpawn());
    }

    public void EnsureRefs()
    {
        if (_lookedUp && mapGrid != null && trails != null && wolfHuntStub != null) return;
        _lookedUp = true;

        if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
        if (locationStream == null) locationStream = FindObjectOfType<LocationStream>();
        if (mapGrid == null)
        {
            if (pathfinder != null) mapGrid = pathfinder.mapGrid;
            if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        }
        if (trails == null) trails = GetComponent<DeerTrailNetwork>();
        if (trails == null) trails = gameObject.AddComponent<DeerTrailNetwork>();
        trails.mapGrid = mapGrid;
        trails.pathfinder = pathfinder;
        trails.locationStream = locationStream;
        if (trails.heightSource == null && pathfinder != null)
            trails.heightSource = pathfinder.heightSource;

        if (wolfHuntStub == null) wolfHuntStub = GetComponent<DeerWolfHuntStub>();
        if (wolfHuntStub == null) wolfHuntStub = gameObject.AddComponent<DeerWolfHuntStub>();
        wolfHuntStub.herd = this;

        if (_huntSource == null)
        {
            _huntSource = GetComponent<AudioSource>();
            if (_huntSource == null) _huntSource = gameObject.AddComponent<AudioSource>();
            _huntSource.playOnAwake = false;
            _huntSource.spatialBlend = 1f;
            _huntSource.rolloffMode = AudioRolloffMode.Linear;
            _huntSource.maxDistance = 80f;
        }
    }

    bool IsWorldReadyForSpawn()
    {
        if (mapGrid == null)
        {
            if (pathfinder != null) mapGrid = pathfinder.mapGrid;
            if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        }
        if (locationStream == null) locationStream = FindObjectOfType<LocationStream>();
        if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();

        // Гекс-стрим: Pathfinder не строится — достаточно готовности MapGrid.
        bool streamMode = (locationStream != null && locationStream.driveWorld)
                          || (mapGrid != null && mapGrid.Streaming);
        if (streamMode)
            return mapGrid != null && mapGrid.IsReady;

        // Классический режим: ждём Pathfinder + MapGrid, либо хотя бы готовые HeightMap + MapGrid.
        if (pathfinder != null && pathfinder.IsReady && mapGrid != null && mapGrid.IsReady)
            return true;

        if (mapGrid != null && mapGrid.IsReady
            && mapGrid.heightSource != null && mapGrid.heightSource.isGenerated)
            return true;

        return false;
    }

    IEnumerator CoBootstrapAndSpawn()
    {
        EnsureRefs();
        float waited = 0f;
        while (!IsWorldReadyForSpawn())
        {
            waited += Time.deltaTime;
            if (pathfinderWaitTimeout > 0f && waited >= pathfinderWaitTimeout)
            {
                Debug.LogWarning("[FaunaHerdManager] Карта/MapGrid так и не стали готовы — стадо не заспавнено.");
                yield break;
            }
            yield return null;
        }

        // Дать стриму один кадр на первичное наполнение окна.
        yield return null;

        trails.mapGrid = mapGrid;
        trails.pathfinder = pathfinder;
        trails.locationStream = locationStream;
        bool ok = trails.Build();
        if (!ok)
            Debug.LogWarning("[FaunaHerdManager] Тропы построены частично или не построены — спавним всё равно.");

        SpawnHerd();
    }

    /// <summary>Удалить текущих оленей стада (для чистого респавна из контекстного меню).</summary>
    public void ClearHerd()
    {
        for (int i = 0; i < _herd.Count; i++)
        {
            if (_herd[i] != null)
                Destroy(_herd[i].gameObject);
        }
        _herd.Clear();
        _spawned = false;
    }

    /// <summary>Спавн одного стада (сессия). Повторный вызов игнорируется в этом слайсе.</summary>
    public void SpawnHerd()
    {
        if (_spawned)
        {
            if (logLifecycle)
                Debug.LogWarning("[FaunaHerdManager] Стадо уже заспавнено (второе стадо — не этот слайс).");
            return;
        }
        EnsureRefs();

        bool wantCapsules = useDebugCapsules || deerPrefab == null;
        bool pfReady = pathfinder != null && pathfinder.IsReady;

        Vector3 center;
        if (trails == null || trails.GrazeCount == 0)
        {
            center = ResolveFallbackSpawnCenter();
            if (pfReady && pathfinder.ContainsWorld(center))
            {
                Vector3 snap = pathfinder.NearestWalkableWorld(center, out bool found);
                if (found) center = snap;
            }
            if (trails != null)
                center.y = trails.SampleY(center);
            Debug.LogWarning($"[FaunaHerdManager] Нет точек выпаса — fallback center={center}, спавним всё равно.");
        }
        else
        {
            center = trails.GetGraze(0);
        }

        int count = Mathf.Clamp(herdSize, 3, 5);
        int capsuleFallbackCount = 0;
        for (int i = 0; i < count; i++)
        {
            Vector2 disk = Random.insideUnitCircle * spawnRadius;
            Vector3 pos = center + new Vector3(disk.x, 0f, disk.y);
            if (pfReady && pathfinder.ContainsWorld(pos))
            {
                Vector3 snap = pathfinder.NearestWalkableWorld(pos, out bool found);
                if (found) pos = snap;
            }
            if (trails != null)
                pos.y = trails.SampleY(pos);

            Quaternion rot = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            GameObject go;
            if (wantCapsules)
            {
                go = CreateDebugDeerCapsule("Deer_" + i, pos, rot);
            }
            else
            {
                go = Instantiate(deerPrefab, pos, rot);
                go.name = "Deer_" + i;
                if (!IsPrefabInstanceHealthy(go))
                {
                    Debug.LogWarning($"[FaunaHerdManager] Префаб '{deerPrefab.name}' содержит missing script или не имеет видимого Renderer — fallback на debug-капсулу.");
                    Destroy(go);
                    go = CreateDebugDeerCapsule("Deer_" + i, pos, rot);
                    capsuleFallbackCount++;
                }
                else if (go.GetComponent<CharacterController>() == null)
                {
                    CharacterController cc = go.AddComponent<CharacterController>();
                    cc.height = 1.71f;
                    cc.radius = 0.5f;
                    cc.center = new Vector3(0f, 0.88f, 0f);
                }
            }

            DeerLocomotion loco = go.GetComponent<DeerLocomotion>();
            if (loco == null) loco = go.AddComponent<DeerLocomotion>();
            loco.trails = trails;

            DeerPerception perc = go.GetComponent<DeerPerception>();
            if (perc == null) perc = go.AddComponent<DeerPerception>();

            DeerBrain brain = go.GetComponent<DeerBrain>();
            if (brain == null) brain = go.AddComponent<DeerBrain>();

            int graze = (trails != null && trails.GrazeCount > 0) ? (i % trails.GrazeCount) : 0;
            brain.Wire(this, trails, pathfinder, graze);
            _herd.Add(brain);
        }

        _spawned = true;
        if (logLifecycle)
        {
            string mode = wantCapsules
                ? "debug-капсулы"
                : (capsuleFallbackCount > 0 ? $"prefab (fallback капсул: {capsuleFallbackCount})" : "prefab");
            string nav = pfReady ? "Pathfinder" : "HexStream";
            int grazeN = trails != null ? trails.GrazeCount : 0;
            int wpN = trails != null ? trails.WaypointCount : 0;
            Debug.Log($"[FaunaHerdManager] Стадо {count} ({mode}, {nav}) у {center}, точек выпаса={grazeN}, wp={wpN}.");
        }
    }

    Vector3 ResolveFallbackSpawnCenter()
    {
        Transform player = PlayerRegistry.ResolvePrimary();
        if (player != null)
            return player.position + new Vector3(20f, 0f, 20f);
        if (mapGrid != null && mapGrid.IsReady)
            return mapGrid.Origin + new Vector3(mapGrid.Width * mapGrid.TileSize * 0.5f, 0f, mapGrid.Depth * mapGrid.TileSize * 0.5f);
        return Vector3.zero;
    }

    static bool IsPrefabInstanceHealthy(GameObject instance)
    {
        if (instance == null) return false;

        // Проверка на missing scripts на корне и детях.
        Component[] all = instance.GetComponentsInChildren<Component>(true);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] == null)
                return false;
        }

        // Проверка наличия хотя бы одного активного Renderer.
        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(false);
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] != null && renderers[i].enabled)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Яркая debug-капсула: CharacterController + MeshFilter/Renderer, без Animator.
    /// </summary>
    GameObject CreateDebugDeerCapsule(string name, Vector3 pos, Quaternion rot)
    {
        float h = Mathf.Max(0.5f, capsuleHeight);
        float r = Mathf.Max(0.05f, capsuleRadius);

        GameObject go = new GameObject(name);
        go.transform.SetPositionAndRotation(pos, rot);

        CharacterController cc = go.AddComponent<CharacterController>();
        cc.height = h;
        cc.radius = r;
        cc.center = new Vector3(0f, h * 0.5f, 0f);
        cc.skinWidth = 0.08f;
        cc.minMoveDistance = 0.001f;

        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        visual.name = "Visual";
        visual.transform.SetParent(go.transform, false);
        visual.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
        visual.transform.localRotation = Quaternion.identity;
        visual.transform.localScale = new Vector3(r / 0.5f, h / 2f, r / 0.5f);

        CapsuleCollider col = visual.GetComponent<CapsuleCollider>();
        if (col != null) Object.Destroy(col);

        MeshRenderer mr = visual.GetComponent<MeshRenderer>();
        if (mr != null)
        {
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh != null)
            {
                Material mat = new Material(sh);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", capsuleColor);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", capsuleColor);
                mr.sharedMaterial = mat;
            }
            else
            {
                Debug.LogWarning("[FaunaHerdManager] Не найден Unlit/Standard шейдер — капсула без яркого материала.");
            }
        }

        if (logLifecycle)
            Debug.Log($"[FaunaHerdManager] Debug-капсула '{name}' @ {pos} (h={h}, r={r}, color={capsuleColor}).");

        return go;
    }

    /// <summary>
    /// Stub охоты: вызывается DeerWolfHuntStub (или внешним кодом), когда волк рядом со стадом.
    /// Проигрывает huntSound в позиции huntOrigin и оповещает ближайших оленей.
    /// </summary>
    public void NotifyHuntNearby(Vector3 huntOrigin)
    {
        if (Time.time - _lastHuntTime < huntCooldown) return;
        _lastHuntTime = Time.time;

        EnsureRefs();
        AlertHerdOfHunt(huntOrigin);

        if (huntSound == null)
        {
            if (logLifecycle)
                Debug.Log($"[FaunaHerdManager] NotifyHuntNearby @ {huntOrigin} (huntSound не назначен — stub).");
            return;
        }

        if (_huntSource != null)
            _huntSource.transform.position = huntOrigin;
        AudioSource.PlayClipAtPoint(huntSound, huntOrigin, huntVolume);
        if (logLifecycle)
            Debug.Log($"[FaunaHerdManager] Hunt sound @ {huntOrigin}");
    }

    void AlertHerdOfHunt(Vector3 huntOrigin)
    {
        float radSqr = huntAlertRadius * huntAlertRadius;
        for (int i = 0; i < _herd.Count; i++)
        {
            DeerBrain b = _herd[i];
            if (b == null || b.perception == null) continue;
            Vector3 d = b.transform.position - huntOrigin;
            d.y = 0f;
            if (d.sqrMagnitude <= radSqr)
                b.perception.NotifyExternalThreat(huntOrigin, DeerPerception.ThreatLevel.Flee, 3.5f);
        }
    }

    public void NotifyDeerDespawned(DeerBrain brain)
    {
        if (brain == null) return;
        _herd.Remove(brain);
        if (logLifecycle)
            Debug.Log($"[FaunaHerdManager] Олень ушёл с карты. Осталось {AliveCount}.");
    }

    /// <summary>Центр живого стада (для сплочённости).</summary>
    public bool TryGetHerdCenter(out Vector3 center, out int count)
    {
        center = Vector3.zero;
        count = 0;
        for (int i = 0; i < _herd.Count; i++)
        {
            DeerBrain b = _herd[i];
            if (b == null) continue;
            center += b.transform.position;
            count++;
        }
        if (count == 0) return false;
        center /= count;
        return true;
    }

    /// <summary>Ручная кнопка из контекстного меню / тестов (чистит старое стадо перед респавном).</summary>
    [ContextMenu("Spawn Herd Now")]
    void ContextSpawn()
    {
        ClearHerd();
        EnsureRefs();
        if (trails != null && !trails.IsBuilt) trails.Build();
        SpawnHerd();
    }
}
