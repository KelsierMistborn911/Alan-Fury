using UnityEngine;
public class PlayerResources : MonoBehaviour, IDamageable
{
    [Header("Здоровье")]
    public bool invincible = false;
    public float maxHealth = 100f;
    public float healthRegenPerSecond = 0f;
    public float healthRegenDelay = 3f;
    [Header("Выносливость")]
    public float maxStamina = 100f;
    public float staminaRegenPerSecond = 25f;
    public float staminaRegenDelay = 0.5f;
    public const float StaminaCellSize = 20f;
    public const int StaminaCellCount = 5;
    public const int MinStaminaCells = 1;
    public float maxRecoverRestSeconds = 30f;
    public float maxRecoverFillSeconds = 30f;

    [Header("Мана")]
    public float maxMana = 100f;
    public float manaRegenPerSecond = 15f;
    public float manaRegenDelay = 0.3f;

    [Header("Оборона (блок)")]
    public float maxGuard = 50f;
    public float guardRegenPerSecond = 10f;
    public float guardRegenDelay = 1.5f;
    [Tooltip("Доля входящего урона, проходящая при блоке. 0.5 = половина.")]
    [Range(0f, 1f)] public float blockDamageMultiplier = 0.5f;
    [Tooltip("Дуга перед игроком (град.), в которой блок гасит урон. Сзади — полный урон.")]
    [Range(0f, 360f)] public float blockArcAngle = 200f;

    [Header("Импульс атаки")]
    [Tooltip("Масса персонажа для бонуса урона от скорости движения (удар на Shift / комбо с уворотом).")]
    public float mass = 80f;

    [Header("Прерывание")]
    [Tooltip("Срыв замаха/удара, если урон не меньше.")]
    public float interruptMinDamage = 8f;
    [Tooltip("Срыв замаха/удара, если stagger не меньше.")]
    public float interruptMinStagger = 3.5f;

    // Текущие значения
    public float CurrentHealth { get; private set; }
    public float CurrentStamina { get; private set; }
    public float CurrentMana { get; private set; }
    public float CurrentGuard { get; private set; }

    public float HealthPercent => CurrentHealth / maxHealth;
    public float StaminaPercent => CurrentStamina / maxStamina;
    public float ManaPercent => CurrentMana / maxMana;
    public float GuardPercent => CurrentGuard / maxGuard;

    public bool HasStamina(float amount) => CurrentStamina >= amount;
    public bool HasMana(float amount) => CurrentMana >= amount;
    public bool IsAlive => CurrentHealth > 0f;
    public bool IsDead => CurrentHealth <= 0f;

    // Таймеры восстановления
    private float healthRegenTimer;
    private float staminaRegenTimer;
    private float _fullMaxStamina;
    private bool _recoveringMaxFill;
    private float _maxRecoverTimer;
    private float manaRegenTimer;
    private float guardRegenTimer;

    private HumanoidCombat _combat;
    private HumanoidLocomotion _loco;

    // События
    public System.Action<float> onHealthChanged;
    public System.Action<float> onStaminaChanged;
    public System.Action<float> onManaChanged;
    public System.Action<float> onGuardChanged;
    public System.Action onDeath;
    private bool _dead;

    void Awake()
    {
        CurrentHealth = maxHealth;
        CurrentStamina = maxStamina;
        CurrentMana = maxMana;
        CurrentGuard = maxGuard;
        _fullMaxStamina = StaminaCellCount * StaminaCellSize;
        maxStamina = Mathf.Clamp(maxStamina, StaminaCellSize * MinStaminaCells, _fullMaxStamina);
        CurrentStamina = Mathf.Min(CurrentStamina, maxStamina);
        _combat = GetComponent<HumanoidCombat>();
        _loco = GetComponent<HumanoidLocomotion>();
    }

    void OnEnable() => WeaponHitbox.Register(this);
    void OnDisable() => WeaponHitbox.Unregister(this);

    void Update()
    {
        RegenHealth();
        RegenStamina();
        TickMaxRecover();
        RegenMana();
        RegenGuard();
    }

    // ==================== Здоровье ====================

    void RegenHealth()
    {
        if (healthRegenTimer > 0f)
        {
            healthRegenTimer -= Time.deltaTime;
            return;
        }
        if (!IsDead && CurrentHealth < maxHealth && healthRegenPerSecond > 0)
        {
            float old = CurrentHealth;
            CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + healthRegenPerSecond * Time.deltaTime);
            if (CurrentHealth != old) onHealthChanged?.Invoke(CurrentHealth);
        }
    }

    // Урон без позиции источника (снаряды и пр.) — блок здесь не работает,
    // направленный блок идёт через перегрузку ниже.
    public void TakeDamage(float amount)
    {
        if (!IsAlive || invincible) return;

        CurrentHealth -= amount;
        DamagePopup.Spawn(transform.position + Vector3.up * 2f, amount, Color.red);
        GameMessages.PlayerHurt(amount);
        if (amount > 0.01f) GameMessages.SubtitleOnce("wounded", "Вы ранены", 12f);
        healthRegenTimer = healthRegenDelay;
        onHealthChanged?.Invoke(CurrentHealth);

        if (CurrentHealth <= 0f)
            Die();
    }

    // Урон с известной позицией атакующего: блок работает только в дуге спереди.
    public void TakeDamage(float amount, Vector3 sourcePosition)
    {
        if (!IsAlive || invincible) return;

        if (_combat != null && _combat.IsBlocking && IsInBlockArc(sourcePosition))
        {
            TakeBlockedDamage(amount);
            return;
        }
        TakeDamage(amount);
    }

    bool IsInBlockArc(Vector3 sourcePosition)
    {
        Vector3 to = sourcePosition - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 0.0001f) return true; // атакующий вплотную — считаем спереди
        return Vector3.Angle(transform.forward, to) <= blockArcAngle * 0.5f;
    }

    public void ApplyKnockback(Vector3 force)
    {
        bool blocked = _combat != null && _combat.IsBlocking;
        if (blocked && force.sqrMagnitude > 0.0001f)
        {
            Vector3 incoming = -force;
            incoming.y = 0f;
            if (incoming.sqrMagnitude > 0.0001f
                && Vector3.Angle(transform.forward, incoming) > blockArcAngle * 0.5f)
                blocked = false;
        }
        if (_loco != null) _loco.ApplyHitRecoil(force, blocked);
    }

    /// <summary>Полный хит (зоны пока только у волков). Игрок — обычный урон с учётом блока.</summary>
    public void TakeHit(HitInfo hit)
    {
        float dmg = hit.finalDamage > 0f ? hit.finalDamage : hit.rawDamage;
        bool blocked = _combat != null && _combat.IsBlocking && IsInBlockArc(hit.sourcePosition);
        TakeDamage(dmg, hit.sourcePosition);
        if (!blocked && _combat != null && ShouldInterrupt(hit, dmg))
            _combat.ReceiveHitShock(hit.isHeavy || hit.stagger >= 5.5f);
    }

    bool ShouldInterrupt(HitInfo hit, float dmg)
    {
        if (_loco != null && (_loco.IsDodging || _loco.IsRolling)) return false;
        return dmg >= interruptMinDamage || hit.stagger >= interruptMinStagger;
    }

    public void Heal(float amount)
    {
        if (IsDead) return;
        CurrentHealth = Mathf.Min(maxHealth, CurrentHealth + amount);
        onHealthChanged?.Invoke(CurrentHealth);
    }

    void Die()
    {
        if (_dead) return;
        _dead = true;
        CurrentHealth = 0f;
        onHealthChanged?.Invoke(CurrentHealth);
        onDeath?.Invoke();
    }

    // ==================== Выносливость ====================

    void RegenStamina()
    {
        if (staminaRegenTimer > 0f)
        {
            staminaRegenTimer -= Time.deltaTime;
            return;
        }
        if (CurrentStamina < maxStamina)
        {
            float old = CurrentStamina;
            CurrentStamina = Mathf.Min(maxStamina, CurrentStamina + staminaRegenPerSecond * Time.deltaTime);
            if (CurrentStamina != old) onStaminaChanged?.Invoke(CurrentStamina);
        }
    }

    public bool SpendStamina(float amount)
    {
        if (CurrentStamina >= amount)
        {
            CurrentStamina -= amount;
            staminaRegenTimer = staminaRegenDelay;
            ResetMaxRecoverWait();
            onStaminaChanged?.Invoke(CurrentStamina);
            if (CurrentStamina <= 0.0001f)
                GameMessages.SubtitleOnce("tired-low", "Стамина на исходе", 8f);
            return true;
        }
        GameMessages.SubtitleOnce("tired", "Вы устали", 8f);
        return false;
    }

    public bool CanAffordOrSecondWind(float amount)
    {
        if (amount <= 0f) return true;
        if (CurrentStamina >= amount) return true;
        return CanSecondWind() && StaminaAfterSecondWind() >= amount;
    }

    public bool TrySpendOrSecondWind(float amount)
    {
        if (amount <= 0f) return true;
        if (CurrentStamina >= amount)
            return SpendStamina(amount);
        if (CurrentStamina > 0.0001f)
        {
            GameMessages.SubtitleOnce("tired", "Вы устали", 8f);
            return false;
        }
        if (!TrySecondWind())
        {
            GameMessages.SubtitleOnce("tired", "Вы устали", 8f);
            return false;
        }
        return SpendStamina(amount);
    }

    bool CanSecondWind()
    {
        return CurrentStamina <= 0.0001f
            && maxStamina > StaminaCellSize * MinStaminaCells + 0.01f;
    }

    float StaminaAfterSecondWind()
    {
        return Mathf.Max(StaminaCellSize * MinStaminaCells, maxStamina - StaminaCellSize);
    }

    bool TrySecondWind()
    {
        if (!CanSecondWind()) return false;
        maxStamina = StaminaAfterSecondWind();
        CurrentStamina = maxStamina;
        staminaRegenTimer = staminaRegenDelay;
        ResetMaxRecoverWait();
        onStaminaChanged?.Invoke(CurrentStamina);
        GameMessages.SubtitleOnce("second-wind", "Второе дыхание", 12f);
        return true;
    }

    void ResetMaxRecoverWait()
    {
        _recoveringMaxFill = false;
        _maxRecoverTimer = 0f;
    }

    void TickMaxRecover()
    {
        if (maxStamina >= _fullMaxStamina - 0.01f)
        {
            ResetMaxRecoverWait();
            return;
        }

        _maxRecoverTimer += Time.deltaTime;
        if (!_recoveringMaxFill)
        {
            if (_maxRecoverTimer >= maxRecoverRestSeconds)
            {
                _recoveringMaxFill = true;
                _maxRecoverTimer = 0f;
            }
            return;
        }

        if (_maxRecoverTimer >= maxRecoverFillSeconds)
        {
            maxStamina = Mathf.Min(_fullMaxStamina, maxStamina + StaminaCellSize);
            CurrentStamina = Mathf.Min(CurrentStamina, maxStamina);
            onStaminaChanged?.Invoke(CurrentStamina);
            _recoveringMaxFill = false;
            _maxRecoverTimer = 0f;
        }
    }

    // ==================== Мана ====================

    void RegenMana()
    {
        if (manaRegenTimer > 0f)
        {
            manaRegenTimer -= Time.deltaTime;
            return;
        }
        if (CurrentMana < maxMana)
        {
            float old = CurrentMana;
            CurrentMana = Mathf.Min(maxMana, CurrentMana + manaRegenPerSecond * Time.deltaTime);
            if (CurrentMana != old) onManaChanged?.Invoke(CurrentMana);
        }
    }

    public bool SpendMana(float amount)
    {
        if (CurrentMana >= amount)
        {
            CurrentMana -= amount;
            manaRegenTimer = manaRegenDelay;
            onManaChanged?.Invoke(CurrentMana);
            return true;
        }
        return false;
    }

    // ==================== Оборона (блок) ====================

    void RegenGuard()
    {
        if (guardRegenTimer > 0f)
        {
            guardRegenTimer -= Time.deltaTime;
            return;
        }
        if (CurrentGuard < maxGuard && guardRegenPerSecond > 0)
        {
            CurrentGuard = Mathf.Min(maxGuard, CurrentGuard + guardRegenPerSecond * Time.deltaTime);
            onGuardChanged?.Invoke(CurrentGuard);
        }
    }

    // Блок: попап входящего урона голубым, затем половина уходит
    // в оборону → выносливость → здоровье по остатку.
    void TakeBlockedDamage(float incoming)
    {
        DamagePopup.Spawn(transform.position + Vector3.up * 2f, incoming,
                          new Color(0.55f, 0.8f, 1f), " заблокировано");
        // Блок оружием без щита (алебарда): проходит больше урона, пул обороны тает быстрее.
        float pass = blockDamageMultiplier;
        float guardCost = 1f;
        WeaponData blockWeapon = _combat != null && _combat.IsWeaponBlocking && _combat.loadout != null
            ? _combat.loadout.GetMainWeapon() : null;
        if (blockWeapon != null)
        {
            pass = blockWeapon.weaponBlockDamageMult;
            guardCost = 1f / Mathf.Max(0.1f, blockWeapon.weaponBlockGuardMult);
        }

        GameMessages.PlayerHurt(incoming * pass, blockWeapon != null ? "древко" : "щит");

        float remaining = incoming * pass;

        float fromGuard = Mathf.Min(CurrentGuard / guardCost, remaining);
        CurrentGuard = Mathf.Max(0f, CurrentGuard - fromGuard * guardCost);
        remaining -= fromGuard;
        guardRegenTimer = guardRegenDelay;
        onGuardChanged?.Invoke(CurrentGuard);

        if (remaining > 0f)
        {
            float fromStamina = Mathf.Min(CurrentStamina, remaining);
            CurrentStamina -= fromStamina;
            remaining -= fromStamina;
            staminaRegenTimer = staminaRegenDelay;
            ResetMaxRecoverWait();
            onStaminaChanged?.Invoke(CurrentStamina);
        }

        if (remaining > 0f)
        {
            CurrentHealth -= remaining;
            healthRegenTimer = healthRegenDelay;
            onHealthChanged?.Invoke(CurrentHealth);
            if (remaining > 0.01f) GameMessages.SubtitleOnce("wounded", "Вы ранены", 12f);
            if (CurrentHealth <= 0f)
                Die();
        }
    }
}