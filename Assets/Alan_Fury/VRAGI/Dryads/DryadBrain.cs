using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// ИИ дриады: лесной патруль по территории (через Pathfinder, без воя и без дележа стаи),
/// предупредительный выстрел в землю у ног игрока + сообщение «вам здесь не рады»,
/// затем боевая стрельба из огромного лука каждые 6 секунд и вызов пней при сближении.
/// </summary>
[RequireComponent(typeof(DryadStats))]
public class DryadBrain : MonoBehaviour
{
    public enum State { Patrol, Warning, Hostile }

    [Header("Движение и патруль")]
    public float patrolSpeed = 2.6f;
    public float backoffSpeed = 3.2f;
    public float turnSpeed = 7f;
    public float waypointPause = 2.0f;

    [Header("Предупреждение и бой")]
    public float warningGraceSeconds = 4.5f;
    public float shootInterval = 6f;
    public float shotWindup = 0.55f;
    public float meleeAlertRadius = 10f;
    public float preferredMinRange = 12f;
    public float bowReleaseHeight = 2.8f;

    [Header("Стрелы")]
    public float arrowSpeed = 26f;
    public float pierceDamage = 28f;
    public float blockedDamage = 14f;
    public float blockedKnockback = 12f;

    public State CurrentState { get; private set; } = State.Patrol;

    private DryadTerritory _territory;
    private DryadStats _stats;
    private CharacterController _cc;
    private Animator _animator;
    private Pathfinder _pathfinder;

    private readonly List<Vector3> _path = new List<Vector3>(32);
    private int _pathIdx;
    private int _patrolIdx;
    private float _pauseTimer;
    private float _nextRepath;

    private Transform _targetPlayer;
    private float _warningTimer;
    private float _shootCooldown;
    private float _windupTimer;
    private bool _windingUp;
    private float _calmTimer;
    private float _verticalVel;

    private const string AttackStateName = "DATTACK_stepped";
    private bool _hasAttackAnim;

    public void Initialize(DryadTerritory territory, Pathfinder pathfinder, int startPatrolIndex)
    {
        _territory = territory;
        _pathfinder = pathfinder;
        _patrolIdx = startPatrolIndex;
    }

    void Awake()
    {
        _stats = GetComponent<DryadStats>();
        _cc = GetComponent<CharacterController>();
        _animator = GetComponentInChildren<Animator>();

        if (_animator != null && _animator.runtimeAnimatorController != null)
        {
            _hasAttackAnim = _animator.HasState(0, Animator.StringToHash(AttackStateName));
            if (_hasAttackAnim)
            {
                _animator.Play(AttackStateName, 0, 0f);
                _animator.speed = 0f; // По умолчанию стоим в покое, запускаем при выстреле
            }
        }

        if (_stats != null)
            _stats.onDamaged += OnDamaged;
    }

    void OnDestroy()
    {
        if (_stats != null)
            _stats.onDamaged -= OnDamaged;
    }

    void OnDamaged(float amount, Vector3 sourcePos)
    {
        if (!_stats.IsAlive) return;

        Transform p = FindNearestPlayer();
        if (p != null)
        {
            _targetPlayer = p;
            EnterHostile(immediateShotReady: false);
            if (_territory != null)
                _territory.AlertStumps(p);
        }
    }

    void Update()
    {
        if (_stats == null || !_stats.IsAlive) return;

        ApplyGravity();

        if (_hasAttackAnim && _animator != null && _animator.speed > 0f)
        {
            var st = _animator.GetCurrentAnimatorStateInfo(0);
            if (st.normalizedTime >= 0.98f)
            {
                _animator.Play(AttackStateName, 0, 0f);
                _animator.speed = 0f;
            }
        }

        Transform player = FindNearestPlayer();

        switch (CurrentState)
        {
            case State.Patrol:
                TickPatrol(player);
                break;
            case State.Warning:
                TickWarning(player);
                break;
            case State.Hostile:
                TickHostile(player);
                break;
        }
    }

    void TickPatrol(Transform player)
    {
        if (player != null && _territory != null && _territory.IsInsideOuter(player.position))
        {
            _targetPlayer = player;
            if (_territory.IsInsideInner(player.position))
                EnterHostile(immediateShotReady: true);
            else
                EnterWarning(player);
            return;
        }

        if (_territory == null || _territory.PatrolPointCount == 0) return;

        if (_pauseTimer > 0f)
        {
            _pauseTimer -= Time.deltaTime;
            return;
        }

        Vector3 wp = _territory.GetPatrolPoint(_patrolIdx);
        Vector3 toWp = wp - transform.position;
        toWp.y = 0f;

        if (toWp.sqrMagnitude <= 2.2f * 2.2f)
        {
            _patrolIdx = (_patrolIdx + 1) % _territory.PatrolPointCount;
            _pauseTimer = waypointPause;
            _path.Clear();
            return;
        }

        MoveAlongPath(wp, patrolSpeed);
    }

    void EnterWarning(Transform player)
    {
        CurrentState = State.Warning;
        _targetPlayer = player;
        _warningTimer = warningGraceSeconds;
        _path.Clear();

        FacePosition(player.position, instant: true);
        TriggerBowAnim();

        // Предупредительный выстрел в землю перед ногами игрока
        Vector3 feetTarget = ComputeWarningFeetPoint(player);
        DryadArrow.Spawn(
            GetBowOrigin(),
            feetTarget,
            transform,
            isWarning: true,
            speedOverride: arrowSpeed);

        if (_territory != null)
            _territory.NotifyWarningIssued();
        else
            GameMessages.Subtitle("вам здесь не рады", 3.5f);
    }

    void TickWarning(Transform player)
    {
        if (player == null || (_territory != null && !_territory.IsInsideOuter(player.position)))
        {
            CurrentState = State.Patrol;
            _targetPlayer = null;
            return;
        }

        _targetPlayer = player;
        FacePosition(player.position, instant: false);

        float dist = FlatDistance(transform.position, player.position);

        // Игрок пошёл глубже или сблизился — сразу в бой
        if ((_territory != null && _territory.IsInsideInner(player.position)) || dist <= meleeAlertRadius)
        {
            EnterHostile(immediateShotReady: true);
            if (dist <= meleeAlertRadius && _territory != null)
                _territory.AlertStumps(player);
            return;
        }

        _warningTimer -= Time.deltaTime;
        if (_warningTimer <= 0f)
            EnterHostile(immediateShotReady: true);
    }

    void EnterHostile(bool immediateShotReady)
    {
        CurrentState = State.Hostile;
        _windingUp = false;
        _calmTimer = 0f;
        _shootCooldown = immediateShotReady ? 0.6f : shootInterval;
    }

    void TickHostile(Transform player)
    {
        if (player == null || (_territory != null && !_territory.IsInsideLeash(player.position)))
        {
            _calmTimer += Time.deltaTime;
            if (_calmTimer >= 5f)
            {
                CurrentState = State.Patrol;
                _targetPlayer = null;
                _windingUp = false;
                if (_territory != null)
                    _territory.OnDryadCalmed();
            }
            return;
        }

        _calmTimer = 0f;
        _targetPlayer = player;
        FacePosition(player.position, instant: false);

        float dist = FlatDistance(transform.position, player.position);

        // Игрок подошёл для ближнего боя — зовём пней из ближайших деревьев и кустов
        if (dist <= meleeAlertRadius && _territory != null)
            _territory.AlertStumps(player);

        // Отходим, если игрок слишком близко и мы не в замахе выстрела
        if (!_windingUp && dist < preferredMinRange)
        {
            Vector3 away = transform.position - player.position;
            away.y = 0f;
            if (away.sqrMagnitude > 0.001f)
            {
                Vector3 stepTarget = transform.position + away.normalized * 4f;
                if (_territory == null || _territory.IsInsideOuter(stepTarget))
                    MoveDirect(away.normalized, backoffSpeed);
            }
        }

        // Цикл стрельбы раз в 6 секунд
        if (_windingUp)
        {
            _windupTimer -= Time.deltaTime;
            if (_windupTimer <= 0f)
            {
                _windingUp = false;
                _shootCooldown = shootInterval;
                FireCombatArrow(player);
            }
        }
        else
        {
            _shootCooldown -= Time.deltaTime;
            if (_shootCooldown <= 0f)
            {
                _windingUp = true;
                _windupTimer = shotWindup;
                TriggerBowAnim();
            }
        }
    }

    void FireCombatArrow(Transform player)
    {
        Vector3 aimPoint = player.position + Vector3.up * 1.25f;
        DryadArrow.Spawn(
            GetBowOrigin(),
            aimPoint,
            transform,
            isWarning: false,
            speedOverride: arrowSpeed,
            pierceDmg: pierceDamage,
            blockedDmg: blockedDamage,
            blockKnockback: blockedKnockback);
    }

    Vector3 ComputeWarningFeetPoint(Transform player)
    {
        Vector3 toDryad = transform.position - player.position;
        toDryad.y = 0f;
        Vector3 dir = toDryad.sqrMagnitude > 0.01f ? toDryad.normalized : player.forward;
        Vector3 point = player.position + dir * 1.35f;
        if (_territory != null && _territory.TrySampleGroundY(point, out float y))
            point.y = y;
        return point;
    }

    Vector3 GetBowOrigin()
    {
        return transform.position + Vector3.up * bowReleaseHeight + transform.forward * 0.65f;
    }

    void TriggerBowAnim()
    {
        if (!_hasAttackAnim || _animator == null) return;
        _animator.speed = 1f;
        _animator.Play(AttackStateName, 0, 0f);
    }

    void MoveAlongPath(Vector3 destination, float speed)
    {
        Vector3 moveTarget = destination;

        if (_pathfinder != null && _pathfinder.IsReady)
        {
            if (Time.time >= _nextRepath || _path.Count == 0)
            {
                _nextRepath = Time.time + 1.2f;
                _path.Clear();
                if (_pathfinder.TryFindPath(transform.position, destination, _path) && _path.Count > 0)
                    _pathIdx = 0;
            }

            while (_pathIdx < _path.Count)
            {
                Vector3 wp = _path[_pathIdx];
                Vector3 diff = wp - transform.position;
                diff.y = 0f;
                if (diff.sqrMagnitude < 1.2f * 1.2f)
                    _pathIdx++;
                else
                {
                    moveTarget = wp;
                    break;
                }
            }
        }

        Vector3 dir = moveTarget - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.001f)
        {
            dir.Normalize();
            FaceDirection(dir, instant: false);
            MoveDirect(dir, speed);
        }
    }

    void MoveDirect(Vector3 flatDir, float speed)
    {
        Vector3 delta = flatDir * (speed * Time.deltaTime);
        if (_cc != null && _cc.enabled)
            _cc.Move(delta);
        else
            transform.position += delta;
    }

    void ApplyGravity()
    {
        if (_cc != null && _cc.enabled)
        {
            if (_cc.isGrounded && _verticalVel < 0f)
                _verticalVel = -2f;
            else
                _verticalVel -= 20f * Time.deltaTime;
            _cc.Move(new Vector3(0f, _verticalVel * Time.deltaTime, 0f));
        }
        else if (_territory != null && _territory.TrySampleGroundY(transform.position, out float y))
        {
            Vector3 p = transform.position;
            p.y = y;
            transform.position = p;
        }
    }

    void FacePosition(Vector3 worldPos, bool instant)
    {
        Vector3 dir = worldPos - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude > 0.0001f)
            FaceDirection(dir.normalized, instant);
    }

    void FaceDirection(Vector3 flatDir, bool instant)
    {
        Quaternion targetRot = Quaternion.LookRotation(flatDir, Vector3.up);
        if (instant)
            transform.rotation = targetRot;
        else
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, turnSpeed * Time.deltaTime);
    }

    Transform FindNearestPlayer()
    {
        if (PlayerRegistry.Instance != null && PlayerRegistry.Instance.Count > 0)
        {
            Transform best = null;
            float bestSq = float.PositiveInfinity;
            var players = PlayerRegistry.Instance.Players;
            for (int i = 0; i < players.Count; i++)
            {
                var t = players[i];
                if (t == null) continue;
                var res = t.GetComponent<PlayerResources>();
                if (res != null && !res.IsAlive) continue;
                float sq = (t.position - transform.position).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    best = t;
                }
            }
            return best;
        }

        var tagged = GameObject.FindGameObjectWithTag("Player");
        return tagged != null ? tagged.transform : null;
    }

    static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }
}
