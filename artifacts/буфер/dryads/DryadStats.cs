using System;
using UnityEngine;

/// <summary>
/// Здоровье и получение урона дриадой. Реализует IDamageable, чтобы игрок и напарник
/// могли бить её мечом, алебардой, луком и магией.
/// </summary>
public class DryadStats : MonoBehaviour, IDamageable
{
    [Header("Здоровье")]
    public float maxHealth = 90f;
    public float destroyDelayOnDeath = 2.5f;

    [Header("Отброс")]
    public float mass = 120f;

    public float CurrentHealth { get; private set; }
    public bool IsAlive => !_dead && CurrentHealth > 0f;
    public bool IsDead => _dead;

    public Action<float, Vector3> onDamaged;
    public Action onDeath;

    private bool _dead;
    private CharacterController _cc;
    private Vector3 _knockbackVel;

    void Awake()
    {
        CurrentHealth = maxHealth;
        _cc = GetComponent<CharacterController>();
    }

    void Update()
    {
        if (_knockbackVel.sqrMagnitude > 0.001f)
        {
            Vector3 step = _knockbackVel * Time.deltaTime;
            if (_cc != null && _cc.enabled)
                _cc.Move(step);
            else
                transform.position += step;

            _knockbackVel = Vector3.MoveTowards(_knockbackVel, Vector3.zero, 14f * Time.deltaTime);
        }
    }

    public void TakeDamage(float amount)
    {
        TakeDamage(amount, transform.position + transform.forward);
    }

    public void TakeDamage(float amount, Vector3 sourcePosition)
    {
        if (!IsAlive || amount <= 0f) return;

        CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
        DamagePopup.Spawn(transform.position + Vector3.up * 3.2f, amount, new Color(0.45f, 0.95f, 0.45f));
        GameMessages.Hit("Дриада", amount);
        onDamaged?.Invoke(amount, sourcePosition);

        if (CurrentHealth <= 0f)
            Die();
    }

    public void TakeHit(HitInfo hit)
    {
        float dmg = hit.finalDamage > 0f ? hit.finalDamage : hit.rawDamage;
        TakeDamage(dmg, hit.sourcePosition);
    }

    public void ApplyKnockback(Vector3 force)
    {
        if (!IsAlive) return;
        float m = Mathf.Max(10f, mass);
        Vector3 flat = new Vector3(force.x, 0f, force.z);
        _knockbackVel += flat * (80f / m);
    }

    void Die()
    {
        if (_dead) return;
        _dead = true;
        onDeath?.Invoke();

        foreach (var col in GetComponentsInChildren<Collider>())
            col.enabled = false;
        if (_cc != null) _cc.enabled = false;

        // Наклон при гибели (визуальный отклик даже без отдельной анимации смерти)
        transform.rotation = Quaternion.Euler(78f, transform.eulerAngles.y, 0f);
        Destroy(gameObject, destroyDelayOnDeath);
    }
}
