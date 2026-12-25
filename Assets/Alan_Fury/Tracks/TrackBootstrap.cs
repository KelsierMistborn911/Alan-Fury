using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Автоподключение TrailSpawner / WolfTrackSensor в Play Mode без правок префабов.
/// Повесь один экземпляр на пустой GO сцены (или на Map), либо дождись runtime Create.
/// Также тикает очистку хвостов цепочек следов (TrackRegistry.TickCleanup) — отдельный объект не нужен.
/// </summary>
public class TrackBootstrap : MonoBehaviour
{
    [Header("Кого цеплять")]
    public bool attachPlayerTrail = true;
    public bool attachWolfTrail = true;
    public bool attachWolfSensor = true;
    [Tooltip("Вешать TrailSpawner (Source.Deer) на оленей (DeerBrain).")]
    public bool attachDeerTrail = true;

    [Header("Повтор")]
    [Tooltip("Повторный поиск волков (спавн стаи позже старта).")]
    public float refreshSeconds = 2.5f;

    [Header("Очистка хвостов цепочек")]
    [Tooltip("Как часто срезать истёкшие точки с хвостов цепочек (с).")]
    public float cleanupInterval = 1f;
    [Tooltip("Время жизни точки по умолчанию (с), если TrailSpawner не задал своё. ≤0 — следы живут до конца сессии.")]
    public float defaultPointLifetime = 0f;

    [Header("Зона игрока (гекс + соседи)")]
    [Tooltip("Радиус в гексах LocationStream (1 = свой + 6 соседних).")]
    public int hexRadius = 1;
    [Tooltip("Fallback без LocationStream: радиус в клетках MapGrid по Чебышёву (1 = 3×3).")]
    public int gridRadius = 1;

    [Header("Создать себя, если нет на сцене")]
    public bool autoEnsureSingleton = true;

    static TrackBootstrap _instance;
    float _nextRefresh;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoSpawn()
    {
        if (FindObjectOfType<TrackBootstrap>() != null) return;
        var go = new GameObject("TrackBootstrap");
        go.AddComponent<TrackBootstrap>();
    }

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        // Пережить смену сцены, чтобы снова подключить игрока / волков / оленей
        DontDestroyOnLoad(gameObject);
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDestroy()
    {
        if (_instance != this) return;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        _instance = null;
    }

    /// <summary>
    /// Смена сцены (Single): старые метки уничтожены вместе со сценой — чистим статические
    /// реестр и корень фабрики, чтобы не тащить следы прошлой сцены, и заново ищем существ.
    /// </summary>
    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        TrackRegistry.ClearSession();
        TrackFactory.ResetRoot();
        _nextRefresh = Time.time + refreshSeconds;
        ApplyAll();
    }

    void Start()
    {
        ApplyAll();
        _nextRefresh = Time.time + refreshSeconds;
    }

    void Update()
    {
        TrackRegistry.DefaultPointLifetime = Mathf.Max(0f, defaultPointLifetime);
        TrackHexCulling.hexRadius = Mathf.Max(0, hexRadius);
        TrackHexCulling.gridRadius = Mathf.Max(0, gridRadius);

        // Хвосты цепочек: только истёкшие точки, частота ограничена
        TrackRegistry.TickCleanup(Time.time, cleanupInterval);

        if (refreshSeconds <= 0f) return;
        if (Time.time < _nextRefresh) return;
        _nextRefresh = Time.time + refreshSeconds;
        ApplyAll();
    }

    public void ApplyAll()
    {
        if (attachPlayerTrail)
            AttachPlayer();
        if (attachWolfTrail || attachWolfSensor)
            AttachWolves();
        if (attachDeerTrail)
            AttachDeerTrackers();
    }

    void AttachPlayer()
    {
        var player = FindObjectOfType<PlayerMovement3D>();
        if (player == null) return;

        var trail = player.GetComponent<TrailSpawner>();
        if (trail == null)
            trail = player.gameObject.AddComponent<TrailSpawner>();
        trail.source = TrackKind.Source.Player;
        // ≤0 у обоих — следы живут до конца сессии, не подставляем старое время жизни
        if (trail.pointLifetimeSeconds <= 0f && defaultPointLifetime > 0f)
            trail.pointLifetimeSeconds = defaultPointLifetime;
        if (trail.playerStealth == null)
            trail.playerStealth = player.GetComponent<PlayerStealth>();
    }

    /// <summary>
    /// Олени: вешаем TrailSpawner с Source.Deer на все живые DeerBrain.
    /// Код оленей не меняется; если оленей на сцене нет — просто ничего не делает.
    /// </summary>
    void AttachDeerTrackers()
    {
        var deer = FindObjectsOfType<DeerBrain>();
        for (int i = 0; i < deer.Length; i++)
        {
            if (deer[i] == null) continue;
            RegisterDeer(deer[i].gameObject);
        }
    }

    /// <summary>Подключить следы оленя к конкретному объекту (можно звать извне после спавна).</summary>
    public static void RegisterDeer(GameObject go)
    {
        if (go == null) return;
        var trail = go.GetComponent<TrailSpawner>();
        if (trail == null)
            trail = go.AddComponent<TrailSpawner>();
        trail.source = TrackKind.Source.Deer;
    }

    void AttachWolves()
    {
        var percep = FindObjectsOfType<NpcPerception>();
        for (int i = 0; i < percep.Length; i++)
        {
            var p = percep[i];
            if (p == null) continue;
            if (p.profile != NpcPerception.Profile.Wolf &&
                p.GetComponent<WerewolfLocomotion>() == null)
                continue;

            if (attachWolfTrail)
            {
                var trail = p.GetComponent<TrailSpawner>();
                if (trail == null)
                    trail = p.gameObject.AddComponent<TrailSpawner>();
                trail.source = TrackKind.Source.Wolf;
                trail.baseNotice = 0.9f;
            }

            if (attachWolfSensor)
            {
                var sensor = p.GetComponent<WolfTrackSensor>();
                if (sensor == null)
                    sensor = p.gameObject.AddComponent<WolfTrackSensor>();
                if (sensor.perception == null)
                    sensor.perception = p;
            }
        }
    }
}
