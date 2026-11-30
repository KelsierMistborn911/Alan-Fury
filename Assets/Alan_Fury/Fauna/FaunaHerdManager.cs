using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сцена-синглтон фауны (первое оленье стадо).
/// Ждёт Pathfinder.IsReady → строит тропы Road → спавнит herdSize оленей на старте сессии.
/// Охота волков: stub NotifyHuntNearby + AudioClip.
/// Второе стадо позже — НЕ этот слайс.
/// </summary>
public class FaunaHerdManager : MonoBehaviour
{
    public static FaunaHerdManager Instance { get; private set; }

    [Header("Навигация / карта")]
    [Tooltip("Общий Pathfinder. Пусто — FindObjectOfType один раз.")]
    public Pathfinder pathfinder;
    [Tooltip("MapGrid для штампа троп. Пусто — с pathfinder / FindObjectOfType.")]
    public MapGrid mapGrid;
    [Tooltip("Сеть троп. Пусто — GetComponent / создадим на этом GO.")]
    public DeerTrailNetwork trails;

    [Header("Спавн стада")]
    [Tooltip("Префаб оленя (Deer_001 или вариант с CC+Animator). На нём после спавна добавятся Brain/Loco/Perception.")]
    public GameObject deerPrefab;
    [Tooltip("Размер стада на старте сессии (3–5).")]
    [Range(3, 5)] public int herdSize = 4;
    [Tooltip("Радиус разброса спавна вокруг первой точки выпаса (м).")]
    public float spawnRadius = 6f;
    [Tooltip("Автоспавн одного стада после готовности Pathfinder.")]
    public bool spawnOnStart = true;
    [Tooltip("Таймаут ожидания Pathfinder (сек). 0 = без лимита.")]
    public float pathfinderWaitTimeout = 120f;

    [Header("Охота (stub)")]
    [Tooltip("Звук охоты волков на оленей (опционально).")]
    public AudioClip huntSound;
    [Tooltip("Громкость stub-звука охоты.")]
    [Range(0f, 1f)] public float huntVolume = 0.7f;
    [Tooltip("Минимальный интервал между воспроизведениями охоты (сек).")]
    public float huntCooldown = 8f;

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
        if (_lookedUp && pathfinder != null && trails != null) return;
        _lookedUp = true;

        if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
        if (mapGrid == null)
        {
            if (pathfinder != null) mapGrid = pathfinder.mapGrid;
            if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
        }
        if (trails == null) trails = GetComponent<DeerTrailNetwork>();
        if (trails == null) trails = gameObject.AddComponent<DeerTrailNetwork>();
        trails.mapGrid = mapGrid;
        trails.pathfinder = pathfinder;
        if (trails.heightSource == null && pathfinder != null)
            trails.heightSource = pathfinder.heightSource;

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

    IEnumerator CoBootstrapAndSpawn()
    {
        EnsureRefs();
        float waited = 0f;
        while (pathfinder == null || !pathfinder.IsReady)
        {
            if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
            waited += Time.deltaTime;
            if (pathfinderWaitTimeout > 0f && waited >= pathfinderWaitTimeout)
            {
                Debug.LogWarning("[FaunaHerdManager] Pathfinder так и не стал IsReady — стадо не заспавнено.");
                yield break;
            }
            yield return null;
        }

        // Дать MapGrid догнать, если Pathfinder уже ready.
        if (mapGrid == null || !mapGrid.IsReady)
        {
            float gWait = 0f;
            while ((mapGrid == null || !mapGrid.IsReady) && gWait < 30f)
            {
                if (mapGrid == null)
                {
                    if (pathfinder != null) mapGrid = pathfinder.mapGrid;
                    if (mapGrid == null) mapGrid = FindObjectOfType<MapGrid>();
                }
                gWait += Time.deltaTime;
                yield return null;
            }
        }

        trails.mapGrid = mapGrid;
        trails.pathfinder = pathfinder;
        bool ok = trails.Build();
        if (!ok)
            Debug.LogWarning("[FaunaHerdManager] Тропы построены частично или не построены — спавним всё равно.");

        SpawnHerd();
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

        // Капсулы по умолчанию / когда префаб не назначен — не abort'им видимость.
        bool useCapsules = useDebugCapsules || deerPrefab == null;

        Vector3 center;
        if (trails == null || trails.GrazeCount == 0)
        {
            center = Vector3.zero;
            if (pathfinder != null && pathfinder.IsReady)
            {
                Vector3 snap = pathfinder.NearestWalkableWorld(Vector3.zero, out bool found);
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
        for (int i = 0; i < count; i++)
        {
            Vector2 disk = Random.insideUnitCircle * spawnRadius;
            Vector3 pos = center + new Vector3(disk.x, 0f, disk.y);
            if (trails != null)
                pos.y = trails.SampleY(pos);
            if (pathfinder != null && pathfinder.IsReady && pathfinder.ContainsWorld(pos))
            {
                Vector3 snap = pathfinder.NearestWalkableWorld(pos, out bool found);
                if (found) pos = snap;
            }

            Quaternion rot = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            GameObject go;
            if (useCapsules)
            {
                go = CreateDebugDeerCapsule("Deer_" + i, pos, rot);
            }
            else
            {
                go = Instantiate(deerPrefab, pos, rot);
                go.name = "Deer_" + i;
            }

            DeerLocomotion loco = go.GetComponent<DeerLocomotion>();
            if (loco == null) loco = go.AddComponent<DeerLocomotion>();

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
            string mode = useCapsules ? "debug-капсулы" : "prefab";
            int grazeN = trails != null ? trails.GrazeCount : 0;
            int wpN = trails != null ? trails.WaypointCount : 0;
            Debug.Log($"[FaunaHerdManager] Стадо {count} ({mode}) у {center}, точек выпаса={grazeN}, wp={wpN}.");
        }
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

        // Visual child: Unity capsule mesh is ~2 tall, radius ~0.5, centered at origin.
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
    /// Stub охоты: волки (или дизайн позже) зовут, когда бьют оленей рядом.
    /// Игрок слышит huntSound с позиции huntOrigin.
    /// </summary>
    public void NotifyHuntNearby(Vector3 huntOrigin)
    {
        if (Time.time - _lastHuntTime < huntCooldown) return;
        _lastHuntTime = Time.time;

        EnsureRefs();
        if (huntSound == null)
        {
            if (logLifecycle)
                Debug.Log($"[FaunaHerdManager] NotifyHuntNearby @ {huntOrigin} (huntSound не назначен — stub).");
            return;
        }

        if (_huntSource != null)
        {
            _huntSource.transform.position = huntOrigin;
            // AudioSource на менеджере: PlayOneShot без 3D-позиции источника.
            // Для позиционного звука — временный PlayClipAtPoint.
        }
        AudioSource.PlayClipAtPoint(huntSound, huntOrigin, huntVolume);
        if (logLifecycle)
            Debug.Log($"[FaunaHerdManager] Hunt sound @ {huntOrigin}");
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

    /// <summary>Ручная кнопка из контекстного меню / тестов.</summary>
    [ContextMenu("Spawn Herd Now")]
    void ContextSpawn()
    {
        _spawned = false;
        if (trails != null && !trails.IsBuilt) trails.Build();
        SpawnHerd();
    }
}
