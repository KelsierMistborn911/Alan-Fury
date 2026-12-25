using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ИИ баньши: наземный патруль в пределах одного гекса (BansheeDenPoint),
/// ближний бой через HumanoidCombat (TryHoldAttack / TryLightForm)
/// и крики через BansheeScream (круговой спец и конусный — расчёт только в момент каста).
/// </summary>
public class BansheeBrain : MonoBehaviour
{
    public enum State { Patrol, Chase, Melee, CastingScream, ReturnHome }

    [Header("Ссылки (пусто — найдутся на объекте / в сцене)")]
    public HumanoidLocomotion locomotion;
    public HumanoidCombat combat;
    public PlayerResources resources;
    public BansheeScream scream;
    public BansheeDenPoint den;

    [Header("Территория (запасной радиус без BansheeDenPoint)")]
    [Tooltip("Используется только если в сцене нет BansheeDenPoint.")]
    public float fallbackTerritoryRadius = 45f;
    [Tooltip("Дистанция обнаружения цели, когда цель уже внутри гекса баньши + буфер.")]
    public float aggroSightRange = 32f;
    [Tooltip("Дополнительный отступ поводка при возврате домой.")]
    public float leashExtraMargin = 8f;

    [Header("Патруль (по земле)")]
    public float patrolWaitMin = 2f;
    public float patrolWaitMax = 5f;
    public float waypointReach = 2.2f;
    public float repathInterval = 0.75f;

    [Header("Ближний бой (HumanoidCombat)")]
    public float meleeRange = 2.5f;
    public float meleeInterval = 1.15f;
    [Tooltip("Шанс заряженного удара TryHoldAttack вместо быстрого TryLightForm.")]
    [Range(0f, 1f)] public float holdAttackChance = 0.4f;
    public float holdDurationMin = 0.35f;
    public float holdDurationMax = 0.65f;

    [Header("Крики (телеграф → разовый каст)")]
    public float coneMinRange = 4.5f;
    public float coneMaxRange = 18f;
    public float coneWindup = 0.45f;
    public float radialTriggerRange = 6.5f;
    public float radialWindup = 0.6f;

    [Header("Отладка")]
    public bool logState;

    public State CurrentState { get; private set; } = State.Patrol;

    Vector3 _fallbackHome;
    Vector3 _patrolTarget;
    bool _hasPatrolTarget;
    float _patrolWaitUntil;

    Transform _target;
    float _nextAttackTime;
    bool _holdingAttack;
    float _releaseHoldAt;
    int _lightFormIndex;

    bool _pendingRadialScream;
    float _screamCastAt;
    Vector3 _screamDir;

    Pathfinder _pathfinder;
    readonly List<Vector3> _path = new List<Vector3>(32);
    int _pathIndex;
    float _nextRepathTime;
    float _lastHealth = -1f;
    bool _wasHurtRecently;
    float _hurtFlagUntil;

    static readonly HumanoidCombat.AttackForm[] LightForms =
    {
        HumanoidCombat.AttackForm.SlashLeft,
        HumanoidCombat.AttackForm.SlashRight,
        HumanoidCombat.AttackForm.Thrust
    };

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<HumanoidLocomotion>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();
        if (resources == null) resources = GetComponent<PlayerResources>();
        if (scream == null) scream = GetComponent<BansheeScream>();
        _fallbackHome = transform.position;
    }

    void Start()
    {
        if (den == null)
            den = BansheeDenPoint.Instance != null ? BansheeDenPoint.Instance : FindObjectOfType<BansheeDenPoint>();
        _pathfinder = FindObjectOfType<Pathfinder>();
        if (resources != null) _lastHealth = resources.CurrentHealth;
        PickNextPatrolPoint();
    }

    void Update()
    {
        if (resources != null && resources.IsDead)
        {
            StopAllActions();
            return;
        }

        TrackIncomingDamage();
        TickHeldAttack();

        if (CurrentState == State.CastingScream)
        {
            TickScreamWindup();
            return;
        }

        // Поиск / проверка цели строго в рамках одного гекса + буфер
        UpdateTarget();

        if (_target == null)
        {
            if (CurrentState != State.Patrol && CurrentState != State.ReturnHome)
                SetState(IsInsideHome(transform.position, 0f) ? State.Patrol : State.ReturnHome);
        }
        else
        {
            if (!IsInsideHome(transform.position, leashExtraMargin)
                || !IsInsideHome(_target.position, leashExtraMargin))
            {
                _target = null;
                CancelHeldAttackIfAny();
                SetState(State.ReturnHome);
            }
            else if (CurrentState == State.Patrol || CurrentState == State.ReturnHome)
            {
                SetState(State.Chase);
            }
        }

        switch (CurrentState)
        {
            case State.Patrol:
                TickPatrol();
                break;
            case State.ReturnHome:
                TickReturnHome();
                break;
            case State.Chase:
                TickChase();
                break;
            case State.Melee:
                TickMelee();
                break;
        }
    }

    void TrackIncomingDamage()
    {
        if (resources == null) return;
        if (_lastHealth > 0f && resources.CurrentHealth < _lastHealth - 0.1f)
        {
            _wasHurtRecently = true;
            _hurtFlagUntil = Time.time + 3f;
        }
        _lastHealth = resources.CurrentHealth;
        if (_wasHurtRecently && Time.time > _hurtFlagUntil)
            _wasHurtRecently = false;
    }

    void UpdateTarget()
    {
        // Проверяем текущую цель
        if (_target != null)
        {
            var res = _target.GetComponent<PlayerResources>() ?? _target.GetComponentInParent<PlayerResources>();
            if (res == null || !res.IsAlive) _target = null;
        }

        if (_target != null) return;

        Transform selfRoot = transform.root;
        Transform best = null;
        float bestDistSq = aggroSightRange * aggroSightRange;

        var reg = PlayerRegistry.Instance;
        if (reg != null && reg.Count > 0)
        {
            var list = reg.Players;
            for (int i = 0; i < list.Count; i++)
            {
                var tr = list[i];
                if (tr == null || tr.root == selfRoot) continue;
                var res = tr.GetComponent<PlayerResources>() ?? tr.GetComponentInParent<PlayerResources>();
                if (res == null || !res.IsAlive) continue;
                if (!IsInsideHome(tr.position, 0f)) continue;

                float d2 = FlatDistSq(transform.position, tr.position);
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    best = tr;
                }
            }
        }
        else
        {
            var players = FindObjectsOfType<PlayerResources>();
            for (int i = 0; i < players.Length; i++)
            {
                var res = players[i];
                if (res == null || res.transform.root == selfRoot || !res.IsAlive) continue;
                if (!IsInsideHome(res.transform.position, 0f)) continue;

                float d2 = FlatDistSq(transform.position, res.transform.position);
                if (d2 < bestDistSq)
                {
                    bestDistSq = d2;
                    best = res.transform;
                }
            }
        }

        _target = best;
    }

    void TickPatrol()
    {
        if (!_hasPatrolTarget)
        {
            if (Time.time < _patrolWaitUntil)
            {
                StopMove();
                return;
            }
            PickNextPatrolPoint();
        }

        float dist = FlatDist(transform.position, _patrolTarget);
        if (dist <= waypointReach)
        {
            _hasPatrolTarget = false;
            _patrolWaitUntil = Time.time + Random.Range(patrolWaitMin, patrolWaitMax);
            StopMove();
            return;
        }

        MoveOnGround(_patrolTarget, gaitLevel: 0);
    }

    void TickReturnHome()
    {
        Vector3 home = HomeCenter;
        float dist = FlatDist(transform.position, home);
        if (IsInsideHome(transform.position, -8f) || dist <= 6f)
        {
            PickNextPatrolPoint();
            SetState(State.Patrol);
            return;
        }

        MoveOnGround(home, gaitLevel: 1);
    }

    void TickChase()
    {
        if (_target == null)
        {
            SetState(State.Patrol);
            return;
        }

        EnsureArmed();

        float dist = FlatDist(transform.position, _target.position);
        Vector3 toTarget = FlatDir(transform.position, _target.position);

        // Приоритет 1: круговой спец-крик вблизи (особенно если ранили)
        if (scream != null && scream.CanCastRadial && dist <= radialTriggerRange && (_wasHurtRecently || dist <= radialTriggerRange * 0.75f))
        {
            BeginScreamWindup(isRadial: true, toTarget);
            return;
        }

        // Приоритет 2: конусный крик на средней дистанции
        if (scream != null && scream.CanCastCone && dist >= coneMinRange && dist <= coneMaxRange)
        {
            BeginScreamWindup(isRadial: false, toTarget);
            return;
        }

        if (dist <= meleeRange)
        {
            SetState(State.Melee);
            return;
        }

        MoveOnGround(_target.position, gaitLevel: 1);
    }

    void TickMelee()
    {
        if (_target == null)
        {
            SetState(State.Patrol);
            return;
        }

        EnsureArmed();

        float dist = FlatDist(transform.position, _target.position);
        Vector3 toTarget = FlatDir(transform.position, _target.position);

        // Круговой спец-крик в ближнем бою, когда откатился и прижали
        if (!_holdingAttack && (combat == null || !combat.IsInAttackPipeline)
            && scream != null && scream.CanCastRadial && dist <= radialTriggerRange && _wasHurtRecently)
        {
            BeginScreamWindup(isRadial: true, toTarget);
            return;
        }

        if (dist > meleeRange + 0.85f && !_holdingAttack)
        {
            SetState(State.Chase);
            return;
        }

        if (locomotion != null)
        {
            locomotion.SetFace(toTarget);
            // Подшагиваем, если чуть дальше идеальной дистанции
            if (dist > meleeRange * 0.82f)
                locomotion.SetMove(toTarget, 0, false);
            else
                locomotion.SetMove(Vector3.zero, 0, false);
        }

        if (combat == null || _holdingAttack || combat.IsInAttackPipeline || combat.IsInShock)
            return;

        if (Time.time < _nextAttackTime)
            return;

        bool started;
        if (Random.value < holdAttackChance)
        {
            started = combat.TryHoldAttack();
            if (started)
            {
                _holdingAttack = true;
                _releaseHoldAt = Time.time + Random.Range(holdDurationMin, holdDurationMax);
            }
        }
        else
        {
            var form = LightForms[_lightFormIndex % LightForms.Length];
            _lightFormIndex++;
            started = combat.TryLightForm(form);
        }

        if (started)
            _nextAttackTime = Time.time + meleeInterval;
    }

    void TickHeldAttack()
    {
        if (!_holdingAttack) return;
        if (combat == null)
        {
            _holdingAttack = false;
            return;
        }
        if (Time.time >= _releaseHoldAt)
        {
            combat.ReleaseAttack();
            _holdingAttack = false;
        }
    }

    void CancelHeldAttackIfAny()
    {
        if (!_holdingAttack) return;
        _holdingAttack = false;
        if (combat != null) combat.CancelCharge();
    }

    void BeginScreamWindup(bool isRadial, Vector3 dir)
    {
        CancelHeldAttackIfAny();
        StopMove();
        _pendingRadialScream = isRadial;
        _screamDir = dir.sqrMagnitude > 0.001f ? dir : transform.forward;
        _screamCastAt = Time.time + (isRadial ? radialWindup : coneWindup);
        if (locomotion != null)
            locomotion.SetFace(_screamDir);
        SetState(State.CastingScream);
    }

    void TickScreamWindup()
    {
        StopMove();
        if (_target != null && locomotion != null)
        {
            _screamDir = FlatDir(transform.position, _target.position);
            locomotion.SetFace(_screamDir);
        }

        if (Time.time < _screamCastAt) return;

        // Разовый расчёт крика строго в момент каста
        if (scream != null)
        {
            if (_pendingRadialScream)
            {
                scream.CastRadialScream(transform.position);
                _wasHurtRecently = false;
            }
            else
            {
                scream.CastConeScream(transform.position, _screamDir);
            }
        }

        _nextAttackTime = Mathf.Max(_nextAttackTime, Time.time + 0.6f);
        SetState(_target != null ? State.Chase : State.Patrol);
    }

    void MoveOnGround(Vector3 destination, int gaitLevel)
    {
        if (locomotion == null) return;

        Vector3 steerTarget = destination;
        float directDist = FlatDist(transform.position, destination);

        if (_pathfinder != null && directDist > 4f && _pathfinder.ContainsWorld(transform.position))
        {
            if (Time.time >= _nextRepathTime || _path.Count == 0)
            {
                _nextRepathTime = Time.time + repathInterval;
                _path.Clear();
                _pathIndex = 0;
                if (!_pathfinder.TryFindPath(transform.position, destination, _path))
                    _path.Clear();
            }

            while (_pathIndex < _path.Count && FlatDist(transform.position, _path[_pathIndex]) <= 1.25f)
                _pathIndex++;

            if (_pathIndex < _path.Count)
                steerTarget = _path[_pathIndex];
        }
        else
        {
            _path.Clear();
            _pathIndex = 0;
        }

        Vector3 dir = FlatDir(transform.position, steerTarget);
        locomotion.SetMove(dir, gaitLevel, false);
        if (dir.sqrMagnitude > 0.001f)
            locomotion.SetFace(dir);
    }

    void StopMove()
    {
        if (locomotion != null)
            locomotion.SetMove(Vector3.zero, 0, false);
    }

    void StopAllActions()
    {
        CancelHeldAttackIfAny();
        StopMove();
    }

    void EnsureArmed()
    {
        if (combat != null && !combat.IsArmed)
            combat.DrawAll();
    }

    void PickNextPatrolPoint()
    {
        if (den != null)
        {
            _patrolTarget = den.PickPatrolPoint();
        }
        else
        {
            float ang = Random.value * Mathf.PI * 2f;
            float dist = Mathf.Sqrt(Random.value) * Mathf.Max(6f, fallbackTerritoryRadius * 0.75f);
            _patrolTarget = _fallbackHome + new Vector3(Mathf.Cos(ang) * dist, 0f, Mathf.Sin(ang) * dist);
        }
        _hasPatrolTarget = true;
        _path.Clear();
        _pathIndex = 0;
    }

    Vector3 HomeCenter => den != null ? den.HexCenter : _fallbackHome;

    bool IsInsideHome(Vector3 pos, float extraMargin)
    {
        if (den != null)
            return den.IsInsideTerritory(pos, extraMargin);

        float limit = Mathf.Max(4f, fallbackTerritoryRadius + extraMargin);
        return FlatDistSq(pos, _fallbackHome) <= limit * limit;
    }

    void SetState(State next)
    {
        if (CurrentState == next) return;
        if (logState)
            Debug.Log($"BansheeBrain ({name}): {CurrentState} -> {next}");
        CurrentState = next;
    }

    static float FlatDistSq(Vector3 a, Vector3 b)
    {
        float dx = b.x - a.x;
        float dz = b.z - a.z;
        return dx * dx + dz * dz;
    }

    static float FlatDist(Vector3 a, Vector3 b) => Mathf.Sqrt(FlatDistSq(a, b));

    static Vector3 FlatDir(Vector3 from, Vector3 to)
    {
        Vector3 d = new Vector3(to.x - from.x, 0f, to.z - from.z);
        return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.zero;
    }
}
