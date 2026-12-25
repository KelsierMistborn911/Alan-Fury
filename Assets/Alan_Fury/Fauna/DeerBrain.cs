using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// FSM оленя: Entering → TrailWalk ↔ Graze → Caution / Flee → Leaving.
/// Близко к игроку (если Pathfinder готов) — Pathfinder с preferRoads;
/// в гекс-стриме / без Pathfinder — обход препятствий по feeler'ам и MapGrid.
/// </summary>
[RequireComponent(typeof(DeerLocomotion))]
[RequireComponent(typeof(DeerPerception))]
public class DeerBrain : MonoBehaviour
{
    public enum State { Entering, TrailWalk, Graze, Caution, Flee, Leaving }

    [Header("Ссылки (пусто — GetComponent / менеджер)")]
    public DeerLocomotion locomotion;
    public DeerPerception perception;
    public Pathfinder pathfinder;
    public DeerTrailNetwork trails;
    public FaunaHerdManager herd;

    [Header("Тропа / выпас")]
    [Tooltip("Индекс стартовой точки выпаса (менеджер задаёт при спавне).")]
    public int grazeIndex;
    [Tooltip("Сколько секунд пастись на точке.")]
    public float grazeDuration = 8f;
    [Tooltip("Разброс длительности выпаса (±сек).")]
    public float grazeDurationJitter = 3f;
    [Tooltip("Интервал перестроения пути у Pathfinder (сек).")]
    public float pathRepathInterval = 0.55f;

    [Header("Дальняя / ближняя ИИ")]
    [Tooltip("Ближе этого к игроку — полный Pathfinder вокруг деревьев.")]
    public float nearPlayerDistance = 55f;
    [Tooltip("Интервал дальнего зонного шага (сек).")]
    public float farSteerInterval = 0.35f;

    [Header("Стая")]
    [Tooltip("Мягкая сплочённость: тяга к центру стада (м/с добавка к цели).")]
    public float cohesionWeight = 0.35f;
    [Tooltip("Макс. отрыв от центра стада до коррекции цели (м).")]
    public float maxHerdSeparation = 18f;

    [Header("Бегство / уход")]
    [Tooltip("Сколько секунд Flee до перехода в Leaving (если угроза не ушла).")]
    public float fleeToLeaveAfter = 6f;
    [Tooltip("Запас за краем карты при уходе (м).")]
    public float leaveBeyondMeters = 45f;
    [Tooltip("Деспавн, когда вне ContainsWorld дольше этого (сек).")]
    public float despawnOutsideSeconds = 2.5f;
    [Tooltip("Максимальное время в Leaving до гарантированного деспавна, если далеко от игрока (сек).")]
    public float maxLeavingSeconds = 25f;

    public State CurrentState => _state;
    public int WaypointIndex => _wpIndex;

    State _state = State.Entering;
    int _wpIndex;
    float _grazeTimer;
    float _repathTimer;
    float _farSteerTimer;
    float _fleeTimer;
    float _leavingTimer;
    float _outsideTimer;
    Vector3 _lastGoal;
    Vector3 _farGoal;
    Vector3 _leaveGoal;
    readonly List<Vector3> _path = new List<Vector3>(64);
    int _pathIndex;
    const float RepathGoalMoveSqr = 16f;
    bool _wired;

    static readonly float[] FeelerAngles = { 0f, 35f, -35f, 70f, -70f, 110f, -110f };

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<DeerLocomotion>();
        if (perception == null) perception = GetComponent<DeerPerception>();
    }

    /// <summary>Вызывается менеджером после спавна.</summary>
    public void Wire(FaunaHerdManager manager, DeerTrailNetwork network, Pathfinder pf, int startGraze)
    {
        herd = manager;
        trails = network;
        pathfinder = pf;
        grazeIndex = startGraze;
        if (locomotion != null)
            locomotion.trails = network;
        if (trails != null && trails.WaypointCount > 0)
            _wpIndex = trails.NearestWaypointIndex(trails.GetGraze(startGraze));
        _wired = true;
        EnterState(State.Entering);
    }

    void Start()
    {
        if (!_wired)
        {
            if (herd == null) herd = FaunaHerdManager.Instance;
            if (herd != null)
            {
                if (trails == null) trails = herd.trails;
                if (pathfinder == null) pathfinder = herd.pathfinder;
            }
            if (pathfinder == null) pathfinder = FindObjectOfType<Pathfinder>();
            if (trails == null) trails = FindObjectOfType<DeerTrailNetwork>();
            if (locomotion != null && locomotion.trails == null)
                locomotion.trails = trails;
            _wired = true;
            EnterState(State.Entering);
        }
    }

    void Update()
    {
        if (locomotion == null) return;
        float dt = Time.deltaTime;

        // Угроза перебивает мирные состояния.
        if (perception != null)
        {
            if (perception.Level == DeerPerception.ThreatLevel.Flee
                && _state != State.Flee && _state != State.Leaving)
                EnterState(State.Flee);
            else if (perception.Level == DeerPerception.ThreatLevel.Caution
                     && (_state == State.TrailWalk || _state == State.Graze || _state == State.Entering))
                EnterState(State.Caution);
        }

        switch (_state)
        {
            case State.Entering: TickEntering(dt); break;
            case State.TrailWalk: TickTrailWalk(dt); break;
            case State.Graze: TickGraze(dt); break;
            case State.Caution: TickCaution(dt); break;
            case State.Flee: TickFlee(dt); break;
            case State.Leaving: TickLeaving(dt); break;
        }

        TryDespawnIfOutside(dt);
    }

    void EnterState(State next)
    {
        _state = next;
        ClearPath();
        switch (next)
        {
            case State.Entering:
                if (trails != null && trails.WaypointCount > 0)
                    _wpIndex = trails.NearestWaypointIndex(transform.position);
                break;
            case State.Graze:
                _grazeTimer = grazeDuration + Random.Range(-grazeDurationJitter, grazeDurationJitter);
                if (_grazeTimer < 2f) _grazeTimer = 2f;
                if (locomotion != null) locomotion.Stop();
                break;
            case State.Flee:
                _fleeTimer = 0f;
                break;
            case State.Leaving:
                {
                    _leavingTimer = 0f;
                    Vector3 dir = perception != null ? perception.FleeDirection() : transform.forward;
                    if (trails != null)
                        _leaveGoal = trails.EdgeExitPoint(transform.position, dir, leaveBeyondMeters);
                    else
                        _leaveGoal = transform.position + Flat(dir) * leaveBeyondMeters;
                }
                break;
        }
    }

    void TickEntering(float dt)
    {
        if (trails == null || trails.WaypointCount == 0)
        {
            EnterState(State.Graze);
            return;
        }
        bool isGrazeWp = trails.IsGrazeWaypoint(_wpIndex);
        Vector3 goal = ApplyCohesion(trails.GetWaypoint(_wpIndex), isGrazeWp);
        float speed = locomotion.runSpeed * 0.85f;
        if (FollowSmart(goal, speed, dt, preferRoads: true))
        {
            // Дошли до первого вейпоинта — начинаем цикл тропы.
            _wpIndex = (_wpIndex + 1) % trails.WaypointCount;
            EnterState(State.TrailWalk);
        }
    }

    void TickTrailWalk(float dt)
    {
        if (trails == null || trails.WaypointCount == 0)
        {
            EnterState(State.Graze);
            return;
        }

        bool isGrazeWp = trails.IsGrazeWaypoint(_wpIndex);
        Vector3 wp = trails.GetWaypoint(_wpIndex);
        Vector3 goal = ApplyCohesion(wp, isGrazeWp);
        if (FollowSmart(goal, locomotion.walkSpeed, dt, preferRoads: true))
        {
            if (isGrazeWp || IsNearGraze(transform.position))
            {
                grazeIndex = trails.NearestGrazeIndex(transform.position);
                // Не двигаем _wpIndex до конца выпаса — TickGraze перейдёт к (_wpIndex + 1).
                EnterState(State.Graze);
            }
            else
            {
                _wpIndex = (_wpIndex + 1) % trails.WaypointCount;
            }
        }
    }

    void TickGraze(float dt)
    {
        if (locomotion != null) locomotion.Stop(dt);
        _grazeTimer -= dt;
        if (_grazeTimer > 0f) return;

        // После выпаса идём строго к СЛЕДУЮЩЕМУ вейпоинту тропы, не перескакивая промежуточные.
        if (trails != null && trails.WaypointCount > 0)
            _wpIndex = (_wpIndex + 1) % trails.WaypointCount;
        if (trails != null && trails.GrazeCount > 0)
            grazeIndex = (grazeIndex + 1) % trails.GrazeCount;
        EnterState(State.TrailWalk);
    }

    void TickCaution(float dt)
    {
        Vector3 away = perception != null ? perception.FleeDirection() : transform.forward;
        Vector3 goal;
        if (trails != null && trails.WaypointCount > 0)
        {
            Vector3 wp = trails.GetWaypoint(_wpIndex);
            goal = wp + Flat(away) * 4f;
        }
        else
            goal = transform.position + Flat(away) * 6f;

        goal = ApplyCohesion(goal, dampenNearTarget: false);
        FollowSmart(goal, locomotion.walkSpeed * 0.9f, dt, preferRoads: true);

        if (perception == null || perception.Level == DeerPerception.ThreatLevel.None)
            EnterState(State.TrailWalk);
        else if (perception.Level == DeerPerception.ThreatLevel.Flee)
            EnterState(State.Flee);
    }

    void TickFlee(float dt)
    {
        _fleeTimer += dt;
        Vector3 away = perception != null ? perception.FleeDirection() : transform.forward;
        Vector3 goal = transform.position + Flat(away) * 18f;
        if (trails != null)
            goal.y = trails.SampleY(goal);
        FollowSmart(goal, locomotion.runSpeed, dt, preferRoads: false);

        if (perception != null && perception.Level == DeerPerception.ThreatLevel.None && _fleeTimer > 2f)
            EnterState(State.TrailWalk);
        else if (_fleeTimer >= fleeToLeaveAfter)
            EnterState(State.Leaving);
    }

    void TickLeaving(float dt)
    {
        _leavingTimer += dt;
        FollowSmart(_leaveGoal, locomotion.runSpeed, dt, preferRoads: false);
    }

    bool IsNearGraze(Vector3 world)
    {
        if (trails == null || trails.GrazeCount == 0) return false;
        Vector3 g = trails.GetGraze(trails.NearestGrazeIndex(world));
        return FlatSqr(world, g) <= 16f; // 4 м
    }

    Vector3 ApplyCohesion(Vector3 goal, bool dampenNearTarget)
    {
        if (herd == null || cohesionWeight <= 0f) return goal;
        if (!herd.TryGetHerdCenter(out Vector3 center, out int count) || count <= 1) return goal;

        float sep = FlatDist(transform.position, center);
        if (sep <= maxHerdSeparation * 0.5f) return goal;

        // У точек выпаса ослабляем сдвиг цели, чтобы сплочённость не уводила оленя мимо триггера выпаса.
        float scale = 1f;
        if (dampenNearTarget)
        {
            float distToGoal = FlatDist(transform.position, goal);
            scale = Mathf.Clamp01((distToGoal - 3f) / 8f);
            if (scale <= 0.01f) return goal;
        }

        Vector3 pull = center - transform.position;
        pull.y = 0f;
        if (pull.sqrMagnitude < 0.0001f) return goal;
        goal += pull.normalized * (cohesionWeight * Mathf.Min(sep, maxHerdSeparation) * scale);
        return goal;
    }

    /// <summary>
    /// Близко к игроку + Pathfinder готов → Pathfinder (preferRoads на тропах).
    /// Иначе (гекс-стрим или далеко) → руление с обходом препятствий по feeler'ам.
    /// </summary>
    bool FollowSmart(Vector3 goal, float speed, float dt, bool preferRoads)
    {
        goal = ClampGoal(goal);
        bool near = IsNearPlayer();
        if (!near)
            return FollowFar(goal, speed, dt);
        return FollowPath(goal, speed, dt, preferRoads);
    }

    bool IsNearPlayer()
    {
        if (perception == null) return true;
        perception.EnsurePlayer();
        if (perception.player == null) return true;
        return FlatDist(transform.position, perception.player.position) <= nearPlayerDistance;
    }

    bool FollowFar(Vector3 goal, float speed, float dt)
    {
        _farSteerTimer -= dt;
        if (_farSteerTimer <= 0f || FlatSqr(goal, _farGoal) > RepathGoalMoveSqr)
        {
            _farSteerTimer = farSteerInterval;
            _farGoal = goal;
            if (pathfinder != null && pathfinder.IsReady && pathfinder.ContainsWorld(goal))
            {
                if (!pathfinder.IsWalkableWorld(goal))
                    _farGoal = pathfinder.NearestWalkableWorld(goal, out _);
            }
        }
        return MoveWithObstacleAvoidance(_farGoal, speed, dt);
    }

    bool FollowPath(Vector3 goal, float speed, float dt, bool preferRoads)
    {
        if (locomotion == null) return false;

        bool onGrid = pathfinder != null && pathfinder.IsReady
                      && pathfinder.ContainsWorld(goal)
                      && pathfinder.ContainsWorld(transform.position);
        if (!onGrid)
            return MoveWithObstacleAvoidance(goal, speed, dt);

        _repathTimer -= dt;
        bool need = _path.Count == 0 || _pathIndex >= _path.Count
                    || _repathTimer <= 0f
                    || FlatSqr(goal, _lastGoal) > RepathGoalMoveSqr;
        if (need)
        {
            _repathTimer = pathRepathInterval;
            _lastGoal = goal;
            if (pathfinder.TryFindPath(transform.position, goal, _path, avoidRoads: false, preferRoads: preferRoads))
                _pathIndex = 0;
            else
                _path.Clear();
        }

        if (_path.Count == 0)
            return MoveWithObstacleAvoidance(goal, speed, dt);

        Vector3 wp = _path[_pathIndex];
        if (locomotion.MoveTo(wp, speed, dt))
        {
            _pathIndex++;
            if (_pathIndex >= _path.Count) return true;
        }
        return false;
    }

    /// <summary>Движение к цели с простым обходом стволов (MapGrid + короткий луч), когда Pathfinder недоступен.</summary>
    bool MoveWithObstacleAvoidance(Vector3 goal, float speed, float dt)
    {
        if (locomotion == null) return false;

        Vector3 pos = transform.position;
        Vector3 toGoal = goal - pos;
        toGoal.y = 0f;
        float dist = toGoal.magnitude;
        if (dist <= locomotion.arriveThreshold)
        {
            locomotion.Stop(dt);
            return true;
        }

        Vector3 baseDir = toGoal / dist;
        float probe = Mathf.Min(4.5f, dist);
        Vector3 chosenDir = baseDir;

        if (IsDirectionBlocked(pos, baseDir, probe))
        {
            for (int i = 1; i < FeelerAngles.Length; i++)
            {
                Vector3 cand = Quaternion.Euler(0f, FeelerAngles[i], 0f) * baseDir;
                if (!IsDirectionBlocked(pos, cand, probe))
                {
                    chosenDir = cand;
                    break;
                }
            }
        }

        Vector3 steerTarget = (chosenDir == baseDir) ? goal : (pos + chosenDir * Mathf.Max(probe, locomotion.arriveThreshold + 1f));
        return locomotion.MoveTo(steerTarget, speed, dt) && chosenDir == baseDir;
    }

    bool IsDirectionBlocked(Vector3 pos, Vector3 dir, float probeDist)
    {
        if (trails != null)
        {
            if (trails.IsBlockedWorld(pos + dir * Mathf.Min(2.2f, probeDist))) return true;
            if (probeDist > 2.5f && trails.IsBlockedWorld(pos + dir * probeDist)) return true;
        }
        return false;
    }

    Vector3 ClampGoal(Vector3 goal)
    {
        if (pathfinder == null || !pathfinder.IsReady) return goal;
        if (!pathfinder.ContainsWorld(goal)) return goal;
        return pathfinder.NearestWalkableWorld(goal, out _);
    }

    void ClearPath()
    {
        _path.Clear();
        _pathIndex = 0;
        _repathTimer = 0f;
    }

    void TryDespawnIfOutside(float dt)
    {
        bool inside = trails != null
            ? trails.ContainsWorld(transform.position)
            : (pathfinder == null || !pathfinder.IsReady || pathfinder.ContainsWorld(transform.position));

        bool outside = !inside;
        if (!outside && _state == State.Leaving)
        {
            bool reachedExit = FlatDist(transform.position, _leaveGoal) < 4f;
            bool timedOutFar = _leavingTimer >= maxLeavingSeconds && !IsNearPlayer();
            if (reachedExit || timedOutFar)
                outside = true;
        }

        if (outside)
        {
            _outsideTimer += dt;
            if (_outsideTimer >= despawnOutsideSeconds)
            {
                if (herd != null) herd.NotifyDeerDespawned(this);
                Destroy(gameObject);
            }
        }
        else
        {
            _outsideTimer = 0f;
        }
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward; }
    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
    static float FlatDist(Vector3 a, Vector3 b) => Mathf.Sqrt(FlatSqr(a, b));
}
