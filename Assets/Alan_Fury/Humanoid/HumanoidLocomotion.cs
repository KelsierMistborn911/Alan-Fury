using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public struct GaitConfig
{
    public float speed;
    public float acceleration;
    public float deceleration;
    public float stepDistance;
    public float stepDuration;
    public float stepFrequency;
    public float stepHop;
}

/// <summary>
/// Мотор гуманоида (человек, скелет, игрок). Без Input / Camera.
/// Драйвер каждый кадр задаёт DesiredMoveDir + GaitLevel + FaceDir.
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class HumanoidLocomotion : MonoBehaviour
{
    [Header("Режимы движения")]
    public GaitConfig walk = new GaitConfig
    {
        speed = 12.2f,
        acceleration = 90f,
        deceleration = 80f,
        stepDistance = 2.1f,
        stepDuration = 0.20f,
        stepFrequency = 4.5f,
        stepHop = 0.04f
    };

    public GaitConfig run = new GaitConfig
    {
        speed = 10f,
        acceleration = 28f,
        deceleration = 20f,
        stepDistance = 1.75f,
        stepDuration = 0.18f,
        stepFrequency = 3.3f,
        stepHop = 0.05f
    };

    public GaitConfig sprint = new GaitConfig
    {
        speed = 12.5f,
        acceleration = 95f,
        deceleration = 55f,
        stepDistance = 1.85f,
        stepDuration = 0.20f,
        stepFrequency = 3.5f,
        stepHop = 0.06f
    };

    [Header("Боевые режимы движения")]
    public GaitConfig combatWalk = new GaitConfig
    {
        speed = 15.5f,
        acceleration = 90f,
        deceleration = 80f,
        stepDistance = 2.15f,
        stepDuration = 0.16f,
        stepFrequency = 6.0f,
        stepHop = 0.03f
    };

    public GaitConfig combatRun = new GaitConfig
    {
        speed = 14.9f,
        acceleration = 85f,
        deceleration = 70f,
        stepDistance = 2.25f,
        stepDuration = 0.20f,
        stepFrequency = 4.7f,
        stepHop = 0.04f
    };

    public GaitConfig combatSprint = new GaitConfig
    {
        speed = 12.5f,
        acceleration = 95f,
        deceleration = 55f,
        stepDistance = 2.05f,
        stepDuration = 0.20f,
        stepFrequency = 3.4f,
        stepHop = 0.05f
    };

    [Header("Скрытность")]
    public GaitConfig sneakWalk = new GaitConfig
    {
        speed = 2.2f,
        acceleration = 20f,
        deceleration = 30f,
        stepDistance = 0.55f,
        stepDuration = 0.44f,
        stepFrequency = 1.65f,
        stepHop = 0.02f
    };
    public GaitConfig sneakRun = new GaitConfig
    {
        speed = 5.0f,
        acceleration = 18f,
        deceleration = 22f,
        stepDistance = 0.85f,
        stepDuration = 0.31f,
        stepFrequency = 2.35f,
        stepHop = 0.03f
    };
    public GaitConfig sneakSprint = new GaitConfig
    {
        speed = 7.5f,
        acceleration = 14f,
        deceleration = 20f,
        stepDistance = 1.05f,
        stepDuration = 0.25f,
        stepFrequency = 2.9f,
        stepHop = 0.04f
    };

    [Header("Штраф за движение боком и спиной")]
    public float strafeAngle = 45f;
    public float backAngle = 135f;
    public float strafeSpeedMultiplier = 1f;
    public float backSpeedMultiplier = 1f;
    public float combatStrafeMultiplier = 1f;
    public float combatBackMultiplier = 1f;

    [Header("Уворот")]
    public float dodgeSpeed = 56f;
    public float dodgeStaminaCost = 20f;
    public float sprintStaminaPerSecond = 18f;
    public float dodgeDuration = 0.18f;
    public float dodgeCooldown = 0.5f;
    [Tooltip("Максимальный доворот WASD за секунду во время уворота.")]
    public float dodgeSteerDegrees = 180f;
    [Range(0f, 1f)]
    [Tooltip("Доля пиковой скорости, которая остаётся после уворота.")]
    public float dodgeExitCarry = 0.35f;
    [Tooltip("Неуязвимость в начале уворота (сек). Пока тело ещё в зоне удара.")]
    public float dodgeInvuln = 0.1f;
    [Tooltip("Минимальная дистанция автоуворота из зоны.")]
    public float dodgeAssistMin = 1.2f;
    [Tooltip("Максимальная дистанция автоуворота из зоны.")]
    public float dodgeAssistMax = 3.2f;
    [Tooltip("Запас за край зоны (м).")]
    public float dodgeAssistMargin = 0.4f;

    [Header("Перекат")]
    public float rollSpeed = 11f;
    public float rollDuration = 0.4f;
    public float rollCooldown = 1.2f;

    [Header("Телепорт (свет)")]
    public float teleportDistance = 5f;

    [Header("Инвеститурный свет")]
    public InvestitureLight investiture;

    [Header("Паркур (перепрыгивание)")]
    public LayerMask vaultLayers;
    public float vaultMaxHeight = 1.2f;
    public float vaultCheckDistance = 0.8f;
    public float vaultDuration = 0.45f;
    public float vaultForwardSpeed = 7f;
    public float vaultRise = 1.5f;
    public float vaultCooldown = 0.8f;

    [Header("Прочее")]
    [Tooltip("Старый Slerp-коэффициент. Не используется для лица — см. faceTurn*.")]
    public float rotationSpeed = 15f;
    [Tooltip("Старый Slerp-коэффициент спринта. Не используется для лица — см. sprintFaceTurn*.")]
    public float sprintTurnSpeed = 9f;
    [Tooltip("Время догона корпуса к цели (сек). 0.05–0.08 как TLOU / Max Payne.")]
    public float faceTurnSmooth = 0.055f;
    [Tooltip("Потолок поворота deg/s. 180° ≈ 0.25с.")]
    public float faceTurnRate = 720f;
    [Tooltip("Спринт: чуть больше инерции, чтобы не щёлкать на месте.")]
    public float sprintFaceTurnSmooth = 0.08f;
    public float sprintFaceTurnRate = 520f;
    public float sprintSteerDegrees = 170f;
    public float sprintAirSteer = 4f;
    public float stepAirSteer = 18f;
    [Tooltip("Боевой шаг в полёте почти не рулится.")]
    public float combatStepAirSteer = 6f;
    public float combatRedirectAngle = 32f;
    [Range(0f, 1f)] public float stepPlantFloor = 0.70f;
    public float stepRedirectAngle = 38f;
    public float turnSideKill = 90f;
    [Range(0.2f, 1f)] public float turnRecoverStart = 0.92f;
    [Range(0.2f, 1f)] public float sprintTurnRecoverStart = 0.66f;

    [Header("Занос на обычном беге")]
    [Tooltip("Время затухания старого импульса при резком развороте на беге (сек).")]
    public float runTurnInertia = 0.35f;
    [Tooltip("Время разгона до нормальной скорости бега в новом направлении (сек).")]
    public float runTurnAccelTime = 0.3f;
    [Tooltip("Минимальный угол смены направления (град), с которого включается занос.")]
    public float runTurnMinAngle = 40f;

    public float gravity = -20f;
    public float ultSpeedMult = 2f;
    public float ultHoverHeight = 0.5f;

    [Header("Анимация")]
    public Animator animator;
    public float moveThreshold = 0.15f;
    public float moveDirForwardAngle = 45f;
    public float turnInPlaceThreshold = 15f;
    public float walkStartDelay = 0f;
    [Range(0f, 1f)] public float walkStartSpeedFactor = 1f;
    public float mouseLookTimeout = 2f;

    [Header("Граница карты (опционально)")]
    public MapBoundary boundary;

    [Header("Проходимость (MapGrid)")]
    public MapGrid mapGrid;
    [Tooltip("Запас перед стволом по ходу движения (м).")]
    public float passabilityLookahead = 0.4f;
    [Tooltip("Множитель скорости на корнях/кустах. Ствол по-прежнему непроходим.")]
    [Range(0.5f, 1f)] public float roughSpeedMult = 0.78f;
    [Tooltip("Множитель частоты шага на трудной клетке.")]
    [Range(0.2f, 1f)] public float roughStepFreqMult = 0.6f;
    [Tooltip("Множитель длительности шага на трудной клетке.")]
    [Range(1f, 2f)] public float roughStepDurMult = 1.25f;
    [Tooltip("Подскок шага на трудной клетке (м), если у походки hop меньше.")]
    public float roughStepHop = 0.08f;
    [Tooltip("Время входа/выхода из трудной походки (с).")]
    public float roughBlendTime = 0.2f;
    private float _nextGridSearch;
    private float _roughFactor;
    private float _prevStepHopY;

    protected CharacterController Controller;
    protected HumanoidCombat Combat;
    protected RangedController Ranged;
    protected PlayerResources Resources;

    private Vector3 _velocity;
    private float _lungeLeft;
    private float _verticalVelocity;
    private GaitConfig _currentGait;
    private int _currentGaitLevel = 2;
    private bool _inCombat;
    private GaitConfig _stepSlowRef;
    private GaitConfig _stepFastRef;
    private float _walkStartTimer;
    private float _startTurnAngle;
    private bool _hadMoveInput;

    private bool _isDodging;
    private bool _isRolling;
    private Quaternion _rollLockRotation;
    private bool _rollRotationLocked;
    private float _maneuverTimer;
    private float _maneuverSpeed;
    private Vector3 _maneuverDir;
    private float _lastDodgeTime;
    private float _lastRollTime;
    private int _arcSign;
    private Vector3 _arcCenter;
    private float _lastDodgeEndTime = -99f;
    private bool _dodgeAssisted;

    public bool IsDodging => _isDodging;
    public bool IsRolling => _isRolling;
    public bool IsDodgeInvulnerable =>
        _isDodging && (dodgeDuration - _maneuverTimer) <= dodgeInvuln;
    public float DodgeTimeRemaining => _isDodging ? _maneuverTimer : 0f;
    public float DodgeProgress01 => _isDodging ? 1f - Mathf.Clamp01(_maneuverTimer / dodgeDuration) : 1f;
    public float TimeSinceDodgeEnd => Time.time - _lastDodgeEndTime;
    public float DodgeSpeedValue => dodgeSpeed;
    public bool HasDodgeThreat => FindDodgeThreat() != null;
    public float CurrentSpeed => _velocity.magnitude;
    public Vector3 RecoilDir => _recoilDir;
    public bool IsSneaking { get; private set; }
    public int CurrentGaitLevel => _currentGaitLevel;
    public bool IsDead { get; private set; }

    // ==================== Временное замедление (плевок призрака и др.) ====================

    float _slowUntil;
    float _slowMult = 1f;

    public void ApplySlow(float mult, float duration)
    {
        if (duration <= 0f || mult >= 1f) return;
        _slowUntil = Mathf.Max(_slowUntil, Time.time + duration);
        _slowMult = Mathf.Min(_slowMult, Mathf.Clamp(mult, 0.15f, 1f));
    }

    float SlowMult()
    {
        if (Time.time >= _slowUntil)
        {
            _slowMult = 1f;
            return 1f;
        }
        return _slowMult;
    }
    public void StopHorizontalVelocity()
    {
        _velocity = Vector3.zero;
        _lungeLeft = 0f;
    }

    private float _stuckTimer;
    private Vector3 _stuckDir;
    private float _stuckPullAccum;
    private float _stuckSpeedMult = 0.45f;
    private float _stuckForwardExtraMult = 0.25f;
    private float _stuckPullFreeTime = 0.22f;
    private Transform _embedTarget;
    private float _embedPull;

    public bool IsWeaponStuck => _stuckTimer > 0f;
    public bool IsClung { get; private set; }

    private Transform _clingPartner;
    private float _clingSpeedMult = 0.42f;
    private float _clingPull = 3.2f;

    public void SetClingPartner(Transform partner, float speedMult = 0.42f, float pull = 3.2f)
    {
        _clingPartner = partner;
        IsClung = partner != null;
        _clingSpeedMult = Mathf.Clamp(speedMult, 0.15f, 1f);
        _clingPull = Mathf.Max(0f, pull);
    }

    public void ClearClingPartner()
    {
        _clingPartner = null;
        IsClung = false;
    }

    // ==================== Внешнее складывающееся замедление (пни и др.) ====================

    private readonly Dictionary<int, float> _externalSlows = new Dictionary<int, float>(4);
    public float ExternalSlowMultiplier { get; private set; } = 1f;

    public void SetExternalSlow(int sourceId, float multiplier)
    {
        _externalSlows[sourceId] = Mathf.Clamp(multiplier, 0.2f, 1f);
        RecomputeExternalSlow();
    }

    public void ClearExternalSlow(int sourceId)
    {
        if (_externalSlows.Remove(sourceId))
            RecomputeExternalSlow();
    }

    public void ClearAllExternalSlows()
    {
        if (_externalSlows.Count == 0) return;
        _externalSlows.Clear();
        ExternalSlowMultiplier = 1f;
    }

    void RecomputeExternalSlow()
    {
        float m = 1f;
        foreach (var kv in _externalSlows)
            m *= kv.Value;
        ExternalSlowMultiplier = Mathf.Clamp(m, 0.2f, 1f);
    }

    public void EnterWeaponStuck(float duration, Vector3 embedDir,
        float speedMult = 0.45f, float forwardExtraMult = 0.25f, float pullFreeTime = 0.22f,
        Transform embedTarget = null, float embedPull = 0f)
    {
        embedDir.y = 0f;
        if (embedDir.sqrMagnitude < 0.01f) embedDir = transform.forward;
        _stuckDir = embedDir.normalized;
        _stuckTimer = Mathf.Max(0.1f, duration);
        _stuckPullAccum = 0f;
        _stuckSpeedMult = Mathf.Clamp(speedMult, 0.1f, 1f);
        _stuckForwardExtraMult = Mathf.Clamp(forwardExtraMult, 0.05f, 1f);
        _stuckPullFreeTime = Mathf.Max(0.05f, pullFreeTime);
        _embedTarget = embedTarget;
        _embedPull = Mathf.Max(0f, embedPull);
    }

    public void ClearWeaponStuck()
    {
        _stuckTimer = 0f;
        _stuckPullAccum = 0f;
        _embedTarget = null;
        _embedPull = 0f;
    }

    public void AddLungeSpeed(Vector3 dir, float speed, float hold = 0.18f)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f || speed <= 0f) return;
        _velocity = dir.normalized * speed;
        _lungeLeft = Mathf.Max(0.05f, hold);
    }

    private bool _altDash;
    public bool IsAltDashing => _altDash && _lungeLeft > 0.01f;

    public bool TryAltDash(Vector3 dir, float meters)
    {
        if (IsDead || _isDodging || _isRolling || _isVaulting) return false;
        if (_stuckTimer > 0f) return false;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f) return false;
        meters = Mathf.Clamp(meters, 0.12f, 10f);
        float dur = Mathf.Clamp(meters / (2f / 0.26f), 0.22f, 0.70f);
        _step.Cancel();
        _combatStepLock = false;
        _altDash = true;
        AddLungeSpeed(dir.normalized, meters / dur, dur);
        return true;
    }

    Vector3 AltDashStrafeDelta()
    {
        Vector3 input = DesiredMoveDir;
        input.y = 0f;
        if (input.sqrMagnitude < 0.04f) return Vector3.zero;
        Vector3 dash = _velocity;
        dash.y = 0f;
        if (dash.sqrMagnitude < 0.01f) return Vector3.zero;
        Vector3 dashN = dash.normalized;
        if (Vector3.Dot(input.normalized, dashN) < -0.25f)
            return Vector3.zero;
        Vector3 lateral = input - dashN * Vector3.Dot(input, dashN);
        lateral.y = 0f;
        if (lateral.sqrMagnitude < 0.0001f) return Vector3.zero;
        float speed = Mathf.Max(4f, combatWalk.speed);
        return lateral.normalized * speed * Time.deltaTime;
    }

    public bool IsStepping => _step != null && _step.IsActive;
    public bool IsCombatStepLocked => _combatStepLock && _step != null && _step.IsActive;
    public float CombatStepLength => Mathf.Max(0.8f, combatWalk.stepDistance);
    private bool _combatStepLock;

    /// <summary>Один боевой шаг в сторону. Не слайд. Пока шаг или кулдаун — отказ.</summary>
    public bool TryCombatStep(Vector3 worldDir, float travel = -1f, bool rush = false)
    {
        if (IsDead || _isDodging || _isRolling || _isVaulting) return false;
        if (_lungeLeft > 0.01f || _stuckTimer > 0f) return false;
        worldDir.y = 0f;
        if (worldDir.sqrMagnitude < 0.01f) return false;
        worldDir.Normalize();

        if (DesiredMoveDir.sqrMagnitude > 0.04f)
        {
            _combatStepLock = false;
            return false;
        }

        if (_step.IsActive)
            _step.Cancel();

        DesiredMoveDir = worldDir;
        _cmdSet = true;
        _combatStepLock = true;

        BeginCombatApproachStep(worldDir, rush);
        if (!_step.IsActive) return false;
        float cap = Mathf.Max(combatWalk.stepDistance, combatSprint.stepDistance, 8f);
        if (travel > 0.05f)
        {
            _stepTravel = Mathf.Clamp(travel, 0.35f, cap);
            float pace = rush
                ? Mathf.Max(sprint.speed, combatSprint.speed)
                : Mathf.Max(4f, combatWalk.speed);
            _stepDur = rush
                ? Mathf.Clamp(_stepTravel / Mathf.Max(8f, pace), 0.08f, 0.16f)
                : Mathf.Clamp(_stepTravel / pace, combatWalk.stepDuration, 0.28f);
            _step.OverrideTiming(_stepDur, _stepTravel);
        }
        return true;
    }

    void BeginCombatApproachStep(Vector3 dir, bool rush)
    {
        GaitConfig gait = rush ? combatSprint : combatWalk;
        if (rush)
        {
            gait.speed = Mathf.Max(gait.speed, sprint.speed);
            gait.stepDuration = Mathf.Min(gait.stepDuration, 0.16f);
        }
        _currentGait = gait;
        _stepSlowRef = gait;
        _stepFastRef = gait;
        BeginStep(dir);
    }

    private Vector3 _planarAssist;
    private Vector3 _recoilVel;
    private Vector3 _recoilDir;
    private float _recoilDecel = 26f;

    public void AddPlanarAssist(Vector3 velocity)
    {
        velocity.y = 0f;
        if (velocity.sqrMagnitude < 0.0001f) return;
        _planarAssist += velocity;
    }

    public void ApplyHitRecoil(Vector3 force, bool blocked)
    {
        force.y = 0f;
        if (force.sqrMagnitude < 0.0001f) return;
        if (_isDodging || _isRolling) return;

        float mass = Resources != null ? Mathf.Max(40f, Resources.mass) : 80f;
        float raw = force.magnitude * (80f / mass);
        bool heavy = raw >= 5.5f;
        float travel = heavy ? 0.85f : 0.45f;
        if (blocked) travel *= 0.4f;
        _recoilDecel = blocked ? 18f : 26f;
        float speed = Mathf.Sqrt(Mathf.Max(0.05f, 2f * _recoilDecel * travel));
        _recoilDir = force.normalized;
        _recoilVel = _recoilDir * speed;
    }

    /// <summary>Последняя команда движения (мир, горизонталь). Ноль — стоим.</summary>
    public Vector3 DesiredMoveDir { get; private set; }
    public Vector3 FaceDir { get; private set; }
    public Vector3 InputDirection => DesiredMoveDir;

    public void SnapRotationToTarget(Vector3 targetPosition)
    {
        if (_isRolling) return; // во время переката поворот заблокирован
        Vector3 look = targetPosition - transform.position;
        look.y = 0f;
        if (look.sqrMagnitude > 0.01f)
        {
            transform.rotation = Quaternion.LookRotation(look);
            _yawVel = 0f;
        }
    }

    private bool _isVaulting;
    private float _vaultTimer;
    private float _lastVaultTime;
    private Vector3 _vaultDir;

    private readonly StepController _step = new StepController();
    private Vector3 _stepDir;
    private float _stepTravel;
    private float _stepDur = 0.0001f;
    private float _stepHopAmt;
    private float _turnRecover = 1f;
    private bool _runTurnSkid;
    private float _runTurnSkidTime;
    private float _yawVel;

    private Transform LockTarget => Combat != null ? Combat.NearTarget : null;

    private bool _cmdSet;
    private bool _allowVault;

    public void SetMove(Vector3 worldDir, int gaitLevel, bool sneaking)
    {
        worldDir.y = 0f;
        DesiredMoveDir = worldDir.sqrMagnitude > 0.01f ? worldDir.normalized : Vector3.zero;
        _currentGaitLevel = Mathf.Clamp(gaitLevel, 1, 3);
        IsSneaking = sneaking;
        _allowVault = _currentGaitLevel == 3;
        _cmdSet = true;
    }

    public void SetFace(Vector3 worldDir)
    {
        worldDir.y = 0f;
        FaceDir = worldDir.sqrMagnitude > 0.01f ? worldDir.normalized : Vector3.zero;
    }

    public bool TryDodge(Vector3 worldDir)
    {
        if (IsDead || _isVaulting || _isDodging || _isRolling) return false;
        if (Time.time - _lastDodgeTime <= dodgeCooldown) return false;
        if (Combat != null && Combat.IsCharging) return false;
        worldDir.y = 0f;
        if (worldDir.sqrMagnitude < 0.01f) return false;
        if (Resources != null && !Resources.TrySpendOrSecondWind(dodgeStaminaCost))
            return false;
        _altDash = false;
        _lungeLeft = 0f;
        _maneuverDir = worldDir.normalized;
        float speed = dodgeSpeed;
        _dodgeAssisted = ResolveDodgeAssist(ref _maneuverDir, ref speed);
        if (!_dodgeAssisted)
            SetupLockManeuver(true);
        StartManeuver(speed, dodgeDuration, ref _isDodging, ref _lastDodgeTime);
        return true;
    }

    public bool TryRoll(Vector3 worldDir)
    {
        if (IsDead || _isVaulting || _isDodging || _isRolling) return false;
        if (Time.time - _lastRollTime <= rollCooldown) return false;
        if (Combat != null && Combat.IsCharging) return false;
        worldDir.y = 0f;
        if (worldDir.sqrMagnitude < 0.01f) worldDir = transform.forward;
        _maneuverDir = worldDir.normalized;
        SetupLockManeuver(false);
        StartManeuver(rollSpeed, rollDuration, ref _isRolling, ref _lastRollTime);
        if (Combat != null) Combat.ClearTarget();
        // Перекат: направление взгляда не меняем — держим исходный поворот до конца переката.
        _rollLockRotation = transform.rotation;
        _rollRotationLocked = true;
        _yawVel = 0f;
        ApplyManeuverAnimDirection(_maneuverDir);
        if (animator != null)
        {
            if (HasParam("Roll")) animator.SetTrigger("Roll");
            if (HasParam("Rolling")) animator.SetBool("Rolling", true);
        }
        return true;
    }

    public void Teleport(Vector3 worldDir)
    {
        worldDir.y = 0f;
        if (worldDir.sqrMagnitude < 0.01f) worldDir = transform.forward;
        _maneuverDir = worldDir.normalized;
        _lastRollTime = Time.time;
        _step.Cancel();
        if (Combat != null) Combat.ClearTarget();
        float dist = teleportDistance;
        if (investiture != null && investiture.IsEmpowered)
            dist *= investiture.TeleportDistanceMult;
        MoveHorizontal(_maneuverDir * dist);
    }

    protected virtual void Start()
    {
        Controller = GetComponent<CharacterController>();
        _currentGait = run;
        Combat = GetComponent<HumanoidCombat>();
        Ranged = GetComponent<RangedController>();
        Resources = GetComponent<PlayerResources>();
        if (Resources != null) Resources.onDeath += HandleDeath;

        if (boundary == null) boundary = GetComponent<MapBoundary>();
        if (investiture == null) investiture = GetComponentInChildren<InvestitureLight>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        CacheAnimParams();
    }

    private System.Collections.Generic.HashSet<string> _animParams;

    private void CacheAnimParams()
    {
        _animParams = new System.Collections.Generic.HashSet<string>();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (var p in animator.parameters) _animParams.Add(p.name);
    }

    protected bool HasParam(string name) =>
        animator != null && _animParams != null && _animParams.Contains(name);

    void OnDestroy()
    {
        ClearAllExternalSlows();
        if (Resources != null) Resources.onDeath -= HandleDeath;
    }

    void HandleDeath()
    {
        ClearAllExternalSlows();
        IsDead = true;
        _isDodging = false;
        _isRolling = false;
        if (HasParam("Death")) animator.SetTrigger("Death");
        if (HasParam("Moving")) animator.SetBool("Moving", false);
    }

    void LateUpdate()
    {
        if (IsDead)
        {
            _rollRotationLocked = false;
            ApplyGravity();
            return;
        }

        if (_isVaulting)
        {
            TickVault();
            return;
        }

        TickManeuver();

        if (_isDodging || _isRolling)
        {
            HoldRollRotation();
            ApplyGravity();
            return;
        }
        _rollRotationLocked = false;

        TickRoughTerrain();
        ApplyGait();
        TickWeaponStuck();
        TickEmbedPull();
        TickMovement();
        TickClingPull();
        TickRecoil();
        ApplyGravity();

        if (!_cmdSet)
            DesiredMoveDir = Vector3.zero;
        _cmdSet = false;
    }

    void TickWeaponStuck()
    {
        if (_stuckTimer <= 0f) return;
        _stuckTimer -= Time.deltaTime;
        if (_stuckTimer <= 0f)
            ClearWeaponStuck();
    }

    void TickEmbedPull()
    {
        if (_stuckTimer <= 0f || _embedTarget == null || _embedPull <= 0f) return;
        if (_isDodging || _isRolling) return;

        Vector3 to = _embedTarget.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.08f) return;
        Vector3 inward = to / dist;

        Vector3 input = DesiredMoveDir;
        if (input.sqrMagnitude > 0.04f && Vector3.Dot(input.normalized, inward) < -0.2f)
            return;

        AddPlanarAssist(inward * _embedPull);
    }

    void TickClingPull()
    {
        if (!IsClung || _clingPartner == null || _clingPull <= 0f) return;
        if (_isDodging || _isRolling) return;

        Vector3 to = _clingPartner.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.05f) return;
        Vector3 inward = to / dist;

        Vector3 input = DesiredMoveDir;
        bool backing = input.sqrMagnitude > 0.04f && Vector3.Dot(input.normalized, inward) < -0.2f;
        bool striking = Combat != null && Combat.IsInAttackPipeline;
        if (backing) return;
        if (!striking && input.sqrMagnitude > 0.04f)
        {
            // не в ту сторону — режем уже через speedMult; тянем только если бьёт или стоит
            if (Vector3.Dot(input.normalized, inward) < 0.2f) return;
        }

        AddPlanarAssist(inward * _clingPull);
    }

    protected void MoveHorizontal(Vector3 delta)
    {
        if (boundary != null && boundary.IsReady)
            delta = boundary.Constrain(transform.position, delta);

        delta = ApplyTerrainPassability(delta);
        Controller.Move(delta);
    }

    MapGrid ResolveMapGrid()
    {
        if (mapGrid == null && Time.time >= _nextGridSearch)
        {
            _nextGridSearch = Time.time + 2f;
            mapGrid = FindObjectOfType<MapGrid>();
        }
        return mapGrid;
    }

    bool PassabilityBlocked(MapGrid grid, Vector3 from, Vector3 d)
    {
        float len = d.magnitude;
        if (len < 0.0001f) return false;
        Vector3 dir = d / len;
        int n = Mathf.Max(1, Mathf.CeilToInt(len / Mathf.Max(0.5f, grid.TileSize * 0.5f)));
        for (int i = 1; i <= n; i++)
            if (grid.IsMoveBlockedWorld(from + d * (i / (float)n))) return true;
        return grid.IsMoveBlockedWorld(from + d + dir * passabilityLookahead);
    }

    float PassabilityMult(MapGrid grid, Vector3 p)
    {
        if (grid.IsMoveBlockedWorld(p)) return roughSpeedMult;
        float m = grid.GetMoveSpeedMultWorld(p);
        return m < 0.999f ? roughSpeedMult : 1f;
    }

    bool IsDifficultCell(MapGrid grid, Vector3 p)
    {
        if (grid == null || !grid.IsReady) return false;
        if (grid.IsMoveBlockedWorld(p)) return false;
        return grid.GetMoveSpeedMultWorld(p) < 0.999f;
    }

    void TickRoughTerrain()
    {
        float target = 0f;
        MapGrid grid = ResolveMapGrid();
        if (IsDifficultCell(grid, transform.position))
            target = 1f;
        float rate = roughBlendTime > 0.0001f ? Time.deltaTime / roughBlendTime : 1f;
        _roughFactor = Mathf.MoveTowards(_roughFactor, target, rate);
    }

    GaitConfig WithRough(GaitConfig g)
    {
        if (_roughFactor <= 0.001f) return g;
        g.stepFrequency = Mathf.Lerp(g.stepFrequency, g.stepFrequency * roughStepFreqMult, _roughFactor);
        g.stepDuration = Mathf.Lerp(g.stepDuration, g.stepDuration * roughStepDurMult, _roughFactor);
        float hop = Mathf.Max(g.stepHop, roughStepHop);
        g.stepHop = Mathf.Lerp(g.stepHop, hop, _roughFactor);
        return g;
    }

    Vector3 ApplyTerrainPassability(Vector3 delta)
    {
        Vector3 flat = new Vector3(delta.x, 0f, delta.z);
        if (flat.sqrMagnitude < 0.00000001f) return delta;
        MapGrid grid = ResolveMapGrid();
        if (grid == null || !grid.IsReady) return delta;

        Vector3 pos = transform.position;
        if (!grid.IsMoveBlockedWorld(pos) && PassabilityBlocked(grid, pos, flat))
        {
            Vector3 dx = new Vector3(flat.x, 0f, 0f);
            Vector3 dz = new Vector3(0f, 0f, flat.z);
            bool xFirst = Mathf.Abs(flat.x) >= Mathf.Abs(flat.z);
            Vector3 a = xFirst ? dx : dz;
            Vector3 b = xFirst ? dz : dx;
            if (!PassabilityBlocked(grid, pos, a)) flat = a;
            else if (!PassabilityBlocked(grid, pos, b)) flat = b;
            else flat = Vector3.zero;
        }

        if (!_isDodging && !_isRolling)
        {
            float mult = Mathf.Min(PassabilityMult(grid, pos), PassabilityMult(grid, pos + flat));
            flat *= mult;
        }
        return new Vector3(flat.x, delta.y, flat.z);
    }

    /// <summary>Пока идёт перекат — жёстко держим поворот, который был в момент старта переката.</summary>
    void HoldRollRotation()
    {
        if (!_isRolling || !_rollRotationLocked) return;
        if (transform.rotation != _rollLockRotation)
            transform.rotation = _rollLockRotation;
        _yawVel = 0f;
    }

    void TickManeuver()
    {
        if (!_isDodging && !_isRolling) return;

        _maneuverTimer -= Time.deltaTime;
        if (_maneuverTimer <= 0f)
        {
            if (_isDodging)
            {
                _lastDodgeEndTime = Time.time;
                _velocity = _maneuverDir * _maneuverSpeed * dodgeExitCarry;
                _dodgeAssisted = false;
            }
            if (_isRolling && animator != null && HasParam("Rolling"))
                animator.SetBool("Rolling", false);
            _isDodging = false;
            _isRolling = false;
            _arcSign = 0;
            return;
        }

        if (_isDodging && DesiredMoveDir.sqrMagnitude > 0.01f && !(_dodgeAssisted && IsDodgeInvulnerable))
        {
            _maneuverDir = Vector3.RotateTowards(
                _maneuverDir,
                DesiredMoveDir,
                dodgeSteerDegrees * Mathf.Deg2Rad * Time.deltaTime,
                0f);
            _arcSign = 0;
        }
        else if (_arcSign != 0)
        {
            Vector3 toCenter = _arcCenter - transform.position;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude > 0.01f)
                _maneuverDir = Vector3.Cross(Vector3.up, toCenter.normalized) * _arcSign;
        }

        float speed = _maneuverSpeed;
        if (_isDodging)
        {
            float u = 1f - Mathf.Clamp01(_maneuverTimer / dodgeDuration);
            speed *= Mathf.Lerp(1.05f, 0.22f, u * u);
        }

        _velocity = _maneuverDir * speed;
        MoveHorizontal(_maneuverDir * speed * Time.deltaTime);
    }

    void ApplyManeuverAnimDirection(Vector3 worldDir)
    {
        if (animator == null || worldDir.sqrMagnitude < 0.01f) return;
        worldDir.y = 0f;
        worldDir.Normalize();

        float moveAngle = Vector3.SignedAngle(transform.forward, worldDir, Vector3.up);
        Vector3 local = transform.InverseTransformDirection(worldDir);

        if (HasParam("MoveAngle")) animator.SetFloat("MoveAngle", moveAngle);
        if (HasParam("MoveDir")) animator.SetInteger("MoveDir", ComputeMoveDir(moveAngle));
        if (HasParam("MoveX")) animator.SetFloat("MoveX", local.x);
        if (HasParam("MoveZ")) animator.SetFloat("MoveZ", local.z);
        if (HasParam("Moving")) animator.SetBool("Moving", investiture == null || !investiture.IsUltActive);
    }

    void SetupLockManeuver(bool allowArc)
    {
        _arcSign = 0;
        Transform lockT = LockTarget;
        if (lockT == null) return;

        Vector3 toEnemy = lockT.position - transform.position;
        toEnemy.y = 0f;
        if (toEnemy.sqrMagnitude < 0.01f) return;
        toEnemy.Normalize();
        Vector3 tangent = Vector3.Cross(Vector3.up, toEnemy);

        float side = Vector3.Dot(_maneuverDir, tangent);
        float axial = Vector3.Dot(_maneuverDir, toEnemy);

        if (allowArc && Mathf.Abs(side) > Mathf.Abs(axial))
        {
            _arcSign = side >= 0f ? 1 : -1;
            _arcCenter = lockT.position;
        }
        else if (!allowArc)
            _maneuverDir = (axial >= 0f ? toEnemy : -toEnemy);
    }

    void StartManeuver(float speed, float duration, ref bool flag, ref float lastTime)
    {
        flag = true;
        lastTime = Time.time;
        _maneuverTimer = duration;
        _maneuverSpeed = speed;
        _velocity = _maneuverDir * speed;
        _step.Cancel();
        _combatStepLock = false;
    }

    const float DodgeTravelFactor = 0.77f;

    bool ResolveDodgeAssist(ref Vector3 intent, ref float speed)
    {
        WeaponHitbox threat = FindDodgeThreat();
        if (threat == null) return false;

        Vector3 from = transform.position + Vector3.up * 0.9f;
        bool inside = threat.PointInFullZone(from);
        float maxT = dodgeAssistMax;

        Vector3 strike = threat.CurrentDirection;
        strike.y = 0f;
        if (strike.sqrMagnitude < 0.01f) strike = transform.forward;
        else strike.Normalize();

        Vector3 away = from - threat.ZoneOrigin;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = -strike;
        else away.Normalize();

        Vector3 bestDir = away;
        float bestTravel = maxT;
        float bestScore = float.NegativeInfinity;
        bool found = false;

        for (int i = 0; i < 12; i++)
        {
            Vector3 d = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
            float leave = threat.RayLeave(from, d, maxT + 0.8f);
            bool enters = threat.RayEnters(from, d, maxT);
            if (inside && leave < 0f) continue;
            if (!inside && enters) continue;

            float travel = inside
                ? Mathf.Clamp(leave + dodgeAssistMargin, dodgeAssistMin, maxT)
                : dodgeAssistMin;

            float score = 0f;
            if (inside) score += (maxT - leave) * 1.8f;
            score += Vector3.Dot(away, d) * 1.4f;
            score -= Mathf.Max(0f, Vector3.Dot(strike, d)) * 1.1f;
            if (intent.sqrMagnitude > 0.01f)
                score += Vector3.Dot(intent.normalized, d) * 0.35f;

            if (score > bestScore)
            {
                bestScore = score;
                bestDir = d;
                bestTravel = travel;
                found = true;
            }
        }

        if (!found)
        {
            bestDir = away;
            bestTravel = dodgeAssistMax;
        }

        intent = bestDir;
        float minAssist = Mathf.Min(14f, dodgeSpeed);   // нижняя граница не выше dodgeSpeed
        speed = Mathf.Clamp(bestTravel / (dodgeDuration * DodgeTravelFactor), minAssist, dodgeSpeed);
        return true;
    }

    WeaponHitbox FindDodgeThreat()
    {
        Vector3 me = transform.position + Vector3.up * 0.9f;
        WeaponHitbox best = null;
        float bestScore = 0f;
        var live = WeaponHitbox.Live;
        for (int i = 0; i < live.Count; i++)
        {
            WeaponHitbox hb = live[i];
            if (hb == null || !hb.IsLive) continue;
            if (hb.transform == transform || hb.transform.IsChildOf(transform) || transform.IsChildOf(hb.transform))
                continue;

            float dist = Vector3.Distance(hb.transform.position, transform.position);
            if (dist > hb.CurrentRange + 3f) continue;

            float score = 0f;
            if (hb.PointInHotZone(me)) score = 120f;
            else if (hb.PointInFullZone(me)) score = hb.IsSweeping ? 80f : 55f;
            else
            {
                bool path = false;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 d = Quaternion.Euler(0f, k * 45f, 0f) * Vector3.forward;
                    if (hb.RayEnters(me, d, dodgeAssistMax))
                    {
                        path = true;
                        break;
                    }
                }
                if (!path) continue;
                score = hb.IsSweeping ? 40f : 32f;
            }
            if (score > bestScore)
            {
                bestScore = score;
                best = hb;
            }
        }
        return best;
    }

    void OnControllerColliderHit(ControllerColliderHit hit)
    {
        if (_isVaulting || _isDodging || _isRolling) return;
        if (!_allowVault) return;
        if (Time.time - _lastVaultTime < vaultCooldown) return;
        if ((vaultLayers.value & (1 << hit.gameObject.layer)) == 0) return;
        if (Mathf.Abs(hit.normal.y) > 0.3f) return;

        Vector3 flatVel = _velocity; flatVel.y = 0f;
        if (flatVel.sqrMagnitude < 0.1f) return;
        Vector3 into = -hit.normal; into.y = 0f; into.Normalize();
        if (Vector3.Dot(flatVel.normalized, into) < 0.5f) return;

        float feetY = transform.position.y - Controller.height * 0.5f + Controller.center.y;
        Vector3 origin = new Vector3(transform.position.x, feetY + vaultMaxHeight, transform.position.z);
        if (Physics.Raycast(origin, into, vaultCheckDistance, vaultLayers)) return;

        StartVault(into);
    }

    void StartVault(Vector3 dir)
    {
        _isVaulting = true;
        _lastVaultTime = Time.time;
        _vaultTimer = vaultDuration;
        _vaultDir = dir;
        _verticalVelocity = 0f;
        _step.Cancel();
    }

    void TickVault()
    {
        _vaultTimer -= Time.deltaTime;
        float t = 1f - Mathf.Clamp01(_vaultTimer / vaultDuration);
        float vUp = vaultRise * (Mathf.PI / vaultDuration) * Mathf.Cos(t * Mathf.PI);
        Vector3 step = _vaultDir * vaultForwardSpeed + Vector3.up * vUp;
        Controller.Move(step * Time.deltaTime);

        if (_vaultTimer <= 0f)
            _isVaulting = false;
    }

    void ApplyGait()
    {
        bool armed = Combat != null && Combat.IsArmed;
        bool blocking = Combat != null && Combat.IsBlocking;
        bool combatMode = Combat != null && Combat.IsInCombat;

        int gait = _currentGaitLevel;
        if (blocking && gait == 3) gait = combatMode ? 1 : 2;
        if (combatMode && gait == 2) gait = 1;
        _currentGaitLevel = gait;

        if (IsSneaking)
        {
            _stepSlowRef = sneakWalk;
            _stepFastRef = gait == 3 ? sneakSprint : sneakRun;
            _currentGait = gait == 1 ? sneakWalk : _stepFastRef;
        }
        else
        {
            _stepSlowRef = combatMode ? combatWalk : walk;
            _stepFastRef = gait == 3
                ? (combatMode ? combatSprint : sprint)
                : run;
            _currentGait = gait == 1 ? _stepSlowRef : _stepFastRef;
        }

        _stepSlowRef = WithRough(_stepSlowRef);
        _stepFastRef = WithRough(_stepFastRef);
        _currentGait = WithRough(_currentGait);

        if (animator != null)
        {
            bool hasInput = _hadMoveInput;
            bool isMoving = hasInput || _velocity.magnitude > moveThreshold;
            if (HasParam("Gait")) animator.SetInteger("Gait", gait);
            if (HasParam("Moving")) animator.SetBool("Moving", isMoving && !(investiture != null && investiture.IsUltActive));
            if (HasParam("Combat")) animator.SetBool("Combat", combatMode);
            if (HasParam("Armed")) animator.SetBool("Armed", armed);
            if (HasParam("Sneaking")) animator.SetBool("Sneaking", IsSneaking);
            if (combatMode && !_inCombat && HasParam("CombatEnter")) animator.SetTrigger("CombatEnter");

            int battleStepLayer = animator.GetLayerIndex("Battle Step");
            bool battleStep = Combat != null && Combat.WantsBattleStep;
            if (battleStepLayer >= 0)
                animator.SetLayerWeight(battleStepLayer, battleStep ? 1f : 0f);

            if (HasParam("Turn"))
            {
                float turn = 0f;
                if (_walkStartTimer > 0f && gait == 1)
                    turn = _startTurnAngle;
                else if (!isMoving)
                    turn = ComputeStandingTurnAngle();
                animator.SetFloat("Turn", Mathf.Clamp(turn / 180f, -1f, 1f));
            }

            float moveAngle = 0f;
            float moveX = 0f;
            float moveZ = 0f;
            if (_velocity.sqrMagnitude > 0.01f)
            {
                Vector3 vel = _velocity.normalized;
                moveAngle = Vector3.SignedAngle(transform.forward, vel, Vector3.up);
                Vector3 local = transform.InverseTransformDirection(vel);
                moveX = local.x;
                moveZ = local.z;
            }
            if (float.IsNaN(moveX) || float.IsInfinity(moveX)) moveX = 0f;
            if (float.IsNaN(moveZ) || float.IsInfinity(moveZ)) moveZ = 0f;

            if (HasParam("MoveAngle")) animator.SetFloat("MoveAngle", moveAngle);
            if (HasParam("MoveDir"))
                animator.SetInteger("MoveDir", isMoving ? ComputeMoveDir(moveAngle) : 0);

            if (!HasParam("MoveX") || !HasParam("MoveZ"))
                CacheAnimParams();
            if (HasParam("MoveX")) animator.SetFloat("MoveX", moveX);
            if (HasParam("MoveZ")) animator.SetFloat("MoveZ", moveZ);
        }

        _inCombat = combatMode;
    }

    int ComputeMoveDir(float signedAngle)
    {
        float a = signedAngle;
        float abs = Mathf.Abs(a);
        if (abs <= moveDirForwardAngle) return 0;
        if (abs <= backAngle) return a < 0f ? 1 : 2;
        return 3;
    }

    float ComputeStandingTurnAngle()
    {
        Vector3 look = FaceDir;
        if (Ranged != null && Ranged.HasRangedEquipped && Ranged.IsSelfAiming && Ranged.ShotDir.sqrMagnitude > 0.01f)
            look = Ranged.ShotDir;
        else
        {
            Transform aim = Combat != null ? Combat.ActiveAimTarget : null;
            if (aim != null)
                look = aim.position - transform.position;
        }
        look.y = 0f;
        if (look.sqrMagnitude < 0.01f) return 0f;
        float angle = Vector3.SignedAngle(transform.forward, look.normalized, Vector3.up);
        return Mathf.Abs(angle) >= turnInPlaceThreshold ? angle : 0f;
    }

    void TickMovement()
    {
        bool ultActive = investiture != null && investiture.IsUltActive;
        if (ultActive)
        {
            if (_step.IsActive)
                _step.Cancel();
            _combatStepLock = false;
            _runTurnSkid = false;
        }

        if (_currentGaitLevel == 3 && Resources != null)
        {
            float sprintCost = sprintStaminaPerSecond * Time.deltaTime;
            bool paid;
            if (Resources.CurrentStamina > 0.0001f && Resources.CurrentStamina < sprintCost)
                paid = Resources.TrySpendOrSecondWind(Resources.CurrentStamina);
            else
                paid = Resources.TrySpendOrSecondWind(sprintCost);
            if (!paid)
            {
                _currentGaitLevel = _inCombat ? 1 : 2;
                _currentGait = IsSneaking
                    ? (_currentGaitLevel == 1 ? sneakWalk : sneakRun)
                    : (_inCombat ? combatWalk : run);
                _stepFastRef = WithRough(_currentGait);
                _currentGait = _stepFastRef;
            }
        }

        Vector3 targetDir = DesiredMoveDir;
        if (Combat != null && Combat.IsInShock && targetDir.sqrMagnitude > 0.01f && _recoilDir.sqrMagnitude > 0.01f)
        {
            Vector3 towardAttacker = -_recoilDir;
            float into = Vector3.Dot(targetDir, towardAttacker);
            if (into > 0f)
                targetDir = (targetDir - towardAttacker * into).normalized * 0.55f;
        }
        bool hasInput = targetDir.sqrMagnitude > 0.01f;
        bool isSprinting = _currentGaitLevel == 3;
        if (_combatStepLock && _step.IsActive && !hasInput && _stepDir.sqrMagnitude > 0.01f)
            targetDir = _stepDir;
        bool wantMove = hasInput || isSprinting || (_combatStepLock && _step.IsActive);

        bool startingWalk = hasInput && !_hadMoveInput && _velocity.magnitude <= moveThreshold
            && !isSprinting && _currentGaitLevel == 1 && !_inCombat;
        if (startingWalk)
        {
            _startTurnAngle = Vector3.SignedAngle(transform.forward, targetDir, Vector3.up);
            if (Mathf.Abs(_startTurnAngle) < turnInPlaceThreshold)
                _startTurnAngle = 0f;
            _walkStartTimer = walkStartDelay;
        }
        if (!hasInput || isSprinting || _currentGaitLevel != 1)
        {
            _walkStartTimer = 0f;
            _startTurnAngle = 0f;
        }
        else if (_walkStartTimer > 0f)
            _walkStartTimer -= Time.deltaTime;

        _hadMoveInput = wantMove;

        if (_lungeLeft > 0f)
        {
            _runTurnSkid = false;
            _lungeLeft -= Time.deltaTime;
            Vector3 dashDelta = _velocity * Time.deltaTime;
            if (_altDash)
                dashDelta += AltDashStrafeDelta();
            MoveHorizontal(dashDelta);
            HandleRotation(_velocity.sqrMagnitude > 0.01f ? _velocity : default);
            ConsumePlanarAssist();
            if (_lungeLeft <= 0f)
            {
                if (_altDash)
                    _velocity = Vector3.zero;
                _altDash = false;
            }
            return;
        }

        if (wantMove)
        {
            if (targetDir.sqrMagnitude < 0.01f)
                targetDir = transform.forward;

            _maneuverDir = targetDir;

            Vector3 headingRef = (_runTurnSkid && _stepDir.sqrMagnitude > 0.01f)
                ? _stepDir
                : (_velocity.sqrMagnitude > 0.25f ? _velocity : _stepDir);
            float headingErr = headingRef.sqrMagnitude > 0.01f
                ? Vector3.Angle(headingRef, targetDir)
                : 0f;
            float redirectAngle = _inCombat ? combatRedirectAngle : stepRedirectAngle;
            bool turning = headingErr >= redirectAngle;

            if (!ultActive)
            {
                if (_inCombat && _step.IsActive)
                {
                }
                else if (turning)
                {
                    _step.Cancel();
                    BeginStep(targetDir);
                    if (isSprinting)
                    {
                        _turnRecover = sprintTurnRecoverStart;
                        float keptSpeed = Mathf.Max(0f, Vector3.Dot(_velocity, targetDir));
                        _velocity = targetDir * keptSpeed * sprintTurnRecoverStart;
                        _runTurnSkid = false;
                    }
                    else if (UsesRunTurnSkid() && headingErr >= runTurnMinAngle)
                    {
                        _turnRecover = 1f;
                        _runTurnSkid = true;
                        _runTurnSkidTime = 0f;
                    }
                    else
                    {
                        _turnRecover = 1f;
                        _velocity = targetDir * _velocity.magnitude;
                        _runTurnSkid = false;
                    }
                }
                else if (!_step.IsActive)
                {
                    BeginStep(targetDir);
                    _turnRecover = isSprinting ? 1f : Mathf.MoveTowards(_turnRecover, 1f, 0.55f);
                }
            }
            else
            {
                _turnRecover = Mathf.MoveTowards(_turnRecover, 1f, 0.55f);
            }

            float speedMult = DirectionSpeedMultiplier(targetDir);
            if (_walkStartTimer > 0f)
                speedMult *= walkStartSpeedFactor;
            if (IsClung)
                speedMult *= _clingSpeedMult;
            if (ExternalSlowMultiplier < 0.999f)
                speedMult *= ExternalSlowMultiplier;
            if (SlowMult() < 0.999f)
                speedMult *= SlowMult();

            if (_stuckTimer > 0f)
            {
                float relativeDot = Vector3.Dot(targetDir.normalized, _stuckDir);

                speedMult *= _stuckSpeedMult;
                if (relativeDot > 0.25f)
                    speedMult *= _stuckForwardExtraMult;

                if (relativeDot < -0.2f || Mathf.Abs(relativeDot) < 0.35f)
                    _stuckPullAccum += Time.deltaTime;
                else
                    _stuckPullAccum = Mathf.Max(0f, _stuckPullAccum - Time.deltaTime * 0.5f);

                if (_stuckPullAccum >= _stuckPullFreeTime)
                    ClearWeaponStuck();
            }

            Vector3 moveDir = (ultActive || _stepDir.sqrMagnitude <= 0.01f) ? targetDir : _stepDir;
            if (!ultActive && _step.IsActive && !(_inCombat && !isSprinting))
            {
                float steer = isSprinting ? sprintAirSteer : stepAirSteer;
                moveDir = Vector3.Slerp(_stepDir, targetDir, steer * Time.deltaTime);
                moveDir.y = 0f;
                if (moveDir.sqrMagnitude > 0.0001f)
                    moveDir.Normalize();
                _stepDir = moveDir;
            }

            float pulse = ultActive ? 1f : stepPlantFloor + (1f - stepPlantFloor) * _step.Curve;
            float lightMult = investiture != null ? investiture.SpeedMultiplier : 1f;
            float targetSpeed = _currentGait.speed * speedMult * pulse * _turnRecover * lightMult;
            if (ultActive)
                targetSpeed *= ultSpeedMult;
            if (_combatStepLock && _stepTravel > 0.05f && _stepDur > 0.05f)
                targetSpeed = (_stepTravel / _stepDur) * pulse * ExternalSlowMultiplier * SlowMult();
            Vector3 targetVelocity = moveDir * targetSpeed;

            Vector3 along = moveDir * Vector3.Dot(_velocity, moveDir);
            Vector3 side = _velocity - along;
            if (_runTurnSkid && UsesRunTurnSkid())
            {
                float dt = Time.deltaTime;
                float tau = Mathf.Max(0.01f, runTurnInertia);
                side *= Mathf.Exp(-dt / tau);
                float accelTime = Mathf.Max(0.01f, runTurnAccelTime);
                float accel = _currentGait.speed / accelTime;
                along = Vector3.MoveTowards(along, targetVelocity, accel * dt);
                _velocity = along + side;
                _runTurnSkidTime += dt;
                if ((side.sqrMagnitude < 0.0025f && (along - targetVelocity).sqrMagnitude < 0.05f)
                    || _runTurnSkidTime > 1f)
                    _runTurnSkid = false;
            }
            else
            {
                _runTurnSkid = false;
                side = Vector3.MoveTowards(side, Vector3.zero, turnSideKill * Time.deltaTime);

                float rate = isSprinting || targetVelocity.sqrMagnitude < along.sqrMagnitude
                    ? (isSprinting && targetVelocity.sqrMagnitude >= along.sqrMagnitude
                        ? _currentGait.acceleration
                        : _currentGait.deceleration)
                    : _currentGait.acceleration;
                if (isSprinting || targetVelocity.sqrMagnitude < along.sqrMagnitude)
                    along = Vector3.MoveTowards(along, targetVelocity, rate * Time.deltaTime);
                else
                    along = targetVelocity;
                _velocity = along + side;
            }
            MoveHorizontal(_velocity * Time.deltaTime);
            _step.Tick(Time.deltaTime);
            if (!_step.IsActive)
                _combatStepLock = false;

            HandleRotation(targetDir);
        }
        else if (_step.IsActive)
        {
            _runTurnSkid = false;
            if (_inCombat || _combatStepLock)
            {
                float pulse = stepPlantFloor + (1f - stepPlantFloor) * _step.Curve;
                float stepSpeed = _stepDur > 0.001f && _stepTravel > 0.05f
                    ? _stepTravel / _stepDur
                    : _currentGait.speed;
                Vector3 targetVelocity = _stepDir * (stepSpeed * pulse);
                _velocity = Vector3.MoveTowards(
                    _velocity,
                    targetVelocity,
                    _currentGait.acceleration * Time.deltaTime);
                MoveHorizontal(_velocity * Time.deltaTime);
                _step.Tick(Time.deltaTime);
                HandleRotation(_stepDir);
                if (!_step.IsActive)
                    _combatStepLock = false;
            }
            else
            {
                _step.Cancel();
                _combatStepLock = false;
                HandleRotation();
                if (_velocity.magnitude > 0.05f)
                {
                    _velocity = Vector3.MoveTowards(
                        _velocity,
                        Vector3.zero,
                        _currentGait.deceleration * Time.deltaTime);
                    MoveHorizontal(_velocity * Time.deltaTime);
                }
                else
                    _velocity = Vector3.zero;
            }
        }
        else
        {
            _runTurnSkid = false;
            _step.Tick(Time.deltaTime);
            HandleRotation();

            if (_velocity.magnitude > 0.05f)
            {
                _velocity = Vector3.MoveTowards(
                    _velocity,
                    Vector3.zero,
                    _currentGait.deceleration * Time.deltaTime);
                MoveHorizontal(_velocity * Time.deltaTime);
            }
            else
            {
                _velocity = Vector3.zero;
            }
        }

        ConsumePlanarAssist();
    }

    /// <summary>
    /// Занос только у игрока на обычном беге. Скелеты и манекены вешают сам HumanoidLocomotion.
    /// </summary>
    bool UsesRunTurnSkid()
    {
        return this is PlayerMovement3D
            && !_inCombat
            && !IsSneaking
            && _currentGaitLevel == 2
            && runTurnInertia > 0f
            && runTurnAccelTime > 0f;
    }

    void ConsumePlanarAssist()
    {
        if (_planarAssist.sqrMagnitude < 0.0001f) return;
        MoveHorizontal(_planarAssist * Time.deltaTime);
        _planarAssist = Vector3.zero;
    }

    void TickRecoil()
    {
        if (_recoilVel.sqrMagnitude < 0.0001f) return;
        MoveHorizontal(_recoilVel * Time.deltaTime);
        _recoilVel = Vector3.MoveTowards(_recoilVel, Vector3.zero, _recoilDecel * Time.deltaTime);
    }

    void BeginStep(Vector3 dir)
    {
        if (investiture != null && investiture.IsUltActive)
            return;

        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f)
            dir = transform.forward;
        dir.Normalize();

        _step.TryStart(_currentGait.speed, _stepSlowRef, _stepFastRef);
        if (!_step.IsActive) return;

        _stepDir = dir;
        _stepTravel = _currentGait.stepDistance;
        _stepDur = Mathf.Max(0.0001f, _currentGait.stepDuration);
        _stepHopAmt = _step.Hop;
    }

    float DirectionSpeedMultiplier(Vector3 moveDir)
    {
        float angle = Vector3.Angle(transform.forward, moveDir);
        if (angle <= strafeAngle) return 1f;
        if (_inCombat)
            return angle <= backAngle ? combatStrafeMultiplier : combatBackMultiplier;
        return angle <= backAngle ? strafeSpeedMultiplier : backSpeedMultiplier;
    }

    void HandleRotation(Vector3 moveDir = default)
    {
        if (Combat != null && Combat.IsAttacking)
        {
            if (Combat.IsWindingUp)
            {
                Vector3 windupFace = Combat.AttackFaceDir;
                if (windupFace.sqrMagnitude > 0.01f)
                    ApplyFaceYaw(windupFace, faceTurnSmooth, faceTurnRate);
            }
            return;
        }

        bool isSprinting = _currentGaitLevel == 3;
        if (Ranged != null && Ranged.HasRangedEquipped && Ranged.IsSelfAiming && Ranged.ShotDir.sqrMagnitude > 0.01f)
        {
            ApplyFaceYaw(Ranged.ShotDir, faceTurnSmooth, faceTurnRate);
            return;
        }

        if (isSprinting && moveDir.sqrMagnitude > 0.01f)
        {
            ApplyFaceYaw(moveDir, sprintFaceTurnSmooth, sprintFaceTurnRate);
            return;
        }

        Transform aim = Combat != null ? Combat.ActiveAimTarget : null;
        if (aim != null)
        {
            Vector3 aimLook = aim.position - transform.position;
            aimLook.y = 0f;
            if (aimLook.sqrMagnitude > 0.01f)
                ApplyFaceYaw(aimLook, faceTurnSmooth, faceTurnRate);
            return;
        }

        if (FaceDir.sqrMagnitude > 0.01f)
        {
            ApplyFaceYaw(
                FaceDir,
                isSprinting ? sprintFaceTurnSmooth : faceTurnSmooth,
                isSprinting ? sprintFaceTurnRate : faceTurnRate);
        }
    }

    void ApplyFaceYaw(Vector3 lookDir, float smooth, float maxRate)
    {
        lookDir.y = 0f;
        if (lookDir.sqrMagnitude < 0.01f) return;

        float current = transform.eulerAngles.y;
        float target = Quaternion.LookRotation(lookDir).eulerAngles.y;
        if (smooth <= 0.0001f)
        {
            transform.rotation = Quaternion.LookRotation(lookDir);
            _yawVel = 0f;
            return;
        }

        float yaw = Mathf.SmoothDampAngle(
            current,
            target,
            ref _yawVel,
            smooth,
            maxRate);
        transform.rotation = Quaternion.Euler(0f, yaw, 0f);
    }

    void ApplyGravity()
    {
        if (!IsDead && investiture != null && investiture.IsUltActive)
        {
            _prevStepHopY = 0f;
            ApplyUltHover();
            return;
        }

        float hopY = (_step.IsActive && _step.Hop > 0.001f) ? _step.Hop * _step.Curve : 0f;
        float dHop = hopY - _prevStepHopY;
        _prevStepHopY = hopY;

        if (Controller.isGrounded && _verticalVelocity < 0f && hopY <= 0.001f)
            _verticalVelocity = -2f;
        else
            _verticalVelocity += gravity * Time.deltaTime;

        Controller.Move(new Vector3(0f, _verticalVelocity * Time.deltaTime + dHop, 0f));
    }

    void ApplyUltHover()
    {
        float lift = Mathf.Max(2f, ultHoverHeight + 1.5f);
        Vector3 origin = transform.position + Vector3.up * lift;
        float maxDist = lift + 8f;
        RaycastHit[] hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            maxDist,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        float groundY = 0f;
        float best = float.PositiveInfinity;
        bool found = false;
        for (int i = 0; i < hits.Length; i++)
        {
            Transform hitTransform = hits[i].transform;
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
                continue;
            if (hits[i].distance >= best)
                continue;
            best = hits[i].distance;
            groundY = hits[i].point.y;
            found = true;
        }

        if (!found)
        {
            _verticalVelocity += gravity * Time.deltaTime;
            Controller.Move(new Vector3(0f, _verticalVelocity, 0f) * Time.deltaTime);
            return;
        }

        float error = (groundY + ultHoverHeight) - transform.position.y;
        _verticalVelocity = Mathf.Clamp(error / Mathf.Max(Time.deltaTime, 0.0001f), -12f, 12f);
        Controller.Move(new Vector3(0f, _verticalVelocity * Time.deltaTime, 0f));
        if (Mathf.Abs(error) < 0.01f)
            _verticalVelocity = 0f;
    }
}
