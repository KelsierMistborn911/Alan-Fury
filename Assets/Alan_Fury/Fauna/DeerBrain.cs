using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// FSM оленя: Entering → TrailWalk ↔ Graze → Caution / Flee → Leaving.
/// Близко к игроку — Pathfinder с preferRoads; далеко — зонный ход к вейпоинтам без полного грида каждый кадр.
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

    public State CurrentState => _state;
    public int WaypointIndex => _wpIndex;

    State _state = State.Entering;
    int _wpIndex;
    float _grazeTimer;
    float _repathTimer;
    float _farSteerTimer;
    float _fleeTimer;
    float _outsideTimer;
    Vector3 _lastGoal;
    Vector3 _farGoal;
    Vector3 _leaveGoal;
    readonly List<Vector3> _path = new List<Vector3>(64);
    int _pathIndex;
    const float RepathGoalMoveSqr = 16f;
    bool _wired;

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
        Vector3 goal = ApplyCohesion(trails.GetWaypoint(_wpIndex));
        float speed = locomotion.runSpeed * 0.85f;
        if (FollowSmart(goal, speed, dt, preferRoads: true))
        {
            // Дошли до первого вейпоинта — начинаем цикл тропы.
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

        Vector3 goal = ApplyCohesion(trails.GetWaypoint(_wpIndex));
        if (FollowSmart(goal, locomotion.walkSpeed, dt, preferRoads: true))
        {
            _wpIndex = (_wpIndex + 1) % trails.WaypointCount;
            // Если вейпоинт совпал с точкой выпаса — пасёмся.
            if (IsNearGraze(transform.position))
                EnterState(State.Graze);
        }
    }

    void TickGraze(float dt)
    {
        if (locomotion != null) locomotion.Stop();
        _grazeTimer -= dt;
        if (_grazeTimer > 0f) return;

        grazeIndex++;
        if (trails != null && trails.GrazeCount > 0)
            grazeIndex %= trails.GrazeCount;
        if (trails != null && trails.WaypointCount > 0)
            _wpIndex = trails.NearestWaypointIndex(trails.GetGraze(grazeIndex));
        EnterState(State.TrailWalk);
    }

    void TickCaution(float dt)
    {
        // Настороженность: медленно уходим от угрозы вдоль тропы / чуть в сторону.
        Vector3 away = perception != null ? perception.FleeDirection() : transform.forward;
        Vector3 goal;
        if (trails != null && trails.WaypointCount > 0)
        {
            Vector3 wp = trails.GetWaypoint(_wpIndex);
            goal = wp + Flat(away) * 4f;
        }
        else
            goal = transform.position + Flat(away) * 6f;

        goal = ApplyCohesion(goal);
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
        FollowSmart(_leaveGoal, locomotion.runSpeed, dt, preferRoads: false);
        // Деспавн через TryDespawnIfOutside, когда вышли за карту.
    }

    bool IsNearGraze(Vector3 world)
    {
        if (trails == null || trails.GrazeCount == 0) return false;
        Vector3 g = trails.GetGraze(trails.NearestGrazeIndex(world));
        return FlatSqr(world, g) <= 9f;
    }

    Vector3 ApplyCohesion(Vector3 goal)
    {
        if (herd == null || cohesionWeight <= 0f) return goal;
        if (!herd.TryGetHerdCenter(out Vector3 center, out int count) || count <= 1) return goal;

        float sep = FlatDist(transform.position, center);
        if (sep <= maxHerdSeparation * 0.5f) return goal;

        Vector3 pull = center - transform.position;
        pull.y = 0f;
        goal += pull.normalized * (cohesionWeight * Mathf.Min(sep, maxHerdSeparation));
        return goal;
    }

    /// <summary>
    /// Близко к игроку — Pathfinder (preferRoads на тропах).
    /// Далеко — зонный ход к цели / вейпоинту без перестроения грида каждый кадр.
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
            // Лёгкая зонная коррекция: если Pathfinder готов и цель непроходима — snap.
            if (pathfinder != null && pathfinder.IsReady && pathfinder.ContainsWorld(goal))
            {
                if (!pathfinder.IsWalkableWorld(goal))
                    _farGoal = pathfinder.NearestWalkableWorld(goal, out _);
            }
        }
        if (locomotion == null) return false;
        return locomotion.MoveTo(_farGoal, speed, dt);
    }

    bool FollowPath(Vector3 goal, float speed, float dt, bool preferRoads)
    {
        if (locomotion == null) return false;

        bool onGrid = pathfinder != null && pathfinder.IsReady
                      && pathfinder.ContainsWorld(goal)
                      && pathfinder.ContainsWorld(transform.position);
        if (!onGrid)
            return locomotion.MoveTo(goal, speed, dt);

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
            return locomotion.MoveTo(goal, speed, dt);

        Vector3 wp = _path[_pathIndex];
        if (locomotion.MoveTo(wp, speed, dt))
        {
            _pathIndex++;
            if (_pathIndex >= _path.Count) return true;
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
        bool outside = pathfinder != null && pathfinder.IsReady
                       && !pathfinder.ContainsWorld(transform.position);
        // Также: далеко за leave goal.
        if (!outside && _state == State.Leaving)
            outside = FlatDist(transform.position, _leaveGoal) < 3f
                      && (pathfinder == null || !pathfinder.IsReady
                          || !pathfinder.ContainsWorld(transform.position + Flat(_leaveGoal - transform.position).normalized * 5f));

        if (outside)
        {
            _outsideTimer += dt;
            if (_outsideTimer >= despawnOutsideSeconds)
            {
                if (herd != null) herd.NotifyDeerDespawned(this);
                Destroy(gameObject);
            }
        }
        else _outsideTimer = 0f;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward; }
    static float FlatSqr(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return dx * dx + dz * dz;
    }
    static float FlatDist(Vector3 a, Vector3 b) => Mathf.Sqrt(FlatSqr(a, b));
}
