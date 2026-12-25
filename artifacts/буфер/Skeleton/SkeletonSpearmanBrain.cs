using UnityEngine;

/// <summary>
/// Копейщик отряда. Слот и атака — только от SkeletonSquad.
/// После Disband — сам, слабый.
/// </summary>
[RequireComponent(typeof(HumanoidLocomotion))]
[RequireComponent(typeof(HumanoidCombat))]
public class SkeletonSpearmanBrain : MonoBehaviour
{
    public enum Mode { Slot, Attack, Broken }

    public HumanoidLocomotion locomotion;
    public HumanoidCombat combat;
    public PlayerResources resources;
    public NpcPerception perception;
    public SkeletonSquad squad;

    [Header("Слот")]
    public float arriveDistance = 0.8f;
    public int marchGait = 1;

    [Header("Атака")]
    public float attackRange = 2.4f;
    public float attackCooldown = 1.1f;
    public float brokenAggro = 16f;
    public float brokenLose = 24f;

    public int SlotIndex { get; set; } = -1;
    public Mode CurrentMode { get; private set; } = Mode.Slot;
    public bool InSlot { get; private set; }
    public Transform CurrentTarget { get; private set; }

    public static readonly System.Collections.Generic.List<SkeletonSpearmanBrain> Alive =
        new System.Collections.Generic.List<SkeletonSpearmanBrain>(32);

    Vector3 _slotPos;
    Vector3 _slotFace = Vector3.forward;
    int _slotGait = 1;
    float _nextAttack;

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<HumanoidLocomotion>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();
        if (resources == null) resources = GetComponent<PlayerResources>();
        if (perception == null) perception = GetComponent<NpcPerception>();
        if (perception == null) perception = gameObject.AddComponent<NpcPerception>();
        perception.ApplyHumanoid();
    }

    void Start()
    {
        if (resources != null) resources.onDeath += HandleDeath;
        if (combat != null) combat.DrawSword();
        if (!Alive.Contains(this)) Alive.Add(this);
        SkeletonSquad.ApplyEnemyLayer(gameObject);
    }

    void OnDestroy()
    {
        if (resources != null) resources.onDeath -= HandleDeath;
        if (squad != null) squad.ForgetSpearman(this);
        Alive.Remove(this);
    }

    void HandleDeath()
    {
        if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
        if (squad != null) squad.ForgetSpearman(this);
        Alive.Remove(this);
        enabled = false;
    }

    public void BindSquad(SkeletonSquad owner, int slot)
    {
        squad = owner;
        SlotIndex = slot;
        CurrentMode = Mode.Slot;
    }

    public void SetSlot(Vector3 worldPos, Vector3 face, int gait)
    {
        if (CurrentMode == Mode.Broken) return;
        _slotPos = worldPos;
        face.y = 0f;
        _slotFace = face.sqrMagnitude > 0.01f ? face.normalized : Vector3.forward;
        _slotGait = gait < 1 ? 1 : gait;
        if (CurrentMode != Mode.Attack)
            CurrentMode = Mode.Slot;
    }

    public void OrderAttack(Transform target)
    {
        if (CurrentMode == Mode.Broken) return;
        CurrentTarget = target;
        CurrentMode = Mode.Attack;
    }

    public void OrderHold()
    {
        if (CurrentMode == Mode.Broken) return;
        CurrentMode = Mode.Slot;
        CurrentTarget = null;
    }

    public void BreakRanks()
    {
        squad = null;
        CurrentMode = Mode.Broken;
        CurrentTarget = null;
    }

    void Update()
    {
        if (resources != null && resources.IsDead) return;
        var cc = GetComponent<CrowdControl>();
        if (cc != null && cc.IsStunned)
        {
            if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
            return;
        }

        if (CurrentMode == Mode.Broken)
        {
            TickBroken();
            return;
        }

        if (CurrentMode == Mode.Attack)
        {
            TickAttack();
            return;
        }

        TickSlot();
    }

    void TickSlot()
    {
        float dist = FlatDist(transform.position, _slotPos);
        InSlot = dist <= arriveDistance;
        if (InSlot)
        {
            if (locomotion != null)
            {
                locomotion.SetMove(Vector3.zero, 1, false);
                locomotion.SetFace(_slotFace);
            }
            return;
        }

        Vector3 dir = _slotPos - transform.position;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.01f)
        {
            if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
            return;
        }
        dir.Normalize();
        if (locomotion != null)
        {
            locomotion.SetMove(dir, _slotGait, false);
            locomotion.SetFace(dir);
        }
    }

    void TickAttack()
    {
        if (CurrentTarget == null || !IsAlive(CurrentTarget))
        {
            CurrentMode = Mode.Slot;
            CurrentTarget = null;
            TickSlot();
            return;
        }

        Vector3 to = CurrentTarget.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        Vector3 face = dist > 0.01f ? to / dist : _slotFace;

        if (locomotion != null) locomotion.SetFace(face);

        if (dist > attackRange)
        {
            if (locomotion != null) locomotion.SetMove(face, 1, false);
            return;
        }

        if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);

        if (Time.time >= _nextAttack && combat != null)
        {
            combat.CommandTarget = CurrentTarget;
            combat.AimDirection = face;
            if (combat.TryThrust())
                _nextAttack = Time.time + attackCooldown;
        }
    }

    void TickBroken()
    {
        if (CurrentTarget != null && !IsAlive(CurrentTarget))
            CurrentTarget = null;
        if (CurrentTarget != null && FlatDist(transform.position, CurrentTarget.position) > brokenLose)
            CurrentTarget = null;

        if (CurrentTarget == null && PlayerRegistry.Instance != null)
        {
            var near = PlayerRegistry.Instance.GetNearestFlat(transform.position, brokenAggro);
            if (near != null && IsAlive(near))
                CurrentTarget = near;
        }

        if (CurrentTarget == null)
        {
            if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
            return;
        }

        Vector3 to = CurrentTarget.position - transform.position;
        to.y = 0f;
        float dist = to.magnitude;
        Vector3 face = dist > 0.01f ? to / dist : transform.forward;
        if (locomotion != null) locomotion.SetFace(face);

        if (dist > attackRange)
        {
            if (locomotion != null) locomotion.SetMove(face, 1, false);
        }
        else
        {
            if (locomotion != null) locomotion.SetMove(Vector3.zero, 1, false);
            if (Time.time >= _nextAttack && combat != null)
            {
                combat.CommandTarget = CurrentTarget;
                combat.AimDirection = face;
                if (combat.TryThrust())
                    _nextAttack = Time.time + attackCooldown;
            }
        }
    }

    static float FlatDist(Vector3 a, Vector3 b)
    {
        a.y = 0f; b.y = 0f;
        return Vector3.Distance(a, b);
    }

    static bool IsAlive(Transform t)
    {
        if (t == null) return false;
        var r = t.GetComponent<PlayerResources>();
        return r == null || !r.IsDead;
    }
}
