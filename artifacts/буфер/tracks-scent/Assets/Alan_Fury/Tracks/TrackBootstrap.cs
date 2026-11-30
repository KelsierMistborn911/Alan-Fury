using UnityEngine;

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

    [Header("Повтор")]
    [Tooltip("Повторный поиск волков (спавн стаи позже старта).")]
    public float refreshSeconds = 2.5f;

    [Header("Очистка хвостов цепочек")]
    [Tooltip("Как часто срезать истёкшие точки с хвостов цепочек (с).")]
    public float cleanupInterval = 1f;
    [Tooltip("Время жизни точки по умолчанию (с), если TrailSpawner не задал своё.")]
    public float defaultPointLifetime = 110f;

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
    }

    void Start()
    {
        ApplyAll();
        _nextRefresh = Time.time + refreshSeconds;
    }

    void Update()
    {
        TrackRegistry.DefaultPointLifetime = Mathf.Max(1f, defaultPointLifetime);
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
    }

    void AttachPlayer()
    {
        var player = FindObjectOfType<PlayerMovement3D>();
        if (player == null) return;

        var trail = player.GetComponent<TrailSpawner>();
        if (trail == null)
            trail = player.gameObject.AddComponent<TrailSpawner>();
        trail.source = TrackKind.Source.Player;
        if (trail.pointLifetimeSeconds <= 0f)
            trail.pointLifetimeSeconds = defaultPointLifetime;
        if (trail.playerStealth == null)
            trail.playerStealth = player.GetComponent<PlayerStealth>();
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
