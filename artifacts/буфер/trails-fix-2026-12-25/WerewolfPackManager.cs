using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Авторитет стаи. Один на уровень (WerewolfPackManager.Instance).
///
/// Обязанности (только это, без заделов на будущее):
///   • Спавнит волков — метод-кнопка SpawnPack() (для теста; вой альфы прикрутим позже).
///   • Держит игрока и список волков (волки регистрируются сами в Awake через Register).
///   • Раздаёт СЛОТЫ атаки по требованиям (здоровье, страх): держатель остаётся в слоте,
///     пока проходит требования — периодической пересборки ролей нет. Ранен или напуган →
///     слот уходит целому. Никто не годится → слот остаётся ПУСТЫМ, стая давит меньшим числом.
///   • Две цели: Акер и Скамиус. Волки в контакте делятся между ними (_targetOf), на каждую —
///     до maxAttackersPerTarget атакующих, остальные кружат. Атака — только после circleBeforeAttack
///     секунд кружения с момента, как кольцо собралось, или сразу, если жертва напала первой (ProvokedByPrey).
///   • Orbit-слот (обход со спины) выключен по умолчанию (useOrbitSlot): все атакующие бьют спереди.
///   • Держит ОДИН токен фронт-атаки: фронтовики бьют по очереди, чтобы не попасть друг в друга.
///   • Считает расталкивание для всей стаи одним проходом (SeparationFor) — волкам не нужен
///     свой Physics.OverlapSphere каждый кадр.
///
/// Чего менеджер НЕ делает (важно для будущей сети):
///   • Не двигает волков и не лезет в их компоненты — только выдаёт роль/признак/токен.
///   • Точку подхода волк считает сам в WerewolfAttackBrain.
///
/// Мозг волка обязан предоставить интерфейс IPackAgent (см. ниже).
/// </summary>
public class WerewolfPackManager : MonoBehaviour
{
    public static WerewolfPackManager Instance { get; private set; }

    public enum PackRole { Idle, Surround, Attack, Orbit }

    public enum PackPhase { Patrol, Alert, Hunt }

    public enum Occupation { Free, Patrol, Hunter, Retinue }

    public enum PresenceMode { Live, Abstract, Virtual }

    /// <summary>Волк как данные: может жить без GameObject и идти по точкам патруля.</summary>
    [System.Serializable]
    public class VirtualWolf
    {
        public int id;
        public Occupation occupation;
        public int hexIndex;
        public int pointIndex;
        public Vector3 virtualPosition;
        public int status;
        public bool isMaterialized;
        public Transform transform;
        public PresenceMode mode;
    }

    /// <summary>Точка логова. Пусто — ищем WolfDenPoint.</summary>
    public WolfDenPoint den;

    [Header("Занятость стаи")]
    public int patrolSlots = 6;
    public int retinuePeace = 2;
    public float rollCallInterval = 300f;
    public float occupationInterval = 4f;

    [Header("Присутствие")]
    [Tooltip("Запасной радиус, если нет LocationStream. Иначе зона = кольцо чанков террейна.")]
    public float presenceRadius = 100f;
    [Tooltip("Как часто граница зоны пересчитывается (сек). Между проверками круг не двигается.")]
    public float presenceInterval = 6f;
    [Tooltip("Как часто патрульные виртуальные волки сдвигаются по точкам маршрута (сек).")]
    public float virtualAdvanceInterval = 2f;
    [Tooltip("Шанс после полного круга патруля перейти на соседний внешний гекс.")]
    [Range(0f, 1f)] public float virtualHexHopChance = 0.5f;

    /// <summary>Что менеджер требует от мозга волка. Реализует WerewolfAttackBrain.</summary>
    public interface IPackAgent
    {
        Transform Transform { get; }
        bool IsAlive { get; }
        /// <summary>Здоровье 0..1 — по нему слот атаки уходит от раненого к целому.</summary>
        float HealthPercent { get; }
        /// <summary>Страх 0..1 — напуганный не годится в атакующие.</summary>
        float Fear01 { get; }
        void SetRole(PackRole role, bool avoidFront);
        /// <summary>Можно сменить слот: не в хватке и не в середине удара.</summary>
        bool CanRotateRole { get; }
        /// <summary>Держит токен фронта и идёт серия ударов — токен не отбирать посреди серии.</summary>
        bool IsMidSeries { get; }
        /// <summary>Разрешение бить в этот момент (токен фронта). Орбита токен не берёт.</summary>
        void SetAttackToken(bool hasToken);
        /// <summary>Сбить или поднять кураж извне (рана своего рядом).</summary>
        void AddAggression(float delta);
        /// <summary>Стая сорвалась: страх стаи упёрся в потолок — волк получает +panicFearTiers ступеней страха.</summary>
        void OnPackPanic();
    }

    [Header("Игрок (опорная цель стаи)")]
    [Tooltip("Если пусто — nearest / primary из PlayerRegistry.")]
    public Transform player;

    [Header("Навигация")]
    [Tooltip("Общий Pathfinder карты. Раздаётся волкам и точкам призыва. Пусто — GetComponent на этом GO, иначе FindObjectOfType один раз.")]
    public Pathfinder pathfinder;

    [Header("Спавн")]
    [Tooltip("Префаб волка (на нём WerewolfAttackBrain + WerewolfSurroundBrain + WerewolfCombat + локомоция/восприятие).")]
    public GameObject wolfPrefab;
    [Tooltip("Сколько волков рождает один SpawnPack().")]
    public int spawnCount = 12;
    [Tooltip("Радиус кольца спавна вокруг точки спавна (м).")]
    public float spawnRadius = 12f;
    [Tooltip("Точка, вокруг которой спавнятся волки. Пусто — вокруг самого менеджера.")]
    public Transform spawnCenter;

    [Header("Альфа (слот)")]
    [Tooltip("Префаб альфы. Если Alpha Transform пуст — появляется в логове при старте, а не стоит сразу на карте.")]
    public GameObject alphaPrefab;

    [Header("Старшинство")]
    [Tooltip("Глашатай. Пусто — первый волк стаи, который не альфа.")]
    public Transform heraldTransform;
    [Tooltip("Дистанция слияния отрядов (м).")]
    public float squadMergeMeters = 8f;
    [Tooltip("Альфу спалили: игрок видит его ближе (м).")]
    public float alphaBurnDistance = 25f;
    [Tooltip("Альфу спалили: столько секунд взаимного зрения.")]
    public float alphaBurnSeconds = 10f;

    [Header("Вой (авто-спавн)")]
    [Tooltip("Если true — через howlDelay после старта автоматически вызывается SpawnPack(). Обычно false: призыв идёт с объекта WolfSummonPoint.")]
    public bool autoHowlOnStart = false;
    [Tooltip("Через сколько секунд после старта альфа 'воет' и поднимает стаю (разово).")]
    public float howlDelay = 2f;
    [Tooltip("Альфа. Ранг 10 выдаёт менеджер. Пусто — альфы нет, глашатай всё равно назначается.")]
    public Transform alphaTransform;
    [Tooltip("Полуугол веера выхода из-за альфы (град). 40 = узкий веер 'выбегают из-за неё'.")]
    public float spawnArcHalfAngle = 40f;
    [Tooltip("Не ставить волков в деревья: проверка клетки (MapGrid, ствол) и коллайдеров (Trees/Default), занято — ближайшее свободное место.")]
    public bool avoidTreesOnSpawn = true;
    [Tooltip("Насколько далеко искать свободное место для волка, м.")]
    public float treeSearchRadius = 6f;

    [Header("Слоты атаки")]
    [Tooltip("Сколько волков одновременно атакуют ОДНУ цель (Акер и Скамиус — по отдельности). Остальные — Surround.")]
    [UnityEngine.Serialization.FormerlySerializedAs("maxAttackers")]
    public int maxAttackersPerTarget = 3;
    [Tooltip("Старый режим: последний слот Акера — Orbit (обход со спины). Выключен: все атакующие бьют спереди.")]
    public bool useOrbitSlot = false;
    [Tooltip("Как часто проверять требования слотов (сек). Слот меняется только если держатель перестал подходить или освободился — периодической пересортировки нет.")]
    public float slotCheckInterval = 6f;

    [Header("Требования к слоту атаки")]
    [Tooltip("Ниже этого здоровья (0..1) волк отдаёт слот атаки: раненый уходит в окружение, слот забирает целый.")]
    [Range(0f, 1f)] public float attackMinHealth = 0.4f;
    [Tooltip("Выше этого страха (0..1) волк не годится в атакующие. 0.5 = ступень «напуган».")]
    [Range(0f, 1f)] public float attackMaxFear = 0.5f;
    [Tooltip("Насколько ближе к цели должен быть претендент, чтобы отобрать ЗАНЯТЫЙ слот (м). Мешает слоту прыгать между равными.")]
    public float slotStealMargin = 2f;
    [Tooltip("Сколько секунд слот залочен после смены держателя.")]
    public float slotLockTime = 3f;
    [Tooltip("Как долго один волк держит роль обхода (третий слот), прежде чем она уйдёт другому.")]
    public float orbitRoleDuration = 8f;

    [Header("Две цели и кружение перед атакой")]
    [Tooltip("Как часто перераспределять волков между Акером и Скамиусом и проверять кольцо (сек).")]
    public float targetCheckInterval = 0.5f;
    [Tooltip("Через сколько секунд без контакта волк забывает назначенную цель (сек).")]
    public float targetForgetTime = 5f;
    [Tooltip("Сколько секунд кружить, прежде чем отдать слоты атаки (отсчёт — с момента, как кольцо собралось).")]
    public float circleBeforeAttack = 60f;
    [Tooltip("Сколько волков должно стоять в кольце, чтобы оно считалось собранным. Волков в контакте меньше — хватит всех.")]
    public int ringFormedMinWolves = 3;
    [Tooltip("Волк «в кольце», если он ближе к своей цели, чем preferredDistance окружения + этот запас (м).")]
    public float ringFormedSlack = 6f;
    [Tooltip("Через сколько секунд без контакта кружение и «жертва напала» сбрасываются (сек).")]
    public float contactResetTime = 5f;

    [Header("Кольцо окружения")]
    [Tooltip("Доля окружающих, встающих в переднюю дугу со стороны альфы. Остальные — фланги и спина.")]
    [Range(0f, 1f)] public float frontShare = 0.6f;
    [Tooltip("Полуугол передней дуги от оси игрок→альфа (град). 60 = дуга шириной 120.")]
    public float frontArcHalfAngle = 60f;
    [Tooltip("Как часто пара волков хаотично меняется местами между фронтом и флангами (сек).")]
    public float regroupInterval = 6f;
    [Tooltip("Разброс к интервалу обмена (±сек).")]
    public float regroupJitter = 3f;

    [Header("Лог стаи")]
    [Tooltip("Писать в консоль выдачу слотов и причины отказа.")]
    public bool logSlots = true;

    [Header("Токен фронт-атаки")]
    [Tooltip("Как долго один фронтовик держит право удара, прежде чем токен уйдёт другому (сек).")]
    public float frontTokenHold = 1.25f;
    [Tooltip("Если держатель токена посреди серии ударов — токен не отбирается ещё до стольких секунд сверх frontTokenHold.")]
    public float frontTokenMaxExtend = 2.5f;

    [Header("Прыжки стаи")]
    [Tooltip("Минимальный интервал между атакующими прыжками всей стаи (сек).")]
    public float packJumpInterval = 1.2f;

    [Header("Страх стаи")]
    [Tooltip("Потолок страха стаи. Урон по любому волку добавляет столько же страха; сам не затухает.")]
    public float maxPackFear = 500f;
    [Tooltip("Сколько ступеней страха получает каждый волк при срыве стаи (ступень = 25).")]
    public int panicFearTiers = 2;
    [Tooltip("Сколько страха стаи остаётся после срыва. 0.5 = половина, второй срыв наступит вдвое быстрее.")]
    [Range(0f, 1f)] public float packFearAfterPanic = 0.5f;
    [Tooltip("Спад страха стаи вне срыва (ед/сек). Без спада слоты не вернутся после паники.")]
    public float packFearDecayPerSecond = 8f;
    [Tooltip("Ниже этой доли PackFearPercent стая снова может выдавать слоты атаки.")]
    [Range(0f, 1f)] public float packRecoverFearPercent = 0.35f;
    [Tooltip("Минимальная длительность разбега после срыва (сек).")]
    public float packScatterMinDuration = 4f;

    [Header("Территория (семёрка пущи)")]
    [Tooltip("Включить правила территории: снаружи охотники только сталкят, внутри — вой → решение альфы (отогнать / собрать / отпустить). Выкл — как раньше: любой lock = бой.")]
    public bool territoryRules = true;
    [Tooltip("Сколько колец гексов вокруг центра семёрки считается своей территорией. 1 = центр + 6 соседей.")]
    public int territoryRings = 1;
    [Tooltip("Сколько секунд после сигнала (вой Contact) альфа «думает», прежде чем решить. Волки в это время только следят.")]
    public float alphaDecideDelay = 2f;
    [Tooltip("Радиус вокруг игрока, в котором альфа считает своих волков, готовых отгонять (м).")]
    public float gatherRadius = 60f;
    [Tooltip("Если рядом с игроком меньше стольких волков — альфа сначала собирает группу (вой Assemble).")]
    public int driveMinWolves = 3;
    [Tooltip("Сколько секунд идёт сбор группы, потом — отгон.")]
    public float gatherSeconds = 8f;
    [Tooltip("Страх стаи (доля 0..1), при котором альфа отпускает игрока (вой OrderRetreat).")]
    [Range(0f, 1f)] public float letGoFearPercent = 0.6f;
    [Tooltip("Если живых волков (кроме альфы) меньше — альфа отпускает игрока.")]
    public int letGoMinWolves = 2;
    [Tooltip("Сколько секунд после «отпустить» волки не трогают игрока (если он не нападёт).")]
    public float letGoSeconds = 40f;
    [Tooltip("Решение забывается, если ни один волк не видит игрока столько секунд.")]
    public float verdictForgetSeconds = 20f;
    [Tooltip("Отгон: игрок подошёл к волку ближе этого (м) — «давит», начинается полноценный бой.")]
    public float drivePressDistance = 4f;
    [Tooltip("Отгон: игрок дошёл до центрального гекса (логово) — полноценный бой.")]
    public bool fightWhenPlayerAtDen = true;

    [Header("Рана рядом сбивает кураж")]
    [Tooltip("Радиус, в котором соседи видят рану и теряют агрессию (м).")]
    public float woundAggroRadius = 8f;
    [Tooltip("Сколько агрессии снимается за единицу урона. Делится поровну между соседями в радиусе.")]
    public float woundAggroPerDamage = 1f;

    private float _orbitUntil;
    private float _nextJumpAllowed;
    private float _packFear;
    private bool _packScattering;
    private float _scatterUntil;

    /// <summary>Текущий страх стаи (0..maxPackFear).</summary>
    public float PackFear => _packFear;
    public float PackFearPercent => maxPackFear > 0f ? _packFear / maxPackFear : 0f;
    /// <summary>Стая в массовом разбеге — слоты атаки не выдаются, Surround бежит дальше.</summary>
    public bool IsPackScattering => _packScattering;

    /// <summary>Рана у волка: страх стаи += урон. Потолок → срыв всей стаи.</summary>
    public void ReportWound(float damage, Vector3 at, Transform wounded)
    {
        SpreadWoundAggro(damage, at, wounded);

        _packFear = Mathf.Min(maxPackFear, _packFear + damage);
        if (_packFear < maxPackFear) return;

        BeginPackScatter();
    }

    private void BeginPackScatter()
    {
        // Все атакующие → Surround, слоты пустые.
        for (int i = 0; i < _attackSlots.Count; i++)
        {
            if (_attackSlots[i] == null) continue;
            Demote(_attackSlots[i]);
            _attackSlots[i] = null;
            _slotLockedUntil[i] = 0f;
        }

        int panicked = 0;
        for (int i = 0; i < _wolves.Count; i++)
            if (_wolves[i] != null && _wolves[i].IsAlive)
            {
                _wolves[i].OnPackPanic();
                panicked++;
            }

        _packFear = maxPackFear * packFearAfterPanic;
        _packScattering = true;
        _scatterUntil = Time.time + packScatterMinDuration;
        Debug.Log($"[Стая] СРЫВ: {panicked} волков, разбег до {packScatterMinDuration:0.#}с+. Страх стаи {_packFear:0}/{maxPackFear:0}.");
    }

    private void TickPackFear(float dt)
    {
        if (_packFear > 0f && packFearDecayPerSecond > 0f)
            _packFear = Mathf.Max(0f, _packFear - packFearDecayPerSecond * dt);

        if (!_packScattering) return;
        if (Time.time < _scatterUntil) return;
        if (PackFearPercent > packRecoverFearPercent) return;

        _packScattering = false;
        Debug.Log($"[Стая] Сбор: страх стаи {PackFearPercent:0%} ≤ {packRecoverFearPercent:0%}, слоты снова можно выдавать.");
    }

    /// <summary>Рана своего рядом сбивает кураж: урон делится поровну между волками
    /// в радиусе и уходит им в минус к агрессии. Раненый не считается — у него свой страх.</summary>
    private void SpreadWoundAggro(float damage, Vector3 at, Transform wounded)
    {
        if (damage <= 0f || woundAggroPerDamage <= 0f) return;

        _woundNear.Clear();
        float r2 = woundAggroRadius * woundAggroRadius;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || !w.IsAlive || w.Transform == null) continue;
            if (w.Transform == wounded) continue;
            if ((w.Transform.position - at).sqrMagnitude > r2) continue;
            _woundNear.Add(w);
        }
        if (_woundNear.Count == 0) return;

        float share = damage * woundAggroPerDamage / _woundNear.Count;
        for (int i = 0; i < _woundNear.Count; i++) _woundNear[i].AddAggression(-share);
    }

    /// <summary>Буфер соседей для SpreadWoundAggro — чтобы не плодить мусор на каждой ране.</summary>
    private readonly List<IPackAgent> _woundNear = new List<IPackAgent>();

    // ---- состояние ----
    private readonly List<IPackAgent> _wolves = new List<IPackAgent>();
    public IReadOnlyList<IPackAgent> Wolves => _wolves;
    private float _slotTimer;

    // Слоты атаки: держатель + время, до которого слот залочен от перехвата.
    // null в ячейке = слот пуст (никто не прошёл требования — стая давит меньшим числом).
    private readonly List<IPackAgent> _attackSlots = new List<IPackAgent>();
    private readonly List<float> _slotLockedUntil = new List<float>();
    // Слоты идут группами по maxAttackersPerTarget: группа 0 — Акер, группа 1 — Скамиус.

    // Две цели: кто из волков на кого назначен, когда последний раз был в контакте.
    public Transform AkerTarget { get; private set; }
    public Transform SkamiusTarget { get; private set; }
    private readonly Dictionary<IPackAgent, Transform> _targetOf = new Dictionary<IPackAgent, Transform>();
    private readonly Dictionary<IPackAgent, float> _lastContactAt = new Dictionary<IPackAgent, float>();
    private readonly List<IPackAgent> _targetDrop = new List<IPackAgent>();
    private float _targetTimer;

    // Кружение: с какого времени кольцо собрано (0 — нет), жертва напала первой.
    private float _circleSince;
    private float _noContactSince = -1f;
    private bool _preyProvoked;
    private bool _attacksWereOpen;
    /// <summary>Акер или Скамиус напали первыми — атака без ожидания кружения.</summary>
    public bool ProvokedByPrey => _preyProvoked;
    /// <summary>Сколько секунд уже кружат (0 — кольцо ещё не собрано).</summary>
    public float CircleElapsed => _circleSince > 0f ? Time.time - _circleSince : 0f;
    /// <summary>Можно раздавать слоты атаки: жертва напала или кружение длилось circleBeforeAttack.</summary>
    public bool MayStartAttacks => _preyProvoked || (_circleSince > 0f && Time.time - _circleSince >= circleBeforeAttack);

    // Секторы окружения: волк → границы угла в градусах (мировой Atan2(z, x), как в SurroundBrain).
    private readonly Dictionary<Transform, Vector2> _sectors = new Dictionary<Transform, Vector2>();
    private readonly List<IPackAgent> _surrounders = new List<IPackAgent>();
    private readonly List<float> _sectorKeys = new List<float>();
    // Порядок = номер сектора. Держится постоянным между пересчётами, иначе обмен групп
    // откатывался бы следующей же сортировкой по углу.
    private readonly List<IPackAgent> _order = new List<IPackAgent>();
    private float _regroupTimer;

    // Токен фронта: отдельный на каждую цель (0 = Акер, 1 = Скамиус), меняется по таймеру.
    private readonly IPackAgent[] _frontTokenHolders = new IPackAgent[2];
    private readonly float[] _frontTokenUntil = new float[2];

    // Вой: одноразовый авто-спавн через howlDelay после старта.
    private float _howlTimer;
    private bool _howled;
    private PackPhase _phase = PackPhase.Patrol;
    private float _nextOccupation;
    private float _nextPresence;
    private float _nextAbstract;
    private Vector3 _zoneCenter;
    private bool _zoneSet;
    private bool _warnedNoStream;
    private bool _packSpawned;
    private float _nextRollCall;
    private readonly System.Collections.Generic.Dictionary<Transform, Occupation> _job = new System.Collections.Generic.Dictionary<Transform, Occupation>();
    private readonly System.Collections.Generic.Dictionary<Transform, int> _patrolHex = new System.Collections.Generic.Dictionary<Transform, int>();
    private readonly List<VirtualWolf> _virtualWolves = new List<VirtualWolf>();
    private int _nextVirtualId;
    private float _nextVirtualAdvance;
    private readonly List<Transform> _restingPool = new List<Transform>();
    private int _restingFallback;
    private bool _skipVirtualRegister;

    public PackPhase Phase => _phase;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("WerewolfPackManager: на сцене уже есть Instance — этот отключаю.");
            enabled = false;
            return;
        }
        Instance = this;
        if (GetComponent<WerewolfHowl>() == null)
            gameObject.AddComponent<WerewolfHowl>();

        if (FindObjectOfType<EnemyPresenceManager>() == null)
        {
            var go = new GameObject("EnemyPresenceManager");
            go.AddComponent<EnemyPresenceManager>();
        }

        player = PlayerRegistry.ResolvePrimary();
        ResolvePathfinder();
        _howlTimer = howlDelay; // отсчёт до воя стартует со сцены
    }

    void Start()
    {
        // WolfDenPoint ставит себя в своём Start; ждём кадр, чтобы логово уже стояло.
        StartCoroutine(SpawnAlphaWhenReady());

        // Окно статуса стай (F12). Только на менеджере, не на волках.
        if (GetComponent<PackStatusWindow>() == null)
            gameObject.AddComponent<PackStatusWindow>();
    }

    System.Collections.IEnumerator SpawnAlphaWhenReady()
    {
        LocationStream stream = null;
        for (int i = 0; i < 180; i++)
        {
            if (player == null) player = PlayerRegistry.ResolvePrimary();
            if (den == null) den = FindObjectOfType<WolfDenPoint>();
            stream = FindObjectOfType<LocationStream>();
            if (player != null && stream != null) break;
            yield return null;
        }
        if (player == null)
            Debug.LogWarning("WerewolfPackManager: игрок не найден к моменту спавна стаи.");
        if (stream == null)
            Debug.LogWarning("WerewolfPackManager: LocationStream не найден, логово без высоты карты.");
        yield return null;
        yield return new WaitForFixedUpdate();

        Vector3 pos = PlaceDenInHowling(stream);
        if (stream != null)
            pos.y = stream.HeightAtWorld(pos.x, pos.z) + 1.5f;

        SpawnAlphaAt(pos);

        if (wolfPrefab != null && _wolves.Count <= 1)
            SpawnPack();
    }

    Vector3 PlaceDenInHowling(LocationStream stream)
    {
        // центр пущи = центр семёрки (HowlingCenterSmall)
        int q, r;
        HowlingCenterSmall(out q, out r);
        Vector3 center = stream != null
            ? stream.HexToWorld(q, r)
            : DenPoint();
        if (stream != null)
            center.y = stream.HeightAtWorld(center.x, center.z);
        if (den != null)
            den.transform.position = center;
        return center;
    }

    /// <summary>Слот альфы: префаб задан и Alpha Transform пуст — спавнит в логове на земле.</summary>
    [ContextMenu("Spawn Alpha")]
    public void TrySpawnAlpha()
    {
        if (alphaTransform != null) return;
        if (alphaPrefab == null)
        {
            Debug.LogWarning("WerewolfPackManager: alphaPrefab пуст, альфа не появится.");
            return;
        }
        if (den == null) den = FindObjectOfType<WolfDenPoint>();
        Vector3 pos = DenPoint();
        var stream = FindObjectOfType<LocationStream>();
        if (stream != null)
        {
            pos.y = stream.HeightAtWorld(pos.x, pos.z) + 1.5f;
            Physics.SyncTransforms();
        }
        SpawnAlphaAt(pos);
    }

    void SpawnAlphaAt(Vector3 pos)
    {
        if (alphaTransform != null || alphaPrefab == null) return;
        pos = TreeSafe(alphaPrefab, pos);
        var go = Instantiate(alphaPrefab, pos, Quaternion.identity);
        go.name = "Alfa";
        var cc = go.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        go.transform.position = pos;
        alphaTransform = go.transform;
        SyncRanks();
        if (go.GetComponent<WolfDuty>() == null)
            go.AddComponent<WolfDuty>();
        EnsureVirtual(go.transform);
        Debug.Log($"WerewolfPackManager: альфа появился в логове {pos}");
    }

    private void ResolvePathfinder()
    {
        if (pathfinder != null) return;
        pathfinder = GetComponent<Pathfinder>();
        if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
        if (pathfinder == null)
            Debug.LogWarning("WerewolfPackManager: Pathfinder не найден — волки без сетки путей.");
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        OnSlotGranted = null;
        OnSlotRevoked = null;
    }

    // ===================== Регистрация (зовёт волк) =====================

    public void Register(IPackAgent wolf)
    {
        if (wolf != null && !_wolves.Contains(wolf)) _wolves.Add(wolf);
        if (wolf != null && wolf.Transform != null && wolf.Transform.GetComponent<WolfDuty>() == null)
            wolf.Transform.gameObject.AddComponent<WolfDuty>();
        if (wolf != null && !_skipVirtualRegister && !IsRestingBody(wolf.Transform))
            EnsureVirtual(wolf.Transform);
    }

    public int WolfOrder(Transform t)
    {
        if (t == null) return 0;
        int n = 0;
        for (int i = 0; i < _wolves.Count; i++)
        {
            if (_wolves[i] == null || _wolves[i].Transform == null) continue;
            if (_wolves[i].Transform == t) return n;
            n++;
        }
        return t.GetInstanceID();
    }

    public void Unregister(IPackAgent wolf)
    {
        _wolves.Remove(wolf);
        _order.Remove(wolf);
        ClearFrontToken(wolf);
        int slot = _attackSlots.IndexOf(wolf);
        if (slot >= 0) _attackSlots[slot] = null;
        if (wolf != null) ForgetVirtual(wolf.Transform);
    }

    // ===================== Спавн (кнопка теста) =====================

    /// <summary>Родить стаю вокруг точки спавна и раздать роли. Для теста — зови из кнопки/клавиши.</summary>
    [ContextMenu("Spawn Pack")]
    public void SpawnPack()
    {
        if (wolfPrefab == null)
        {
            Debug.LogWarning("WerewolfPackManager: не назначен wolfPrefab — спавнить нечего.");
            return;
        }
        if (_packSpawned)
        {
            Debug.LogWarning("WerewolfPackManager: стая уже поднята, второй спавн пропущен.");
            return;
        }
        _packSpawned = true;

        var stream = FindObjectOfType<LocationStream>();
        for (int i = 0; i < spawnCount; i++)
        {
            // Разброс по семёрке пущи (центр + шесть соседей).
            var pos = TerritorySpawnPoint(i);
            if (stream != null)
                pos.y = stream.HeightAtWorld(pos.x, pos.z) + 1.5f;
            pos = TreeSafe(wolfPrefab, pos);
            var wolf = Instantiate(wolfPrefab, pos, Quaternion.identity);
            var cc = wolf.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            // Волк сам зарегистрируется в Awake. Контроллер включится в зоне игрока.
        }

        SyncVirtualWolves();
        _phase = PackPhase.Patrol;
        UpdateSlots();
        Log($"Стая поднята: {_wolves.Count} волков, патруль. Слоты только после lock.");
    }

    /// <summary>
    /// Один волк на кольце distance метров от hunter.
    /// Ищет источник звука (cue), без lock и без боя.
    /// </summary>
    public GameObject SpawnAwareWolf(Transform hunter, float distance = 50f)
    {
        if (wolfPrefab == null)
        {
            Debug.LogWarning("WerewolfPackManager: не назначен wolfPrefab — спавнить нечего.");
            return null;
        }
        if (hunter == null)
            hunter = player != null ? player : PlayerRegistry.ResolvePrimary();
        if (hunter == null)
        {
            Debug.LogWarning("WerewolfPackManager.SpawnAwareWolf: нет цели.");
            return null;
        }

        Vector3 origin = hunter.position;
        Vector3 fwd = hunter.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        fwd.Normalize();

        Vector3 pos = origin + fwd * distance;
        if (pathfinder != null && pathfinder.IsReady)
        {
            float[] angles = { 0f, 40f, -40f, 80f, -80f, 120f, -120f, 180f };
            for (int i = 0; i < angles.Length; i++)
            {
                Vector3 dir = Quaternion.AngleAxis(angles[i], Vector3.up) * fwd;
                Vector3 cand = origin + dir * distance;
                bool found;
                Vector3 snap = pathfinder.NearestWalkableWorld(cand, out found);
                if (!found) continue;
                float dx = snap.x - origin.x;
                float dz = snap.z - origin.z;
                if (dx * dx + dz * dz < (distance * 0.55f) * (distance * 0.55f))
                    continue;
                pos = snap;
                break;
            }
        }

        pos = TreeSafe(wolfPrefab, pos);
        Vector3 look = origin - pos;
        look.y = 0f;
        Quaternion rot = look.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(look.normalized)
            : Quaternion.identity;

        var go = Instantiate(wolfPrefab, pos, rot);
        var cc = go.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;

        var perc = go.GetComponent<NpcPerception>();
        if (perc != null)
            perc.ReportCue(origin, Mathf.Max(2f, perc.hearUncertainty));

        if (player == null) player = hunter;
        UpdateSlots();
        Log("Рог стаи: волк в " + distance.ToString("0") + " м, ищет звук.");
        return go;
    }

    // ===================== Роли + токен =====================

    void Update()
    {
        TickOccupation();
        TickPresence();
        TickAbstract();
        TickVirtualAdvance();
        // После сетевого спавна игрока — подхватить из реестра (Awake часто раньше Host).
        if (player == null)
            player = PlayerRegistry.ResolvePrimary();
        else if (PlayerRegistry.Instance != null && PlayerRegistry.Instance.Count > 0)
        {
            var nearest = PlayerRegistry.Instance.GetNearest(transform.position);
            if (nearest != null)
                player = nearest;
        }

        // Вой: разово через howlDelay (только если autoHowlOnStart). Иначе призыв с WolfSummonPoint.
        if (autoHowlOnStart && !_howled)
        {
            _howlTimer -= Time.deltaTime;
            if (_howlTimer <= 0f)
            {
                _howled = true;
                SpawnPack();
            }
        }

        TickPackFear(Time.deltaTime);
        TickTargets(Time.deltaTime);

        _slotTimer -= Time.deltaTime;
        if (_slotTimer <= 0f)
        {
            _slotTimer = slotCheckInterval;
            UpdateSlots();
        }

        _regroupTimer -= Time.deltaTime;
        if (_regroupTimer <= 0f)
        {
            _regroupTimer = regroupInterval + Random.Range(-regroupJitter, regroupJitter);
            if (!_packScattering) SwapGroups();
        }

        TickTerritory();
        UpdateFrontToken();
        TickOrbitRotation();
        TickIntel(Time.deltaTime);
        TickSquads();
        TickAlphaBurn(Time.deltaTime);
    }

    int OrbitSlotIndex => useOrbitSlot && maxAttackersPerTarget >= 3 ? maxAttackersPerTarget - 1 : -1;

    bool IsOrbitSlot(int slot) => slot >= 0 && slot == OrbitSlotIndex;

    void TickOrbitRotation()
    {
        int orbit = OrbitSlotIndex;
        if (orbit < 0 || _attackSlots.Count <= orbit) return;
        if (_packScattering) return;
        if (Time.time < _orbitUntil) return;

        var holder = _attackSlots[orbit];
        if (holder != null && !holder.CanRotateRole)
            return;

        var next = PickOrbitSuccessor(holder);
        if (next == null || next == holder)
        {
            _orbitUntil = Time.time + Mathf.Max(1.5f, orbitRoleDuration * 0.4f);
            return;
        }

        int nextSlot = _attackSlots.IndexOf(next);
        if (nextSlot >= 0)
        {
            _attackSlots[nextSlot] = holder;
            _attackSlots[orbit] = next;
            if (holder != null) Assign(holder, nextSlot);
            Assign(next, orbit);
        }
        else
        {
            if (holder != null)
            {
                Demote(holder);
                _attackSlots[orbit] = null;
            }
            Assign(next, orbit);
        }

        _orbitUntil = Time.time + Mathf.Max(2f, orbitRoleDuration);
        Log($"Орбита: {Name(holder)} → {Name(next)}");
    }

    IPackAgent PickOrbitSuccessor(IPackAgent current)
    {
        for (int i = 0; i < _attackSlots.Count; i++)
        {
            if (IsOrbitSlot(i)) continue;
            var w = _attackSlots[i];
            if (w == null || w == current || !w.IsAlive) continue;
            if (!w.CanRotateRole) continue;
            if (!Qualifies(w, AkerTarget, out _)) continue;
            return w;
        }
        return PickBestFree(AkerTarget);
    }

    /// <summary>Годится ли волк в атакующие. Причина отказа возвращается для лога.</summary>
    private bool Qualifies(IPackAgent w, out string reason)
    {
        reason = null;
        if (w == null || !w.IsAlive) { reason = "мёртв"; return false; }
        if (_packScattering) { reason = "срыв стаи"; return false; }
        if (IsAlphaTransform(w.Transform)) { reason = "альфа"; return false; }
        if (!InContactFight(w)) { reason = "нет lock"; return false; }
        if (w.HealthPercent < attackMinHealth) { reason = "ранен"; return false; }
        if (w.Fear01 > attackMaxFear) { reason = "страх"; return false; }
        return true;
    }

    /// <summary>Годится в атакующие именно этой цели: общие требования + назначен на неё.</summary>
    private bool Qualifies(IPackAgent w, Transform target, out string reason)
    {
        if (!Qualifies(w, out reason)) return false;
        if (target == null) { reason = "нет цели"; return false; }
        if (TargetOf(w) != target) { reason = "другая цель"; return false; }
        return true;
    }

    /// <summary>Дистанция до СВОЕЙ цели (Акер или Скамиус).</summary>
    private float DistToTargetSqr(IPackAgent w)
    {
        var t = TargetOf(w);
        return t != null ? (w.Transform.position - t.position).sqrMagnitude : float.MaxValue;
    }

    /// <summary>Цель волка: назначенная стаей, иначе Акер (или player для старой логики).</summary>
    public Transform TargetOf(IPackAgent w)
    {
        if (w != null && _targetOf.TryGetValue(w, out var t) && t != null) return t;
        return AkerTarget != null ? AkerTarget : player;
    }

    private Transform SlotTarget(int slot) =>
        slot / Mathf.Max(1, maxAttackersPerTarget) == 0 ? (AkerTarget != null ? AkerTarget : player) : SkamiusTarget;

    /// <summary>
    /// Проверка слотов атаки. В отличие от старых ролей НЕ пересобирает всё заново:
    /// держатель остаётся, пока проходит требования. Слот освобождается, только если
    /// волк ранен / напуган / погиб, и уходит лучшему из свободных. Никто не подходит —
    /// слот остаётся ПУСТЫМ, и стая давит меньшим числом (позже сюда встанет вой альфы).
    /// </summary>
    private void UpdateSlots()
    {
        PruneDead();
        if (player == null && AkerTarget == null) return;

        // Подгоняем число слотов: по maxAttackersPerTarget на Акера и на Скамиуса (меняется в инспекторе на лету).
        int slotCount = Mathf.Max(0, maxAttackersPerTarget) * 2;
        bool attacks = MayStartAttacks;
        while (_attackSlots.Count < slotCount) { _attackSlots.Add(null); _slotLockedUntil.Add(0f); }
        while (_attackSlots.Count > slotCount)
        {
            int last = _attackSlots.Count - 1;
            if (_attackSlots[last] != null) Demote(_attackSlots[last]);
            _attackSlots.RemoveAt(last); _slotLockedUntil.RemoveAt(last);
        }

        // 1. Держатели, переставшие подходить, освобождают слот.
        for (int i = 0; i < _attackSlots.Count; i++)
        {
            var holder = _attackSlots[i];
            if (holder == null) continue;
            string why = null;
            if (!attacks || !Qualifies(holder, SlotTarget(i), out why))
            {
                if (!attacks) why = "кружение";
                Log($"Слот атаки {i}: {Name(holder)} отдал слот ({why})");
                Demote(holder);
                _attackSlots[i] = null;
            }
        }

        // 2. Пустые слоты заполняем лучшим из свободных (ближайший к цели).
        // Пока идёт кружение (60 с с момента, как кольцо собралось) — слоты пустые, все в Surround.
        for (int i = 0; i < _attackSlots.Count && attacks; i++)
        {
            if (_attackSlots[i] != null) continue;
            var cand = PickBestFree(SlotTarget(i));
            if (cand == null) continue;      // никто не годится — слот остаётся пустым
            Assign(cand, i);
        }

        // 3. Перехват: свободный волк заметно ближе держателя — забирает слот.
        // Запас slotStealMargin и лок slotLockTime не дают слоту прыгать между равными.
        for (int i = 0; i < _attackSlots.Count && attacks; i++)
        {
            if (IsOrbitSlot(i)) continue; // орбита крутится своим таймером, не крадётся по дистанции
            var holder = _attackSlots[i];
            if (holder == null || Time.time < _slotLockedUntil[i]) continue;

            var cand = PickBestFree(SlotTarget(i));
            if (cand == null) continue;

            float dHolder = Mathf.Sqrt(DistToTargetSqr(holder));
            float dCand = Mathf.Sqrt(DistToTargetSqr(cand));
            if (dCand + slotStealMargin >= dHolder) continue;

            Log($"Слот атаки {i}: {Name(holder)} → {Name(cand)} (ближе на {dHolder - dCand:0.0} м)");
            Demote(holder);
            Assign(cand, i);
        }

        for (int i = 0; i < _wolves.Count; i++)
        {
            if (_attackSlots.Contains(_wolves[i])) continue;
            if (InContactFight(_wolves[i]))
                _wolves[i].SetRole(PackRole.Surround, false);
            else
                _wolves[i].SetRole(PackRole.Idle, false);
        }

        AssignSectors();
    }

    // ===================== Секторы окружения =====================

    /// <summary>
    /// Режет окружающих (тех, кто не в слотах атаки) на две группы: frontShare встают в переднюю
    /// дугу со стороны альфы, остальные — на оставшееся кольцо (фланги и спина). Каждому свой
    /// непересекающийся сектор. Номер сектора берётся из постоянного порядка _order, поэтому
    /// хаотичный обмен (SwapGroups) держится, а не откатывается следующим пересчётом.
    /// Ось кольца — от игрока к альфе; нет альфы — вперёд по взгляду игрока.
    /// </summary>
    private void AssignSectors()
    {
        _sectors.Clear();
        if (player == null && AkerTarget == null) return;

        // 1. Кто сейчас в окружении — только те, кто реально в контакте (локи и CombatRequested).
        // Остальные в Patrol/Idle. Иначе весь патруль считался кольцом и SwapGroups писал «обмен в окружении».
        _surrounders.Clear();
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || !w.IsAlive || _attackSlots.Contains(w)) continue;
            if (!InContactFight(w)) continue;
            _surrounders.Add(w);
        }
        int n = _surrounders.Count;
        if (n == 0) { _order.Clear(); return; }

        // 2. Состав сменился (кто-то умер, ушёл в атаку или вернулся) — раскладываем заново по углу.
        if (OrderChanged()) RebuildOrder();

        // 3. Секторы считаются отдельно вокруг каждой цели: Акер и Скамиус — у каждого своё кольцо.
        AssignSectorsAround(AkerTarget != null ? AkerTarget : player);
        if (SkamiusTarget != null) AssignSectorsAround(SkamiusTarget);
    }

    private readonly List<IPackAgent> _ringOfTarget = new List<IPackAgent>();

    /// <summary>Кольцо вокруг одной цели: её окружающие в порядке _order, ось — от цели к альфе.</summary>
    private void AssignSectorsAround(Transform target)
    {
        if (target == null) return;
        _ringOfTarget.Clear();
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] != null && TargetOf(_order[i]) == target) _ringOfTarget.Add(_order[i]);
        int n = _ringOfTarget.Count;
        if (n == 0) return;

        // Геометрия секторов от текущей оси. Ось едет за альфой и целью — строй поворачивается.
        Vector3 axis = alphaTransform != null ? alphaTransform.position - target.position : target.forward;
        axis.y = 0f;
        if (axis.sqrMagnitude < 1e-4f) axis = Vector3.forward;
        float zero = Mathf.Atan2(axis.z, axis.x) * Mathf.Rad2Deg - frontArcHalfAngle; // левый край передней дуги

        int frontCount = FrontCount(n);
        int restCount = n - frontCount;
        float frontSpan = frontArcHalfAngle * 2f;
        float restSpan = 360f - frontSpan;

        for (int i = 0; i < frontCount; i++)
        {
            float w = frontSpan / frontCount;
            float lo = zero + w * i;
            _sectors[_ringOfTarget[i].Transform] = new Vector2(lo, lo + w);
        }
        for (int i = 0; i < restCount; i++)
        {
            float w = restSpan / restCount;
            float lo = zero + frontSpan + w * i;
            _sectors[_ringOfTarget[frontCount + i].Transform] = new Vector2(lo, lo + w);
        }
    }

    private int FrontCount(int n)
    {
        int f = Mathf.Clamp(Mathf.RoundToInt(n * frontShare), 0, n);
        if (f == 0 && frontShare > 0f) f = 1;   // один окружающий — всё равно фронтовик
        return f;
    }

    private bool OrderChanged()
    {
        if (_order.Count != _surrounders.Count) return true;
        for (int i = 0; i < _order.Count; i++)
            if (_order[i] == null || !_surrounders.Contains(_order[i])) return true;
        return false;
    }

    // Раскладка по текущему углу вокруг игрока: сектор достаётся ближайший, стая не перебегает кольцо.
    private void RebuildOrder()
    {
        _sectorKeys.Clear();
        _order.Clear();
        for (int i = 0; i < _surrounders.Count; i++)
        {
            var tgt = TargetOf(_surrounders[i]);
            Vector3 d = _surrounders[i].Transform.position - (tgt != null ? tgt.position : _surrounders[i].Transform.position); d.y = 0f;
            float a = d.sqrMagnitude > 1e-4f ? Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg : 0f;
            _order.Add(_surrounders[i]);
            _sectorKeys.Add(Mathf.Repeat(a, 360f));
        }

        // Сортировка вставками: стая мелкая, обходимся без компаратора и его аллокации.
        for (int i = 1; i < _order.Count; i++)
        {
            float k = _sectorKeys[i];
            var w = _order[i];
            int j = i - 1;
            while (j >= 0 && _sectorKeys[j] > k) { _sectorKeys[j + 1] = _sectorKeys[j]; _order[j + 1] = _order[j]; j--; }
            _sectorKeys[j + 1] = k; _order[j + 1] = w;
        }
    }

    /// <summary>Хаотичный обмен: один фронтовик и один с фланга/спины меняются секторами.</summary>
    private void SwapGroups()
    {
        for (int i = _order.Count - 1; i >= 0; i--)
            if (_order[i] == null || !_order[i].IsAlive) _order.RemoveAt(i);

        int n = _order.Count;
        int front = FrontCount(n);
        if (front <= 0 || front >= n) return;   // меняться не с кем

        int a = Random.Range(0, front);
        int b = Random.Range(front, n);
        var tmp = _order[a]; _order[a] = _order[b]; _order[b] = tmp;
        Log($"Обмен в окружении: {Name(_order[a])} ушёл во фронт, {Name(_order[b])} на фланг.");
    }

    /// <summary>Границы сектора окружения (град). false — сектора нет: волк в атаке или стая ещё не роздана.</summary>
    public bool SectorFor(Transform self, out float minAngle, out float maxAngle)
    {
        if (self != null && _sectors.TryGetValue(self, out Vector2 s))
        {
            minAngle = s.x; maxAngle = s.y;
            return true;
        }
        minAngle = 0f; maxAngle = 360f;
        return false;
    }

    /// <summary>Теснота в точке: сумма перекрытий с волками ближе radius. Для выбора позиции в секторе.</summary>
    public float CrowdAt(Vector3 point, Transform ignore, float radius)
    {
        float sum = 0f;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null || w.Transform == ignore) continue;
            Vector3 d = point - w.Transform.position; d.y = 0f;
            float dist = d.magnitude;
            if (dist < radius) sum += radius - dist;
        }
        return sum;
    }

    /// <summary>Лучший свободный кандидат для цели: проходит требования, назначен на неё, не в слоте, ближайший к ней.</summary>
    private IPackAgent PickBestFree(Transform target)
    {
        IPackAgent best = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (_attackSlots.Contains(w)) continue;
            if (!Qualifies(w, target, out _)) continue;
            float d = DistToTargetSqr(w);
            if (d < bestDist) { bestDist = d; best = w; }
        }
        return best;
    }

    private void Assign(IPackAgent w, int slot)
    {
        _attackSlots[slot] = w;
        _slotLockedUntil[slot] = Time.time + slotLockTime;
        // Слот 1 (второй атакующий) заходит не спереди — как было в старых ролях.
        bool orbit = IsOrbitSlot(slot);
        w.SetRole(orbit ? PackRole.Orbit : PackRole.Attack, orbit);
        OnSlotGranted?.Invoke(w, slot);
    }

    private void Demote(IPackAgent w)
    {
        if (w == null || !w.IsAlive) return;
        w.SetRole(PackRole.Surround, false);
        ClearFrontToken(w);
        OnSlotRevoked?.Invoke(w);
    }

    /// <summary>Волк сам сдаёт слот (Fleeish / не бьёт) → Surround, слот свободен для замены.</summary>
    public void YieldAttackSlot(IPackAgent w)
    {
        if (w == null) return;
        for (int i = 0; i < _attackSlots.Count; i++)
        {
            if (_attackSlots[i] != w) continue;
            _attackSlots[i] = null;
            _slotLockedUntil[i] = 0f;
            Demote(w);
            Log($"Слот {i}: {w.Transform.name} сдал атаку (Fleeish/страх).");
            return;
        }
        // Не в слотах, но роль Attack — всё равно в Surround.
        Demote(w);
    }

    /// <summary>Волк занял слот атаки. Под будущий рык/вой и подсветку в редакторе.</summary>
    public System.Action<IPackAgent, int> OnSlotGranted;
    /// <summary>Волк потерял слот атаки.</summary>
    public System.Action<IPackAgent> OnSlotRevoked;

    /// <summary>
    /// Вектор расталкивания от соседей для одного волка. Считается перебором списка стаи,
    /// а не Physics.OverlapSphere у каждого волка каждый кадр (тот создавал новый массив
    /// на каждый вызов — 10 волков × 60 fps = 600 аллокаций в секунду на сборку мусора).
    /// </summary>
    public Vector3 SeparationFor(Transform self, float radius, float strength)
    {
        Vector3 push = Vector3.zero;
        Vector3 pos = self.position;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == self) continue;
            Vector3 away = pos - w.Transform.position; away.y = 0f;
            float dist = away.magnitude;
            if (dist < 0.05f || dist >= radius) continue;
            push += away / dist * (radius - dist);
        }
        return push * strength;
    }

    private void Log(string msg) { if (logSlots) Debug.Log($"[Стая] {msg}"); }
    private static string Name(IPackAgent w) => w?.Transform != null ? w.Transform.name : "???";

    /// <summary>Сводка по стае: сколько атакует, сколько окружает, кто почему отсеян.</summary>
    [ContextMenu("Лог: состояние стаи")]
    public void LogPackState()
    {
        PruneDead();
        int filled = 0;
        for (int i = 0; i < _attackSlots.Count; i++) if (_attackSlots[i] != null) filled++;

        int wounded = 0, scared = 0;
        for (int i = 0; i < _wolves.Count; i++)
        {
            if (_attackSlots.Contains(_wolves[i])) continue;
            if (!Qualifies(_wolves[i], out string why)) { if (why == "ранен") wounded++; else if (why == "страх") scared++; }
        }

        string refused = (wounded + scared) > 0 ? $", отказ: {wounded} ранены, {scared} страх" : "";
        Debug.Log($"[Стая] Атака: {filled}/{_wolves.Count} (слотов {_attackSlots.Count}{refused}). " +
                  $"Страх стаи {_packFear:0}/{maxPackFear:0}.");
    }

    private void ClearFrontToken(IPackAgent w)
    {
        if (w == null) return;
        for (int t = 0; t < _frontTokenHolders.Length; t++)
        {
            if (_frontTokenHolders[t] == w)
            {
                if (w.IsAlive) w.SetAttackToken(false);
                _frontTokenHolders[t] = null;
            }
        }
    }

    // Токен фронта: отдельный на каждую цель (0 = Акер, 1 = Скамиус), чтобы
    // атакующие одной цели не блокировали атакующих второй.
    private void UpdateFrontToken()
    {
        PruneDead();
        int perTarget = Mathf.Max(1, maxAttackersPerTarget);

        for (int group = 0; group < 2; group++)
        {
            int from = group * perTarget;
            int to = Mathf.Min(_attackSlots.Count, from + perTarget);
            var holder = _frontTokenHolders[group];

            bool holdMidSeries = holder != null && holder.IsAlive
                && holder.IsMidSeries
                && Time.time < _frontTokenUntil[group] + frontTokenMaxExtend;

            if (!holdMidSeries &&
                (holder == null || Time.time >= _frontTokenUntil[group] || !holder.IsAlive))
            {
                IPackAgent next = PickNextFrontHolder(group, from, to);
                if (holder != null && holder.IsAlive)
                    holder.SetAttackToken(false);

                _frontTokenHolders[group] = next;
                _frontTokenUntil[group] = Time.time + frontTokenHold;

                if (next != null)
                    next.SetAttackToken(true);
            }
        }
    }

    // Следующий занятый слот в группе цели [from..to) после текущего держателя.
    private IPackAgent PickNextFrontHolder(int group, int from, int to)
    {
        int count = to - from;
        if (count <= 0) return null;

        var holder = _frontTokenHolders[group];
        int holderSlot = holder != null ? _attackSlots.IndexOf(holder) : -1;
        int startLocal = (holderSlot >= from && holderSlot < to) ? (holderSlot - from) : -1;

        for (int step = 1; step <= count; step++)
        {
            int idx = from + ((startLocal + step) % count + count) % count;
            var cand = _attackSlots[idx];
            if (cand == null || !cand.IsAlive) continue;
            if (IsOrbitSlot(idx)) continue;
            return cand;
        }
        return null;
    }

    private void PruneDead()
    {
        for (int i = _wolves.Count - 1; i >= 0; i--)
            if (_wolves[i] == null || !_wolves[i].IsAlive)
            {
                var dead = _wolves[i];
                _order.Remove(dead);
                ClearFrontToken(dead);
                // Слот освобождается сразу: следующая проверка отдаст его живому.
                int slot = _attackSlots.IndexOf(dead);
                if (slot >= 0) { _attackSlots[slot] = null; Log($"Слот атаки {slot} освободился (волк убит)"); }
                _wolves.RemoveAt(i);
            }
    }

    /// <summary>Разрешить атакующий прыжок: не чаще packJumpInterval на стаю,
    /// сравниваем только среди атакующих ту же цель и предпочитаем фронтального (меньше угол от взгляда).</summary>
    public bool RequestJump(NpcPerception asker)
    {
        if (Time.time < _nextJumpAllowed) return false;
        if (asker == null) { _nextJumpAllowed = Time.time + packJumpInterval; return true; }

        Transform target = asker.player;
        float myAngle = asker.AngleFromPlayerGaze;
        for (int i = 0; i < _attackSlots.Count; i++)
        {
            var w = _attackSlots[i];
            if (w == null || !w.IsAlive || w.Transform == null || w.Transform == asker.transform) continue;
            if (IsOrbitSlot(i)) continue;
            var p = w.Transform.GetComponent<NpcPerception>();
            if (p == null || p.player != target) continue;
            // При фронтальном бое (noBackstab) приоритет у атакующего ближе к фронту цели.
            if (p.AngleFromPlayerGaze + 10f < myAngle) return false;
        }

        _nextJumpAllowed = Time.time + packJumpInterval;
        return true;
    }

    // ===================== Intel / howl / squads =====================

    public struct PackSignal
    {
        public WerewolfHowl.Type Type;
        public Vector3 Pos;
        public float Radius;
        public float Time;
        public WerewolfHowl Source;
        public int ConsumedTick;
    }

    public bool AlphaBurned => _alphaBurned;
    public PackSignal LastSignal => _lastSignal;

    private readonly List<WerewolfHowl> _howlers = new List<WerewolfHowl>();
    private readonly List<WerewolfSquad> _squads = new List<WerewolfSquad>();
    private PackSignal _lastSignal;
    private bool _hasSignal;
    private readonly Dictionary<int, int> _heardTick = new Dictionary<int, int>();
    private int _signalSerial;
    private bool _alphaBurned;
    private float _alphaSeenAcc;
    private int _nextSquadId = 1;
    private WerewolfHowl _herald;

    // Contact: один вой на обнаружение; LinkRequest: один релей в радиусе squadMergeMeters.
    private bool _contactHowlClaimed;
    private WerewolfHowl _relayClaimHowl;
    private Vector3 _relayClaimPos;
    private float _relayClaimUntil;


    /// <summary>Есть ли живой волк, который не альфа.</summary>
    public bool HasLivingNonAlphaWolves()
    {
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || !w.IsAlive || w.Transform == null) continue;
            if (!IsAlphaTransform(w.Transform)) return true;
        }
        return false;
    }

    /// <summary>Contact воет только первый залокчивший. Остальные — без Contact.</summary>
    public bool TryClaimContactHowl(WerewolfHowl h)
    {
        if (h == null) return false;
        if (_contactHowlClaimed) return false;
        _contactHowlClaimed = true;
        return true;
    }

    void TickContactHowlClaim()
    {
        if (!_contactHowlClaimed) return;
        if (_phase != PackPhase.Patrol) return;
        for (int i = 0; i < _howlers.Count; i++)
        {
            var howl = _howlers[i];
            if (howl == null) continue;
            var p = howl.GetComponent<NpcPerception>();
            if (p != null && p.IsLocked) return;
        }
        _contactHowlClaimed = false;
    }

    /// <summary>LinkRequest: один релей среди волков в радиусе squadMergeMeters.</summary>
    public bool TryClaimLinkRelay(WerewolfHowl h)
    {
        if (h == null) return false;
        if (_relayClaimHowl != null && _relayClaimHowl && Time.time < _relayClaimUntil)
        {
            Vector3 d = h.transform.position - _relayClaimPos;
            d.y = 0f;
            if (d.sqrMagnitude <= squadMergeMeters * squadMergeMeters)
                return _relayClaimHowl == h;
        }
        _relayClaimHowl = h;
        _relayClaimPos = h.transform.position;
        _relayClaimUntil = Time.time + 2f;
        return true;
    }

    public void RegisterHowler(WerewolfHowl h)
    {
        if (h != null && !_howlers.Contains(h)) _howlers.Add(h);
        SyncRanks();
    }

    public void UnregisterHowler(WerewolfHowl h)
    {
        _howlers.Remove(h);
        if (_herald == h) _herald = null;
        for (int i = _squads.Count - 1; i >= 0; i--)
            _squads[i].Remove(h);
        SyncRanks();
    }

    public WerewolfHowl Herald => _herald;

    public bool IsAlphaWolf(WerewolfHowl h)
    {
        if (h == null || alphaTransform == null) return false;
        Transform t = h.transform;
        return t == alphaTransform || t.IsChildOf(alphaTransform) || alphaTransform.IsChildOf(t);
    }

    public bool IsHeraldWolf(WerewolfHowl h) => h != null && h == _herald;

    void SyncRanks()
    {
        PruneHowlers();
        if (heraldTransform != null)
        {
            var pinned = HowlOn(heraldTransform);
            if (pinned != null && !IsAlphaWolf(pinned)) _herald = pinned;
        }
        if (_herald != null && (!_herald || !_howlers.Contains(_herald) || IsAlphaWolf(_herald)))
            _herald = null;
        if (_herald == null)
        {
            for (int i = 0; i < _howlers.Count; i++)
            {
                var h = _howlers[i];
                if (h == null || IsAlphaWolf(h)) continue;
                _herald = h;
                if (heraldTransform == null) heraldTransform = h.transform;
                break;
            }
        }

        for (int i = 0; i < _howlers.Count; i++)
        {
            var h = _howlers[i];
            if (h == null) continue;
            if (IsAlphaWolf(h)) h.packRank = 10;
            else if (h == _herald) h.packRank = 5;
            else h.packRank = 0;
        }
    }

    void PruneHowlers()
    {
        for (int i = _howlers.Count - 1; i >= 0; i--)
            if (_howlers[i] == null) _howlers.RemoveAt(i);
    }

    public bool IsHunting(Transform prey)
    {
        if (_phase == PackPhase.Hunt) return true;
        for (int i = 0; i < _howlers.Count; i++)
        {
            var h = _howlers[i];
            if (h == null) continue;
            var p = h.GetComponent<NpcPerception>();
            if (p != null && p.IsLocked) return true;
        }
        return false;
    }

    public bool IsAlphaTransform(Transform t)
    {
        if (t == null || alphaTransform == null) return false;
        return t == alphaTransform || t.IsChildOf(alphaTransform) || alphaTransform.IsChildOf(t);
    }

    public bool InContactFight(IPackAgent w)
    {
        if (w == null || w.Transform == null || !w.IsAlive) return false;
        if (IsAlphaTransform(w.Transform)) return false;
        var perc = w.Transform.GetComponent<NpcPerception>();
        if (perc == null || !perc.IsLocked) return false;
        var brain = w.Transform.GetComponent<WerewolfBrain>();
        if (brain != null && !brain.CombatRequested) return false;
        return true;
    }

    public void NotifyLocalContact()
    {
        UpdateSlots();
    }

    // ===================== Две цели + кружение =====================

    /// <summary>Акер — первый игрок реестра без SkamiusBrain; Скамиус — первый живой активный SkamiusBrain.</summary>
    private void ResolveTargets()
    {
        Transform aker = null;
        var reg = PlayerRegistry.Instance;
        if (reg != null)
            for (int i = 0; i < reg.Count && aker == null; i++)
            {
                var t = reg.Players[i];
                if (t != null && t.GetComponentInParent<SkamiusBrain>() == null) aker = t;
            }
        if (aker == null) aker = PlayerRegistry.ResolvePrimary();
        if (aker != null && aker.GetComponentInParent<SkamiusBrain>() != null) aker = null;
        if (aker == null)
            for (int i = 0; i < SkamiusBrain.All.Count && aker == null; i++)
                if (SkamiusBrain.All[i] != null) aker = SkamiusBrain.All[i].Aker;
        AkerTarget = aker;

        Transform skamius = null;
        for (int i = 0; i < SkamiusBrain.All.Count && skamius == null; i++)
        {
            var s = SkamiusBrain.All[i];
            if (s == null || !s.isActiveAndEnabled) continue;
            var res = s.GetComponent<PlayerResources>();
            if (res != null && !res.IsAlive) continue;
            skamius = s.transform;
        }
        SkamiusTarget = skamius;
    }

    private static bool TargetVisibleTo(NpcPerception p, Transform t) =>
        t != null && (p == null || p.player == t || p.CanSee(t));

    /// <summary>Кого брать новому волку: видимую цель; обе видны — ту, на кого назначено меньше, при равенстве — ближнюю.</summary>
    private Transform PickTargetFor(IPackAgent w, int onAker, int onSkamius)
    {
        if (SkamiusTarget == null) return AkerTarget;
        if (AkerTarget == null) return SkamiusTarget;
        var p = w.Transform.GetComponent<NpcPerception>();
        bool seeA = TargetVisibleTo(p, AkerTarget), seeS = TargetVisibleTo(p, SkamiusTarget);
        if (seeA != seeS) return seeA ? AkerTarget : SkamiusTarget;
        if (onAker != onSkamius) return onAker < onSkamius ? AkerTarget : SkamiusTarget;
        float dA = (w.Transform.position - AkerTarget.position).sqrMagnitude;
        float dS = (w.Transform.position - SkamiusTarget.position).sqrMagnitude;
        return dA <= dS ? AkerTarget : SkamiusTarget;
    }

    /// <summary>Раз в targetCheckInterval: цели, распределение волков, сбор кольца и таймер кружения.</summary>
    private void TickTargets(float dt)
    {
        _targetTimer -= dt;
        if (_targetTimer > 0f) return;
        _targetTimer = Mathf.Max(0.1f, targetCheckInterval);

        PruneDead();
        ResolveTargets();
        bool changed = false;

        // 1. Забыть: мёртвых, с пропавшей целью, давно без контакта.
        _targetDrop.Clear();
        foreach (var kv in _targetOf)
        {
            var w = kv.Key;
            bool gone = w == null || !_wolves.Contains(w) || !w.IsAlive;
            bool badTarget = kv.Value == null || (kv.Value != AkerTarget && kv.Value != SkamiusTarget);
            bool forgot = false;
            if (!gone && !badTarget)
            {
                if (InContactFight(w)) _lastContactAt[w] = Time.time;
                else forgot = !_lastContactAt.TryGetValue(w, out float lc) || Time.time - lc > targetForgetTime;
            }
            if (gone || badTarget || forgot) _targetDrop.Add(w);
        }
        for (int i = 0; i < _targetDrop.Count; i++)
        {
            var w = _targetDrop[i];
            _targetOf.Remove(w);
            _lastContactAt.Remove(w);
            if (w != null && _wolves.Contains(w) && w.IsAlive)
            {
                var p = w.Transform.GetComponent<NpcPerception>();
                if (p != null) p.ClearForcedTarget();
            }
            changed = true;
        }

        // 2. Новые в контакте — на цель с меньшим числом волков (или ближнюю).
        int onAker = 0, onSkamius = 0;
        foreach (var kv in _targetOf)
        {
            if (kv.Value == AkerTarget) onAker++;
            else if (kv.Value == SkamiusTarget) onSkamius++;
        }
        int contact = 0, ringed = 0;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (!InContactFight(w)) continue;
            contact++;
            if (!_targetOf.TryGetValue(w, out var tgt) || tgt == null)
            {
                tgt = PickTargetFor(w, onAker, onSkamius);
                if (tgt == null) continue;
                _targetOf[w] = tgt;
                _lastContactAt[w] = Time.time;
                if (tgt == AkerTarget) onAker++; else onSkamius++;
                changed = true;
                Log($"Цель: {Name(w)} → {tgt.name} (Акер {onAker}, Скамиус {onSkamius})");
            }
            var perc = w.Transform.GetComponent<NpcPerception>();
            if (perc != null && perc.ForcedTarget != tgt) perc.SetForcedTarget(tgt);

            var sb = w.Transform.GetComponent<WerewolfSurroundBrain>();
            float ringR = (sb != null ? sb.preferredDistance : 32f) + ringFormedSlack;
            Vector3 d = w.Transform.position - tgt.position; d.y = 0f;
            if (d.sqrMagnitude <= ringR * ringR) ringed++;
        }

        // 3. Кружение: отсчёт с момента, как кольцо собралось; без контакта contactResetTime — сброс.
        if (contact > 0)
        {
            _noContactSince = -1f;
            int need = Mathf.Max(1, Mathf.Min(ringFormedMinWolves, contact));
            if (_circleSince <= 0f && ringed >= need)
            {
                _circleSince = Time.time;
                Log($"Кольцо собралось: {ringed} в кольце из {contact}. Кружение {circleBeforeAttack:0} с.");
            }
        }
        else
        {
            if (_noContactSince < 0f) _noContactSince = Time.time;
            else if (Time.time - _noContactSince >= contactResetTime) ResetCircle("контакт потерян");
        }

        bool open = MayStartAttacks;
        if (open && !_attacksWereOpen)
        {
            Log(_preyProvoked ? "Атака: жертва напала первой." : "Атака: кружение окончено.");
            // Отгон (Drive) после кружения переходит в бой, иначе атакующие только теснили бы.
            if (IsDriving) SetVerdict(TerritoryVerdict.Fight, "кружение окончено");
            changed = true;
        }
        _attacksWereOpen = open;
        if (changed) _slotTimer = 0f;
    }

    private void ResetCircle(string why)
    {
        if (_circleSince > 0f || _preyProvoked) Log($"Кружение сброшено ({why}).");
        _circleSince = 0f;
        _preyProvoked = false;
        _noContactSince = -1f;
    }

    public void BeginHunt()
    {
        if (_phase == PackPhase.Hunt) return;
        _phase = PackPhase.Hunt;
        Log("Охота: альфа ответил на Contact.");
    }

    // ===================== Территория: решение альфы =====================

    /// <summary>Что стая делает с игроком на своей территории.
    /// None — нет контакта; Watch — сигнал подан, альфа думает (все следят);
    /// Gather — сбор группы к альфе; Drive — окружить и гнать к краю, не убивать;
    /// Fight — полноценный бой (игрок напал или давит); LetGo — отпустить.</summary>
    public enum TerritoryVerdict { None, Watch, Gather, Drive, Fight, LetGo }

    private TerritoryVerdict _verdict = TerritoryVerdict.None;
    private float _verdictUntil;
    private float _decideAt;
    private float _lastLockSeen;
    private float _nextTerritoryTick;
    private bool _playerInside;
    private LocationStream _streamCache;
    private float _nextStreamFind;

    public TerritoryVerdict Verdict => _verdict;
    /// <summary>Идёт отгон: атакующие окружают и теснят, но не бьют (пока игрок не нападёт / не надавит).</summary>
    public bool IsDriving => territoryRules && _verdict == TerritoryVerdict.Drive;
    /// <summary>Игрок сейчас на территории стаи (пересчёт ~4 раза в секунду).</summary>
    public bool PlayerInTerritory => _playerInside;

    LocationStream Stream
    {
        get
        {
            if (_streamCache == null && Time.time >= _nextStreamFind)
            {
                _nextStreamFind = Time.time + 2f;
                _streamCache = FindObjectOfType<LocationStream>();
            }
            return _streamCache;
        }
    }

    /// <summary>Точка внутри территории (центр семёрки + territoryRings колец гексов)?</summary>
    public bool IsInTerritory(Vector3 world) => TerritoryRing(world) <= Mathf.Max(0, territoryRings);

    /// <summary>Номер кольца гекса от центра семёрки (0 — центр/логово).</summary>
    public int TerritoryRing(Vector3 world)
    {
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        var stream = Stream;
        if (stream != null)
        {
            Vector2Int h = stream.WorldToHex(world);
            int dq = h.x - cq, dr = h.y - cr;
            return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
        }
        // Без стрима: по расстоянию до центра (шаг кольца ≈ √3·размер гекса).
        Vector3 c = HexCenter(cq, cr);
        float d = Vector3.Distance(new Vector3(world.x, 0f, world.z), new Vector3(c.x, 0f, c.z));
        float step = Mathf.Sqrt(3f) * CurrentHexSize();
        return Mathf.FloorToInt((d + step * 0.5f) / Mathf.Max(1f, step));
    }

    public bool IsHunter(Transform t) =>
        t != null && _job.TryGetValue(t, out var j) && j == Occupation.Hunter;

    /// <summary>Сигнал с территории: альфа решит через alphaDecideDelay. Повторный сигнал не сбивает решение.</summary>
    public void StartTerritoryDecision(Vector3 at)
    {
        if (!territoryRules) return;
        if (_verdict != TerritoryVerdict.None) return;
        _verdict = TerritoryVerdict.Watch;
        _decideAt = Time.time + Mathf.Max(0f, alphaDecideDelay);
        _lastLockSeen = Time.time;
        EnterAlert();
        Log($"Территория: сигнал у {at}, альфа решает через {alphaDecideDelay:0.#}с.");
    }

    /// <summary>Акер/Скамиус напали на волка: стая атакует сразу, без кружения (где бы ни было).
    /// На территории — ещё и вердикт Fight.</summary>
    public void ReportProvoked(Vector3 at, Transform by = null)
    {
        if (!_preyProvoked)
        {
            _preyProvoked = true;
            _slotTimer = 0f;   // слоты — на следующем кадре, не ждать slotCheckInterval
            Log($"Жертва напала первой ({(by != null ? by.name : "?")}) — атака без кружения.");
        }
        if (!territoryRules || !IsInTerritory(at)) return;
        SetVerdict(TerritoryVerdict.Fight, "игрок напал");
    }

    /// <summary>Игрок давит на отгоняющего волка → полноценный бой.</summary>
    public void ReportPressed()
    {
        if (_verdict == TerritoryVerdict.Drive) SetVerdict(TerritoryVerdict.Fight, "игрок давит");
    }

    void SetVerdict(TerritoryVerdict v, string why)
    {
        if (_verdict == v) return;
        var prevVerdict = _verdict;
        _verdict = v;
        _lastLockSeen = Time.time;
        switch (v)
        {
            case TerritoryVerdict.Gather:
                _verdictUntil = Time.time + Mathf.Max(0f, gatherSeconds);
                BeginHunt();
                AlphaHowl(WerewolfHowl.Type.Assemble);
                break;
            case TerritoryVerdict.Drive:
            case TerritoryVerdict.Fight:
                BeginHunt();
                AlphaHowl(WerewolfHowl.Type.OrderPursue);
                break;
            case TerritoryVerdict.LetGo:
                _verdictUntil = Time.time + Mathf.Max(0f, letGoSeconds);
                _phase = PackPhase.Patrol;
                ResetCircle("стая отпустила");
                AlphaHowl(WerewolfHowl.Type.OrderRetreat);
                break;
            case TerritoryVerdict.None:
                _phase = PackPhase.Patrol;
                ResetCircle("патруль");
                break;
        }
        if (v == TerritoryVerdict.LetGo)
            GameMessages.Subtitle(prevVerdict == TerritoryVerdict.Drive ? "Отогнали" : "Волки отпустили вас");
        else if (v == TerritoryVerdict.Drive) GameMessages.Subtitle("Вас теснят");
        else if (v == TerritoryVerdict.Fight) GameMessages.Subtitle("Стая нападает");
        Log($"Территория: {v} ({why}).");
    }

    void AlphaHowl(WerewolfHowl.Type type)
    {
        var ah = HowlOn(alphaTransform);
        if (ah != null) ah.TryEmit(type, ah.transform.position, true);
    }

    // Альфа решает: мало сил / большой страх → отпустить; рядом мало волков → собрать; иначе → отгонять.
    void AlphaDecide()
    {
        int alive = 0, near = 0;
        float r2 = gatherRadius * gatherRadius;
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || !w.IsAlive || w.Transform == null) continue;
            if (IsAlphaTransform(w.Transform) || IsRestingBody(w.Transform) || IsDataOnly(w.Transform)) continue;
            alive++;
            if (player != null && (w.Transform.position - player.position).sqrMagnitude <= r2) near++;
        }
        if (_packScattering || PackFearPercent >= letGoFearPercent || alive < letGoMinWolves)
            SetVerdict(TerritoryVerdict.LetGo, $"сил мало: {alive}, страх {PackFearPercent:0%}");
        else if (near < driveMinWolves)
            SetVerdict(TerritoryVerdict.Gather, $"рядом {near} < {driveMinWolves}");
        else
            SetVerdict(TerritoryVerdict.Drive, $"рядом {near}");
    }

    void TickTerritory()
    {
        if (!territoryRules) return;
        if (Time.time < _nextTerritoryTick) return;
        _nextTerritoryTick = Time.time + 0.25f;

        _playerInside = player != null && IsInTerritory(player.position);

        bool anyLock = false;
        for (int i = 0; i < _wolves.Count && !anyLock; i++)
        {
            var w = _wolves[i];
            if (w == null || !w.IsAlive || w.Transform == null || IsAlphaTransform(w.Transform)) continue;
            var p = w.Transform.GetComponent<NpcPerception>();
            if (p != null && p.IsLocked) anyLock = true;
        }
        if (anyLock) _lastLockSeen = Time.time;

        switch (_verdict)
        {
            case TerritoryVerdict.None:
                // Страховка, если вой Contact не дошёл: волк видит игрока на территории → сигнал.
                if (anyLock && _playerInside) StartTerritoryDecision(player.position);
                break;
            case TerritoryVerdict.Watch:
                if (Time.time >= _decideAt) AlphaDecide();
                break;
            case TerritoryVerdict.Gather:
                if (Time.time >= _verdictUntil) SetVerdict(TerritoryVerdict.Drive, "группа собрана");
                break;
            case TerritoryVerdict.Drive:
                if (!_playerInside) SetVerdict(TerritoryVerdict.LetGo, "игрок за краем");
                else if (fightWhenPlayerAtDen && player != null && TerritoryRing(player.position) == 0)
                    SetVerdict(TerritoryVerdict.Fight, "игрок у логова");
                break;
            case TerritoryVerdict.LetGo:
                if (Time.time >= _verdictUntil) SetVerdict(TerritoryVerdict.None, "отпустили");
                return;
        }

        if (_verdict != TerritoryVerdict.None && Time.time - _lastLockSeen > verdictForgetSeconds)
            SetVerdict(TerritoryVerdict.None, "игрок потерян");
    }

    void EnterAlert()
    {
        if (_phase == PackPhase.Patrol)
            _phase = PackPhase.Alert;
    }

    public void OnHowl(WerewolfHowl src, WerewolfHowl.Type type, Vector3 at)
    {
        if (src == null) return;
        if (IsAlphaOrder(type) && src.packRank < 5 && !_alphaBurned)
            return;

        _signalSerial++;
        _lastSignal = new PackSignal
        {
            Type = type,
            Pos = at,
            Radius = 6f,
            Time = Time.time,
            Source = src,
            ConsumedTick = _signalSerial
        };
        _hasSignal = true;

        if (player != null && (at - player.position).sqrMagnitude < 200f * 200f
            && (type == WerewolfHowl.Type.Contact || type == WerewolfHowl.Type.Rally || type == WerewolfHowl.Type.Assemble
                || type == WerewolfHowl.Type.OrderPursue || type == WerewolfHowl.Type.OrderAttack))
            GameMessages.SubtitleOnce("howl", "Вой стаи", 10f);

        var bank = GetComponent<WerewolfHowl>();
        float range = bank != null && bank.howlRange > 1f ? bank.howlRange : 600f;
        float r2 = range * range;
        for (int i = 0; i < _howlers.Count; i++)
        {
            var h = _howlers[i];
            if (h == null || h == src) continue;
            Vector3 d = h.transform.position - at;
            d.y = 0f;
            if (d.sqrMagnitude > r2) continue;
            h.Hear(type, at, src);
        }

        if (type == WerewolfHowl.Type.Contact)
        {
            EnterAlert();
            TryAlphaAnswer(src, at, range);
        }
        else if (type == WerewolfHowl.Type.OrderPursue || type == WerewolfHowl.Type.OrderAttack)
            BeginHunt();
    }

    void TryAlphaAnswer(WerewolfHowl src, Vector3 at, float range)
    {
        // Правила территории: снаружи — без охоты (охотники сталкят сами); внутри — решение альфы.
        if (territoryRules)
        {
            if (IsInTerritory(at)) StartTerritoryDecision(at);
            return;
        }
        if (_phase == PackPhase.Hunt) return;
        if (src != null && IsAlphaWolf(src))
        {
            BeginHunt();
            return;
        }
        if (alphaTransform == null) return;
        Vector3 d = alphaTransform.position - at;
        d.y = 0f;
        if (d.sqrMagnitude > range * range) return;

        BeginHunt();
        var ah = HowlOn(alphaTransform);
        if (ah != null && ah != src)
            ah.TryEmit(WerewolfHowl.Type.OrderPursue, ah.transform.position, true);
    }

    public bool TryConsumeSignal(WerewolfBrain brain, out WerewolfHowl.Type type, out Vector3 at, out float rad)
    {
        type = WerewolfHowl.Type.Contact;
        at = Vector3.zero;
        rad = 4f;
        if (!_hasSignal || brain == null) return false;
        int id = brain.GetInstanceID();
        if (_heardTick.TryGetValue(id, out int tick) && tick == _signalSerial)
            return false;
        _heardTick[id] = _signalSerial;
        type = _lastSignal.Type;
        at = _lastSignal.Pos;
        rad = _lastSignal.Radius;
        return true;
    }

    public void IssueAlphaOrder(WerewolfHowl.Type type)
    {
        if (!IsAlphaOrder(type)) return;
        SyncRanks();
        WerewolfHowl herald = _herald;
        if (_alphaBurned)
        {
            WerewolfHowl alphaHowl = HowlOn(alphaTransform);
            if (alphaHowl != null) { alphaHowl.TryEmit(type, alphaHowl.transform.position, true); return; }
        }
        if (herald != null) herald.BeginHerald(type);
    }

    static bool IsAlphaOrder(WerewolfHowl.Type t)
    {
        return t == WerewolfHowl.Type.Assemble
            || t == WerewolfHowl.Type.OrderAttack
            || t == WerewolfHowl.Type.OrderPursue
            || t == WerewolfHowl.Type.OrderRetreat
            || t == WerewolfHowl.Type.OrderRejoin
            || t == WerewolfHowl.Type.Morale
            || t == WerewolfHowl.Type.HeraldSpeak;
    }

    static WerewolfHowl HowlOn(Transform t)
    {
        return t != null ? t.GetComponent<WerewolfHowl>() : null;
    }

    void TickIntel(float dt)
    {
        SyncRanks();
        if (_hasSignal && Time.time - _lastSignal.Time > 45f)
            _hasSignal = false;
    }

    void TickAlphaBurn(float dt)
    {
        if (_alphaBurned || alphaTransform == null || player == null) return;
        float dist = Vector3.Distance(
            new Vector3(alphaTransform.position.x, 0f, alphaTransform.position.z),
            new Vector3(player.position.x, 0f, player.position.z));
        if (dist > alphaBurnDistance) { _alphaSeenAcc = 0f; return; }

        var vis = FindObjectOfType<PlayerVision>();
        bool playerSees = vis != null && vis.IsPointVisible(alphaTransform.position);
        var ap = alphaTransform.GetComponent<NpcPerception>();
        bool alphaSees = ap != null && ap.SeesPlayer;
        if (playerSees && alphaSees) _alphaSeenAcc += dt;
        else _alphaSeenAcc = 0f;
        if (_alphaSeenAcc >= alphaBurnSeconds)
            _alphaBurned = true;
    }

    void TickSquads()
    {
        float merge = squadMergeMeters * squadMergeMeters;
        for (int i = 0; i < _howlers.Count; i++)
        {
            var a = _howlers[i];
            if (a == null) continue;
            if (a.SquadId == 0) EnsureSoloSquad(a);
            for (int j = i + 1; j < _howlers.Count; j++)
            {
                var b = _howlers[j];
                if (b == null) continue;
                Vector3 d = a.transform.position - b.transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > merge) continue;
                MergeSquads(a, b);
            }
        }
    }

    void EnsureSoloSquad(WerewolfHowl h)
    {
        var s = new WerewolfSquad { Id = _nextSquadId++ };
        s.Add(h);
        _squads.Add(s);
    }

    void MergeSquads(WerewolfHowl a, WerewolfHowl b)
    {
        WerewolfSquad sa = SquadOf(a);
        WerewolfSquad sb = SquadOf(b);
        if (sa == null) { EnsureSoloSquad(a); sa = SquadOf(a); }
        if (sb == null) { EnsureSoloSquad(b); sb = SquadOf(b); }
        if (sa == null || sb == null || sa == sb) return;
        sa.MergeFrom(sb);
        _squads.Remove(sb);
    }

    WerewolfSquad SquadOf(WerewolfHowl h)
    {
        if (h == null) return null;
        for (int i = 0; i < _squads.Count; i++)
            if (_squads[i].Members.Contains(h)) return _squads[i];
        return null;
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel);
        style.normal.textColor = new Color(0.75f, 0.95f, 0.7f);
        style.fontSize = 11;
        style.alignment = TextAnchor.MiddleCenter;
        int n = OuterHexCount;
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        float hs = CurrentHexSize();
        for (int i = 0; i < n; i++)
        {
            // подпись на центре внешнего гекса: видно, совпадает ли с гексом местности
            var p = OuterHexCenter(i);
            p.y += 2.5f;
            int oq = cq + _dq[i], orr = cr + _dr[i];
            UnityEditor.Handles.Label(p, "П" + (i + 1) + "\n(" + oq + "," + orr + ") size " + hs.ToString("0"), style);
        }
    }

    void OnDrawGizmosSelected()
    {
        Vector3 c = spawnCenter != null ? spawnCenter.position : transform.position;
        Gizmos.color = new Color(1f, 0.4f, 0.1f, 0.6f);
        Gizmos.DrawWireSphere(c, spawnRadius);
    }
#endif

    // ===================== Занятость вне боя =====================

    void TickOccupation()
    {
        if (den == null) den = FindObjectOfType<WolfDenPoint>();
        if (Time.time < _nextOccupation) return;
        _nextOccupation = Time.time + occupationInterval;
        AssignOccupations();
        if (_phase != PackPhase.Hunt && Time.time >= _nextRollCall)
        {
            _nextRollCall = Time.time + rollCallInterval;
            // перекличка: один вой на стаю, не чаще раза в 5 минут вне боя
            var howl = HowlOn(alphaTransform != null ? alphaTransform : transform);
            if (howl != null) howl.BeginHerald(WerewolfHowl.Type.LinkRequest, 8f);
        }
    }

    void TickPresence()
    {
        if (player == null) return;
        if (_zoneSet && Time.time < _nextPresence) return;
        _nextPresence = Time.time + presenceInterval;
        _zoneCenter = player.position;
        _zoneSet = true;
        SyncVirtualWolves();
        var stream = FindObjectOfType<LocationStream>();
        CollapseDistantResting(stream);
        ExpandRestingNearDen(stream);
        for (int i = 0; i < _virtualWolves.Count; i++)
            ApplyPresenceMode(_virtualWolves[i], stream);
    }

    void TickAbstract()
    {
        if (Time.time < _nextAbstract) return;
        _nextAbstract = Time.time + 1f;
        AdvanceOne(alphaTransform);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null) continue;
            if (w.Transform == alphaTransform) continue;
            AdvanceOne(w.Transform);
        }
    }

    void AdvanceOne(Transform t)
    {
        if (t == null || IsRestingBody(t) || IsDataOnly(t)) return;
        var record = FindVirtual(t);
        if (record != null && record.mode == PresenceMode.Virtual) return;
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null || duty.live) return;
        // Движение абстрактного волка ведёт WolfDuty.Update каждый кадр — здесь только синхронизируем позицию.
        if (record != null)
            record.virtualPosition = t.position;
    }

    void AssignOccupations()
    {
        var alive = new System.Collections.Generic.List<IPackAgent>();
        for (int i = 0; i < _wolves.Count; i++)
            if (_wolves[i] != null && _wolves[i].IsAlive && _wolves[i].Transform != null
                && !IsRestingBody(_wolves[i].Transform))
                alive.Add(_wolves[i]);

        // снять роль только с мёртвых и пропавших
        var drop = new System.Collections.Generic.List<Transform>();
        foreach (var kv in _job)
        {
            bool found = false;
            for (int i = 0; i < alive.Count; i++)
                if (alive[i].Transform == kv.Key) { found = true; break; }
            if (!found) drop.Add(kv.Key);
        }
        for (int i = 0; i < drop.Count; i++)
        {
            _job.Remove(drop[i]);
            _patrolHex.Remove(drop[i]);
        }

        if (_phase == PackPhase.Hunt)
        {
            int retinueHave = 0, patrolHave = 0, nonAlphaCount = 0;
            for (int i = 0; i < alive.Count; i++)
            {
                var t = alive[i].Transform;
                if (!IsAlphaTransform(t) && !IsDataOnly(t)) nonAlphaCount++;
                if (!_job.TryGetValue(t, out var job)) continue;
                if (job == Occupation.Retinue) retinueHave++;
                else if (job == Occupation.Patrol) patrolHave++;
            }

            // Оставляем часть стаи под патруль гексов (чтобы свита не съедала 100%).
            int patrolNeed = nonAlphaCount >= 2
                ? Mathf.Min(patrolSlots, Mathf.Max(1, nonAlphaCount / 3))
                : 0;
            int retinueNeed = Mathf.Max(0, nonAlphaCount - patrolNeed);

            // дырка в патруле (сначала добираем патрульных)
            for (int i = 0; i < alive.Count && patrolHave < patrolNeed; i++)
            {
                var t = alive[i].Transform;
                if (IsAlphaTransform(t) || IsDataOnly(t) || _job.ContainsKey(t)) continue;
                int hex = patrolHave % OuterHexCount;
                if (!PlaceOnPatrol(t, hex)) continue;
                _job[t] = Occupation.Patrol;
                _patrolHex[t] = hex;
                BindOccupation(t, Occupation.Patrol, hex);
                patrolHave++;
            }

            // дырка в свите
            for (int i = 0; i < alive.Count && retinueHave < retinueNeed; i++)
            {
                var t = alive[i].Transform;
                if (IsAlphaTransform(t) || IsDataOnly(t)) continue;
                if (_job.ContainsKey(t)) continue;
                _job[t] = Occupation.Retinue;
                BindOccupation(t, Occupation.Retinue, 0);
                retinueHave++;
            }

            // новичок без роли — охотник, альфа тоже
            for (int i = 0; i < alive.Count; i++)
            {
                var t = alive[i].Transform;
                if (IsDataOnly(t) || _job.ContainsKey(t)) continue;
                _job[t] = Occupation.Hunter;
                BindOccupation(t, Occupation.Hunter, 0);
            }
            return;
        }

        // мир: ~20% охотники, часть — патруль внешних гексов (до patrolSlots), остальные свободные
        var assignable = new System.Collections.Generic.List<Transform>();
        for (int i = 0; i < alive.Count; i++)
        {
            var t = alive[i].Transform;
            if (IsDataOnly(t)) continue;
            assignable.Add(t);
        }

        int hunterTarget = Mathf.RoundToInt(assignable.Count * 0.2f);
        var hunters = new System.Collections.Generic.List<Transform>();
        var patrollers = new System.Collections.Generic.List<Transform>();
        var others = new System.Collections.Generic.List<Transform>();
        for (int i = 0; i < assignable.Count; i++)
        {
            var t = assignable[i];
            if (_job.TryGetValue(t, out var job))
            {
                if (job == Occupation.Hunter) { hunters.Add(t); continue; }
                if (job == Occupation.Patrol && !IsAlphaTransform(t)) { patrollers.Add(t); continue; }
            }
            others.Add(t);
        }

        while (hunters.Count > hunterTarget && hunters.Count > 0)
        {
            int last = hunters.Count - 1;
            others.Add(hunters[last]);
            hunters.RemoveAt(last);
        }
        while (hunters.Count < hunterTarget && others.Count > 0)
        {
            int last = others.Count - 1;
            hunters.Add(others[last]);
            others.RemoveAt(last);
        }

        int remainingNonAlpha = 0;
        for (int i = 0; i < patrollers.Count; i++) remainingNonAlpha++;
        for (int i = 0; i < others.Count; i++)
            if (!IsAlphaTransform(others[i])) remainingNonAlpha++;

        int patrolTarget = remainingNonAlpha > 0
            ? Mathf.Min(patrolSlots, Mathf.Max(1, Mathf.RoundToInt(remainingNonAlpha * 0.5f)))
            : 0;

        while (patrollers.Count > patrolTarget && patrollers.Count > 0)
        {
            int last = patrollers.Count - 1;
            others.Add(patrollers[last]);
            patrollers.RemoveAt(last);
        }
        for (int i = others.Count - 1; i >= 0 && patrollers.Count < patrolTarget; i--)
        {
            if (IsAlphaTransform(others[i])) continue;
            patrollers.Add(others[i]);
            others.RemoveAt(i);
        }

        for (int i = 0; i < hunters.Count; i++)
        {
            var t = hunters[i];
            _job[t] = Occupation.Hunter;
            _patrolHex.Remove(t);
            BindOccupation(t, Occupation.Hunter, 0);
        }
        for (int i = 0; i < patrollers.Count; i++)
        {
            var t = patrollers[i];
            bool alreadyPatrol = _job.TryGetValue(t, out var prevJob) && prevJob == Occupation.Patrol && _patrolHex.ContainsKey(t);
            int hex = alreadyPatrol ? _patrolHex[t] : (i % OuterHexCount);
            if (!alreadyPatrol)
                PlaceOnPatrol(t, hex);
            _job[t] = Occupation.Patrol;
            _patrolHex[t] = hex;
            BindOccupation(t, Occupation.Patrol, hex);
        }
        for (int i = 0; i < others.Count; i++)
        {
            var t = others[i];
            _job[t] = Occupation.Free;
            _patrolHex.Remove(t);
            BindOccupation(t, Occupation.Free, 0);
        }
    }

    public void GetOccupation(Transform t, out Occupation job, out int hex)
    {
        if (t == null || !_job.TryGetValue(t, out job)) job = Occupation.Free;
        if (t == null || !_patrolHex.TryGetValue(t, out hex)) hex = 0;
    }

    public Vector3 DenPoint()
    {
        if (den != null) return den.Position;
        var stream = FindObjectOfType<LocationStream>();
        if (stream != null)
        {
            int q, r;
            HowlingCenterSmall(out q, out r);
            return stream.HexToWorld(q, r);
        }
        return transform.position;
    }

    public Vector3 HexCenter(int q, int r)
    {
        var stream = FindObjectOfType<LocationStream>();
        if (stream != null) return stream.HexToWorld(q, r);
        if (!_warnedNoStream)
        {
            _warnedNoStream = true;
            Debug.LogWarning("WerewolfPackManager: LocationStream не найден, гекс пущи посчитан формулой.");
        }
        float hexSize = CurrentHexSize();
        return new Vector3(hexSize * (Mathf.Sqrt(3f) * q + Mathf.Sqrt(3f) * 0.5f * r), 0f, hexSize * 1.5f * r);
    }

    static readonly int[] _dq = { 1, 1, 0, -1, -1, 0 };
    static readonly int[] _dr = { 0, -1, -1, 0, 1, 1 };

    public const int OuterHexCount = 6;
    public const int PointsPerHex = 8; // 6 по краю + 2 возврат со смещением

    public int PatrolPointCount => OuterHexCount * PointsPerHex;

    /// <summary>Точка маршрута: hexIndex 0..5 — внешний гекс, pointIndex 0..7 — по краю потом возврат.</summary>
    public Vector3 PatrolPoint(int hexIndex, int pointIndex = 0)
    {
        hexIndex = Mathf.Abs(hexIndex) % OuterHexCount;
        pointIndex = Mathf.Abs(pointIndex) % PointsPerHex;
        // внешний гекс = сосед центра семёрки пущи, мир через HexToWorld
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        int h = Mathf.Abs(hexIndex) % 6;
        int oq = cq + _dq[h];
        int or = cr + _dr[h];
        var c = HexCenter(oq, or);
        float size = CurrentHexSize();
        float edgeR = size * 0.72f;

        // точка 0 = центр внешнего гекса, 1..5 по краю в стороны реальных соседей
        if (pointIndex == 0)
            return c;
        if (pointIndex < 6)
            return EdgePoint(c, oq, or, pointIndex, edgeR);

        // возврат к старту не строго через середину: два смещённых шага между реальными точками 5 и 0
        var start = c; // точка 0 = центр гекса
        var last = EdgePoint(c, oq, or, 5, edgeR);  // точка 5
        Vector3 midDir = (start - last).normalized;
        Vector3 side = new Vector3(-midDir.z, 0f, midDir.x);
        float off = size * 0.28f;
        if (pointIndex == 6)
            return Vector3.Lerp(last, start, 0.35f) + side * off;
        return Vector3.Lerp(last, start, 0.7f) - side * (off * 0.6f);
    }

    /// <summary>Точка у края гекса (oq,or) в направлении реального соседа dirIndex (_dq/_dr), на расстоянии dist.</summary>
    Vector3 EdgePoint(Vector3 center, int oq, int or, int dirIndex, float dist)
    {
        var dir = HexCenter(oq + _dq[dirIndex], or + _dr[dirIndex]) - center;
        dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) return center;
        return center + dir.normalized * dist;
    }
    public int NextPatrolPoint(int pointIndex) => (Mathf.Abs(pointIndex) + 1) % PointsPerHex;

    Vector3 OuterHexCenter(int hexIndex)
    {
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        int i = Mathf.Abs(hexIndex) % 6;
        return HexCenter(cq + _dq[i], cr + _dr[i]);
    }

    void HowlingCenterSmall(out int q, out int r)
    {
        int hq = RegionLayout.Howling.x;
        int hr = RegionLayout.Howling.y;
        if (hq == 0 && hr == 0)
        {
            hq = RegionHexMap.HowlingQ;
            hr = RegionHexMap.HowlingR;
        }
        // центр семёрки: единый источник RegionLayout.CenterSmall (для (2,-1) это (5,-1))
        var c = RegionLayout.CenterSmall(hq, hr);
        q = c.x;
        r = c.y;
    }

    bool _warnedNoHexSize;

    float CurrentHexSize()
    {
        // тот же источник, что у местности: LocationStream.hexSize,
        // в редакторе/без стрима: HexSpawnRequest.HexWorldSize, затем RegionHexMap.hexWorldSize
        var stream = FindObjectOfType<LocationStream>();
        if (stream != null && stream.hexSize > 10f) return stream.hexSize;
        if (HexSpawnRequest.HexWorldSize > 10f) return HexSpawnRequest.HexWorldSize;
        var map = FindObjectOfType<RegionHexMap>();
        if (map != null && map.hexWorldSize > 10f) return map.hexWorldSize;
        if (!_warnedNoHexSize)
        {
            _warnedNoHexSize = true;
            Debug.LogWarning("WerewolfPackManager: размер гекса не найден (нет LocationStream/RegionHexMap), беру 100.");
        }
        return 100f;
    }

    public struct HexIntel
    {
        public int status; // 0 чисто, 1 след, 2 контакт
        public Vector3 pos;
        public float time;
    }
    HexIntel[] _intel = new HexIntel[OuterHexCount];

    public void ReportHex(int hexIndex, int status, Vector3 pos)
    {
        if (hexIndex < 0 || hexIndex >= OuterHexCount) return;
        _intel[hexIndex].status = status;
        _intel[hexIndex].pos = pos;
        _intel[hexIndex].time = Time.time;
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record != null && record.occupation == Occupation.Patrol && record.hexIndex == hexIndex)
                record.status = status;
        }
    }

    public HexIntel GetIntel(int hexIndex)
    {
        if (hexIndex < 0 || hexIndex >= OuterHexCount) return default;
        return _intel[hexIndex];
    }

    public int NeighborHex(int hexIndex, int dir)
    {
        // dir = -1 или +1 по кольцу внешних
        return (hexIndex + dir + OuterHexCount) % OuterHexCount;
    }

    bool PlaceOnPatrol(Transform t, int slot)
    {
        if (t == null) return false;
        int hex = slot % OuterHexCount;
        var p = PatrolPoint(hex, 0);
        var stream = FindObjectOfType<LocationStream>();
        bool chunkReady = stream == null || stream.HasBuiltChunk(p);
        if (stream != null && chunkReady)
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
        else if (stream == null)
        {
            Debug.LogWarning("WerewolfPackManager: нет LocationStream, патрульная точка без высоты земли.");
            p.y = t.position.y;
        }

        var record = EnsureVirtual(t);
        record.occupation = Occupation.Patrol;
        record.hexIndex = hex;
        record.pointIndex = 0;
        record.virtualPosition = p;
        record.transform = t;

        if (chunkReady)
        {
            p = TreeSafe(t.gameObject, p, t);
            var cc = t.GetComponent<CharacterController>();
            var dutyCheck = t.GetComponent<WolfDuty>();
            bool restoreCc = cc != null && (cc.enabled || (dutyCheck != null && dutyCheck.live));
            if (cc != null) cc.enabled = false;
            if (t.gameObject.activeInHierarchy)
            {
                t.position = p;
                Physics.SyncTransforms();
            }
            if (cc != null && restoreCc) cc.enabled = true;
            record.isMaterialized = t.gameObject.activeInHierarchy;
            record.virtualPosition = p;
        }

        var duty = t.GetComponent<WolfDuty>();
        if (duty != null) duty.BeginPatrol(hex);
        return true;
    }

    void SyncVirtualWolves()
    {
        if (alphaTransform != null)
            EnsureVirtual(alphaTransform);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null || IsRestingBody(w.Transform)) continue;
            EnsureVirtual(w.Transform);
        }
    }

    VirtualWolf EnsureVirtual(Transform t)
    {
        if (t == null) return null;
        var existing = FindVirtual(t);
        if (existing != null) return existing;
        var record = new VirtualWolf
        {
            id = ++_nextVirtualId,
            occupation = Occupation.Free,
            hexIndex = 0,
            pointIndex = 0,
            virtualPosition = t.position,
            status = 0,
            isMaterialized = t.gameObject.activeInHierarchy,
            transform = t,
            mode = PresenceMode.Live
        };
        if (_job.TryGetValue(t, out var job))
            record.occupation = job;
        if (_patrolHex.TryGetValue(t, out var hex))
            record.hexIndex = hex;
        _virtualWolves.Add(record);
        return record;
    }

    VirtualWolf FindVirtual(Transform t)
    {
        if (t == null) return null;
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record != null && record.transform == t)
                return record;
        }
        return null;
    }

    void ForgetVirtual(Transform t)
    {
        if (t == null) return;
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            if (_virtualWolves[i] != null && _virtualWolves[i].transform == t)
                _virtualWolves.RemoveAt(i);
        }
        if (RemoveRestingBody(t))
            SetRestingCount(GetRestingCount() - 1);
    }

    void BindOccupation(Transform t, Occupation job, int hex)
    {
        var record = EnsureVirtual(t);
        if (record == null) return;
        record.occupation = job;
        if (job == Occupation.Patrol)
            record.hexIndex = hex % OuterHexCount;
    }

    int HexRing(Vector3 world, LocationStream stream)
    {
        if (stream == null)
        {
            float d = Vector3.Distance(world, _zoneCenter);
            if (d <= presenceRadius) return 0;
            if (d <= presenceRadius * 2f) return 2;
            return 3;
        }
        Vector2Int hex = stream.WorldToHex(world);
        int dq = hex.x - stream.CurrentHexQ;
        int dr = hex.y - stream.CurrentHexR;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
    }

    static PresenceMode ModeForRing(int ring)
    {
        if (ring <= 1) return PresenceMode.Live;
        if (ring == 2) return PresenceMode.Abstract;
        return PresenceMode.Virtual;
    }

    void ApplyPresenceMode(VirtualWolf record, LocationStream stream)
    {
        if (record == null) return;
        if (record.isMaterialized && record.transform != null)
            record.virtualPosition = record.transform.position;

        PresenceMode want = ModeForRing(HexRing(record.virtualPosition, stream));
        bool hadBody = record.isMaterialized && record.transform != null && record.transform.gameObject.activeSelf;
        record.mode = want;

        if (want == PresenceMode.Virtual)
        {
            DematerializeRecord(record);
            return;
        }

        if (!hadBody)
            MaterializeRecord(record, stream);

        if (record.transform == null) return;
        record.isMaterialized = true;
        var duty = record.transform.GetComponent<WolfDuty>();
        if (duty == null) duty = record.transform.gameObject.AddComponent<WolfDuty>();
        duty.SetLive(want == PresenceMode.Live);
    }

    void DematerializeRecord(VirtualWolf record)
    {
        if (record.transform != null)
        {
            if (record.transform.gameObject.activeSelf)
                record.virtualPosition = record.transform.position;
            var duty = record.transform.GetComponent<WolfDuty>();
            if (duty != null) duty.SetLive(false);
            if (record.transform.gameObject.activeSelf)
                record.transform.gameObject.SetActive(false);
        }
        record.isMaterialized = false;
    }

    void MaterializeRecord(VirtualWolf record, LocationStream stream)
    {
        Vector3 p = record.virtualPosition;
        if (stream != null && stream.HasBuiltChunk(p))
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
        p = TreeSafe(record.transform != null ? record.transform.gameObject : wolfPrefab, p, record.transform);

        if (record.transform == null)
        {
            if (wolfPrefab == null) return;
            _skipVirtualRegister = true;
            var go = Instantiate(wolfPrefab, p, Quaternion.identity);
            _skipVirtualRegister = false;
            var cc = go.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            if (go.GetComponent<WolfDuty>() == null)
                go.AddComponent<WolfDuty>();
            record.transform = go.transform;
        }
        else if (!record.transform.gameObject.activeSelf)
            record.transform.gameObject.SetActive(true);

        var body = record.transform.GetComponent<CharacterController>();
        if (body != null) body.enabled = false;
        record.transform.position = p;
        record.virtualPosition = p;
        record.isMaterialized = true;
        SetOccupation(record.transform, record.occupation, record.hexIndex);
        if (record.occupation == Occupation.Patrol)
        {
            var duty = record.transform.GetComponent<WolfDuty>();
            if (duty != null) duty.BeginPatrol(record.hexIndex);
        }
    }

    public void SetOccupation(Transform t, Occupation job, int hex)
    {
        if (t == null) return;
        _job[t] = job;
        if (job == Occupation.Patrol)
            _patrolHex[t] = Mathf.Abs(hex) % OuterHexCount;
        else
            _patrolHex.Remove(t);
        BindOccupation(t, job, hex);
    }

    int GetRestingCount()
    {
        if (den != null) return Mathf.Max(0, den.restingCount);
        return Mathf.Max(0, _restingFallback);
    }

    void SetRestingCount(int n)
    {
        n = Mathf.Max(0, n);
        _restingFallback = n;
        if (den == null) den = FindObjectOfType<WolfDenPoint>();
        if (den != null) den.restingCount = n;
    }

    bool IsRestingBody(Transform t)
    {
        if (t == null) return false;
        for (int i = 0; i < _restingPool.Count; i++)
            if (_restingPool[i] == t) return true;
        return false;
    }

    bool IsDataOnly(Transform t)
    {
        var record = FindVirtual(t);
        return record != null && !record.isMaterialized;
    }

    bool RemoveRestingBody(Transform t)
    {
        if (t == null) return false;
        for (int i = _restingPool.Count - 1; i >= 0; i--)
        {
            if (_restingPool[i] != t) continue;
            _restingPool.RemoveAt(i);
            return true;
        }
        return false;
    }

    void CollapseDistantResting(LocationStream stream)
    {
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            var record = _virtualWolves[i];
            if (record == null) continue;
            if (record.occupation != Occupation.Free && record.occupation != Occupation.Retinue)
                continue;
            if (record.transform != null && IsAlphaTransform(record.transform))
                continue;
            if (record.isMaterialized && record.transform != null)
                record.virtualPosition = record.transform.position;
            if (HexRing(record.virtualPosition, stream) < 3) continue;
            CollapseIntoDen(record);
        }
    }

    void CollapseIntoDen(VirtualWolf record)
    {
        if (record.transform != null)
        {
            var duty = record.transform.GetComponent<WolfDuty>();
            if (duty != null) duty.SetLive(false);
            if (record.transform.gameObject.activeSelf)
                record.transform.gameObject.SetActive(false);
            if (!IsRestingBody(record.transform))
                _restingPool.Add(record.transform);
            _job.Remove(record.transform);
            _patrolHex.Remove(record.transform);
        }
        _virtualWolves.Remove(record);
        SetRestingCount(GetRestingCount() + 1);
    }

    void ExpandRestingNearDen(LocationStream stream)
    {
        Vector3 denPos = DenPoint();
        if (HexRing(denPos, stream) >= 3) return;
        int need = GetRestingCount();
        for (int n = 0; n < need; n++)
        {
            if (!MaterializeOneResting(stream, denPos))
                break;
        }
    }

    bool MaterializeOneResting(LocationStream stream, Vector3 denPos)
    {
        Vector3 p = denPos + Random.insideUnitSphere * 8f;
        p.y = denPos.y;
        if (stream != null && stream.HasBuiltChunk(p))
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
        p = TreeSafe(wolfPrefab, p);

        Transform t = null;
        if (_restingPool.Count > 0)
        {
            t = _restingPool[_restingPool.Count - 1];
            _restingPool.RemoveAt(_restingPool.Count - 1);
            if (t == null)
            {
                SetRestingCount(GetRestingCount() - 1);
                return true;
            }
            t.gameObject.SetActive(true);
            var cc = t.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            t.position = p;
        }
        else if (wolfPrefab != null)
        {
            _skipVirtualRegister = true;
            var go = Instantiate(wolfPrefab, p, Quaternion.identity);
            _skipVirtualRegister = false;
            var cc = go.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            if (go.GetComponent<WolfDuty>() == null)
                go.AddComponent<WolfDuty>();
            t = go.transform;
        }
        else
            return false;

        var record = EnsureVirtual(t);
        record.occupation = Occupation.Free;
        record.hexIndex = 0;
        record.pointIndex = 0;
        record.virtualPosition = p;
        record.transform = t;
        record.isMaterialized = true;
        record.mode = ModeForRing(HexRing(p, stream));
        SetOccupation(t, Occupation.Free, 0);
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null) duty = t.gameObject.AddComponent<WolfDuty>();
        duty.SetLive(record.mode == PresenceMode.Live);
        SetRestingCount(GetRestingCount() - 1);
        return true;
    }

    void TickVirtualAdvance()
    {
        if (Time.time < _nextVirtualAdvance) return;
        _nextVirtualAdvance = Time.time + Mathf.Max(0.2f, virtualAdvanceInterval);
        AdvanceVirtual();
    }

    public void AdvanceVirtual()
    {
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record == null || record.mode != PresenceMode.Virtual) continue;
            // Виртуальный охотник (далеко от игрока): идёт по охотничьей тропе от virtualPosition.
            if (record.occupation == Occupation.Hunter)
            {
                Vector3 hp = record.virtualPosition;
                if (HunterTrailNetwork.AdvanceVirtualHunter(record.id, record.transform, ref hp,
                        Mathf.Max(0.2f, virtualAdvanceInterval), 3.1f))
                    record.virtualPosition = hp;
                continue;
            }
            if (record.occupation != Occupation.Patrol) continue;
            int prevPoint = record.pointIndex;
            var loopNet = WolfTrailNetwork.Instance;
            if (loopNet == null || !loopNet.TryNextPatrolIndex(record.hexIndex, record.pointIndex, out record.pointIndex))
                record.pointIndex = NextPatrolPoint(record.pointIndex);
            bool finishedLoop = record.pointIndex == 0 && prevPoint != 0;
            if (finishedLoop && Random.value < virtualHexHopChance)
            {
                int dir = Random.value < 0.5f ? -1 : 1;
                record.hexIndex = NeighborHex(record.hexIndex, dir);
                record.pointIndex = 0;
                if (record.transform != null)
                    _patrolHex[record.transform] = record.hexIndex;
            }
            Vector3 p = PatrolPoint(record.hexIndex, record.pointIndex);
            var trailNet = WolfTrailNetwork.Instance;
            if (trailNet != null && trailNet.TryGetPatrolPoint(record.hexIndex, record.pointIndex, out var tp, out _))
                p = tp;
            if (record.isMaterialized && record.transform != null)
                p.y = record.transform.position.y;
            else
                p.y = record.virtualPosition.y;
            record.virtualPosition = p;
        }
    }

    public Vector3 HunterPoint(Vector3 from)
    {
        // вне кольца патруля: второй ряд гексов, дальше только если есть след
        int i = Random.Range(0, 6);
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        int q = cq + _dq[i] * 2;
        int r = cr + _dr[i] * 2;
        return HexCenter(q, r);
    }

    public Vector3 RetinuePoint(Transform wolf)
    {
        var a = alphaTransform != null ? alphaTransform.position : DenPoint();
        return a + wolf.right * 4f - wolf.forward * 3f;
    }

    public Vector3 TerritoryPoint()
    {
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        var c = HexCenter(cq, cr);
        var o = Random.insideUnitSphere * 70f;
        o.y = 0f;
        return c + o;
    }

    /// <summary>Не в стволе/коллайдере дерева: ближайшее свободное место (SpawnSafety). Выкл. — точка как есть.</summary>
    Vector3 TreeSafe(GameObject body, Vector3 p, Transform ignore = null)
    {
        if (!avoidTreesOnSpawn) return p;
        return SpawnSafety.ClearPosFor(body, p, treeSearchRadius, ignore);
    }

    /// <summary>Точка спавна в одном из семи гексов пущи (центр + шесть соседей).</summary>
    public Vector3 TerritorySpawnPoint(int index)
    {
        int cq, cr;
        HowlingCenterSmall(out cq, out cr);
        int slot = Mathf.Abs(index) % 7;
        int q = cq, r = cr;
        if (slot > 0)
        {
            q = cq + _dq[slot - 1];
            r = cr + _dr[slot - 1];
        }
        var c = HexCenter(q, r);
        float size = CurrentHexSize();
        var o = Random.insideUnitSphere * (size * 0.4f);
        o.y = 0f;
        return c + o;
    }

    public Vector3 BorderPoint()
    {
        return PatrolPoint(Random.Range(0, OuterHexCount), 0);
    }
}
