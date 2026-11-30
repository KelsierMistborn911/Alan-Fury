using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Простая локомоция оленя: CharacterController + поворот + аниматор.
/// ithappy Deer: параметры Vert (0 idle / 1 move) и State (0 walk / 1 run).
/// Дополнительно выставляет Speed, если параметр есть (как у волков).
/// </summary>
[RequireComponent(typeof(CharacterController))]
public class DeerLocomotion : MonoBehaviour
{
    [Header("Скорости")]
    [Tooltip("Шаг по тропе (м/с).")]
    public float walkSpeed = 2.2f;
    [Tooltip("Бег при Flee / Entering (м/с).")]
    public float runSpeed = 7.5f;
    [Tooltip("Порог прибытия (м).")]
    public float arriveThreshold = 1.25f;
    [Tooltip("Скорость поворота.")]
    public float rotationSpeed = 7f;
    [Tooltip("Гравитация для CC.")]
    public float gravity = -20f;

    [Header("Земля")]
    public LayerMask groundLayers = ~0;
    public float groundProbeHeight = 40f;

    [Header("Аниматор")]
    [Tooltip("Пусто — GetComponentInChildren.")]
    public Animator animator;
    [Tooltip("Порог Speed → run для параметра State (ithappy).")]
    public float runAnimThreshold = 4.5f;

    CharacterController _cc;
    float _verticalVel;
    float _currentSpeed;
    bool _moving;
    readonly HashSet<string> _animParams = new HashSet<string>();

    public float CurrentSpeed => _currentSpeed;
    public bool IsGrounded => _cc != null && _cc.isGrounded;

    void Awake()
    {
        _cc = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        CacheAnimParams();
    }

    void CacheAnimParams()
    {
        _animParams.Clear();
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (var p in animator.parameters) _animParams.Add(p.name);
    }

    bool HasParam(string name) =>
        animator != null && _animParams != null && _animParams.Contains(name);

    void SetFloatIf(string name, float v)
    {
        if (HasParam(name)) animator.SetFloat(name, v);
    }

    /// <summary>Идти к цели с заданной скоростью. true = прибыли.</summary>
    public bool MoveTo(Vector3 target, float speed, float dt)
    {
        if (_cc == null) return false;
        if (dt <= 0f) dt = Time.deltaTime;

        Vector3 pos = transform.position;
        Vector3 flat = target - pos;
        flat.y = 0f;
        float dist = flat.magnitude;
        if (dist <= arriveThreshold)
        {
            Stop();
            ApplyGravity(dt);
            return true;
        }

        Vector3 dir = flat / dist;
        FaceDir(dir, dt);

        float useSpeed = Mathf.Max(0f, speed);
        Vector3 delta = dir * useSpeed * dt;
        _currentSpeed = useSpeed;
        _moving = true;

        ApplyGravity(dt);
        delta.y = _verticalVel * dt;
        _cc.Move(delta);
        SnapToGroundSoft();
        PushAnimator();
        return false;
    }

    public void FaceTowards(Vector3 worldPoint, float dt)
    {
        Vector3 flat = worldPoint - transform.position;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) return;
        FaceDir(flat.normalized, dt);
    }

    void FaceDir(Vector3 dir, float dt)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        Quaternion want = Quaternion.LookRotation(dir, Vector3.up);
        transform.rotation = Quaternion.Slerp(transform.rotation, want, rotationSpeed * dt);
    }

    public void Stop()
    {
        _currentSpeed = 0f;
        _moving = false;
        PushAnimator();
    }

    void ApplyGravity(float dt)
    {
        if (_cc == null) return;
        if (_cc.isGrounded && _verticalVel < 0f) _verticalVel = -2f;
        else _verticalVel += gravity * dt;
    }

    void SnapToGroundSoft()
    {
        // Лёгкая подстройка Y через raycast, если CC не grounded после Move.
        if (_cc != null && _cc.isGrounded) return;
        Vector3 origin = transform.position + Vector3.up * groundProbeHeight;
        if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, groundProbeHeight * 2f, groundLayers,
                QueryTriggerInteraction.Ignore))
        {
            Vector3 p = transform.position;
            float targetY = hit.point.y;
            if (Mathf.Abs(p.y - targetY) < 2.5f)
            {
                p.y = Mathf.Lerp(p.y, targetY, 0.35f);
                transform.position = p;
            }
        }
    }

    void LateUpdate()
    {
        if (!_moving) PushAnimator();
    }

    void PushAnimator()
    {
        // Animator optional (debug capsules have none).
        if (animator == null) return;
        float spd = _moving ? _currentSpeed : 0f;
        SetFloatIf("Speed", spd);

        // ithappy Animals_FREE / Deer: Vert + State
        if (spd < 0.05f)
        {
            SetFloatIf("Vert", 0f);
            SetFloatIf("State", 0f);
        }
        else
        {
            SetFloatIf("Vert", 1f);
            SetFloatIf("State", spd >= runAnimThreshold ? 1f : 0f);
        }
    }

    public float WalkSpeed => walkSpeed;
    public float RunSpeed => runSpeed;
}
