using UnityEngine;

/// <summary>
/// Ввод игрока → HumanoidCombat.
/// На префабе игрока остаётся этот скрипт (наследует машину, поля сериализуются).
/// NPC / скелет вешают только HumanoidCombat и вызывают TryThrust / TryHoldAttack сами.
/// </summary>
public class CombatController3D : HumanoidCombat
{
    protected override bool UsesAttackApproach => true;

    protected override void Awake()
    {
        if (sheathAfterPeaceSeconds <= 0f) sheathAfterPeaceSeconds = 60f;
        combatLingerSeconds = 10f;
        if (targeting == null) targeting = GetComponent<PlayerTargeting>();
        _composer = GetComponent<SpellComposer>();
        _spellSlots = GetComponent<SpellSlots>();
        _spells = GetComponent<SpellController>();
        base.Awake();
        _mainCamera = Camera.main;
        if (targeting == null)
            Debug.LogError("[CombatController3D] Нет PlayerTargeting на объекте. Добавь компонент.");
        if (stance == null)
            Debug.LogError("[CombatController3D] Нет PlayerStance на объекте. Добавь компонент.");
        if (targeting != null && EnemyLayers.value == 0)
            EnemyLayers = targeting.enemyLayers;
    }

    protected override bool ChaseStillOn
    {
        get
        {
            var pack = WerewolfPackManager.Instance;
            return pack != null && pack.IsHunting(transform);
        }
    }

    // Игрок видит линию клинка вне удара (WeaponHitbox.ShowReady).
    protected override bool BladeLineVisualAllowed => true;

    [Header("Игрок: захват цели")]
    public PlayerTargeting targeting;

    [Header("Игрок: клавиши")]
    public KeyCode blockKey = KeyCode.Mouse1;
    public KeyCode parryKey = KeyCode.F;
    [Tooltip("Q занята панелью быстрых слотов (QuickSlotBar), поэтому выпад теперь на G.")]
    public KeyCode thrustKey = KeyCode.G;
    public KeyCode swordToggleKey = KeyCode.Alpha1;
    public KeyCode shieldToggleKey = KeyCode.Alpha2;
    // sheathKey больше не используется — ForcePeace на зажатый Tab

    private Camera _mainCamera;
    private SpellComposer _composer;
    private SpellSlots _spellSlots;
    private SpellController _spells;
    private float _tabHoldStart = -1f;
    private const float TabHoldTime = 0.35f;

    public override void ClearTarget()
    {
        base.ClearTarget();
        if (targeting != null) targeting.ClearTarget();
    }

    protected override void Update()
    {
        SyncPlayerAim();
        TickWeaponToggleInput();
        TickPlayerCombatInput();
        base.Update();
        if (targeting != null)
            targeting.SetAutoTarget(AutoTarget);
    }

    void SyncPlayerAim()
    {
        if (targeting != null)
        {
            combatFaceRange = targeting.combatFaceRange;
            if (EnemyLayers.value == 0)
                EnemyLayers = targeting.enemyLayers;

            targeting.TickLock();
            if (IsCharging || IsBlocking)
                targeting.TryAcquireIfNeeded();

            if (Input.GetKeyDown(KeyCode.LeftShift))
                targeting.SaveAndClearForShift();
            if (Input.GetKeyUp(KeyCode.LeftShift))
                targeting.RestoreAfterShift();

            targeting.UpdateMarker();

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                _tabHoldStart = Time.time;
                targeting.ToggleOrAcquireByTab();
            }
            if (Input.GetKey(KeyCode.Tab))
            {
                if (_tabHoldStart > 0f && Time.time - _tabHoldStart >= TabHoldTime)
                {
                    EnterForcePeace();
                    _tabHoldStart = -1f;
                }
            }
            else
            {
                _tabHoldStart = -1f;
            }

            CommandTarget = targeting.CurrentTarget;
            if (AutoTarget == null)
                AutoTarget = targeting.AutoTarget;
            else
                targeting.SetAutoTarget(AutoTarget);
        }

        AimDirection = ComputeMouseAim();
    }

    Vector3 ComputeMouseAim()
    {
        if (_mainCamera == null) _mainCamera = Camera.main;
        if (_mainCamera == null) return transform.forward;
        Ray ray = _mainCamera.ScreenPointToRay(Input.mousePosition);
        if (!new Plane(Vector3.up, transform.position).Raycast(ray, out float dist))
            return transform.forward;
        Vector3 dir = ray.GetPoint(dist) - transform.position;
        dir.y = 0f;
        return dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
    }

    void TickPlayerCombatInput()
    {
        if (resources != null && resources.IsDead) { AttackHeld = false; return; }
        if (IsComposing()) { AttackHeld = false; return; }
        if (_spells != null && _spells.BlocksMelee) { AttackHeld = false; return; }
        if (loadout != null && loadout.HasTwoHandWeapon()
            && loadout.GetMainWeapon() != null && loadout.GetMainWeapon().isRanged)
        {
            AttackHeld = false;
            return;
        }

        if (IsArmed && Input.GetKeyDown(parryKey))
            TryParry();

        bool blocking = IsShieldArmed && Input.GetKey(blockKey) && loadout != null && loadout.HasShield();
        AttackHeld = Input.GetMouseButton(0) && !blocking;

        if (IsCharging && Input.GetKeyDown(KeyCode.Space))
        {
            CancelCharge();
            AttackHeld = false;
            return;
        }

        if (IsCharging)
        {
            if (Input.GetMouseButtonUp(0) && isHoldingAttack)
                ReleaseAttack();
            return;
        }

        if (IsAttacking) return;

        bool wantsBlock = IsShieldArmed && Input.GetKey(blockKey) && loadout != null && loadout.HasShield();
        SetBlocking(wantsBlock);

        if (wantsBlock)
        {
            if (Input.GetMouseButtonDown(0)) TryBlockAttack();
            return;
        }

        if (Input.GetMouseButtonDown(0) && movement != null &&
            (movement.IsDodging || movement.TimeSinceDodgeEnd <= dodgeAttackBufferAfter))
        {
            TryDodgeAttack();
            return;
        }

        if (Input.GetKeyDown(thrustKey) && !QuickSlotBar.ClaimsKey(thrustKey))
        {
            TryThrust();
            return;
        }

        if (Input.GetMouseButtonDown(0))
            TryHoldAttack();
    }

    protected override void SampleAttackMoveMode()
    {
        _attackMoveMode = AttackMoveMode.None;
        if (!Input.GetKey(KeyCode.LeftShift)) return;
        float v = Input.GetAxisRaw("Vertical");
        if (v > 0.1f) _attackMoveMode = AttackMoveMode.Stop;
        else if (v < -0.1f) _attackMoveMode = AttackMoveMode.TurnStrike;
    }

    protected override float ExtraMomentumSpeed()
    {
        if (_dodgeAttackPerfectFlag && movement != null) return movement.DodgeSpeedValue;
        if (Input.GetKey(KeyCode.LeftShift) && movement != null) return movement.CurrentSpeed;
        return 0f;
    }

    bool IsComposing()
    {
        return _composer != null && _composer.IsComposing;
    }

    void TickWeaponToggleInput()
    {
        if (IsAttacking) return;
        // Режим заклинаний быстрых слотов (Q): цифры 1–4 не двигают меч/щит.
        if (QuickSlotBar.CapturesDigits) return;

        if (Input.GetKeyDown(swordToggleKey))
        {
            if (_composer != null && _composer.HoldsFocus(SpellChannel.Hand1))
            {
                _composer.ReleaseFocus();
                DrawSword();
                return;
            }
            if (IsComposing()) return;
            HandleHandToggle(SpellChannel.Hand1, true);
        }
        if (Input.GetKeyDown(shieldToggleKey))
        {
            if (_composer != null && _composer.HoldsFocus(SpellChannel.Hand2))
            {
                _composer.ReleaseFocus();
                DrawShield();
                return;
            }
            if (IsComposing()) return;
            HandleHandToggle(SpellChannel.Hand2, false);
        }
        // ForcePeace теперь на зажатый Tab, не на R
    }

    void HandleHandToggle(SpellChannel ch, bool sword)
    {
        if (_spellSlots != null && _spellSlots.IsDrawn(ch))
        {
            if (_spells != null && _spells.IsAiming)
                return;
            if (_spells != null) _spells.TryStow(ch);
            else _spellSlots.TrySuspend(ch);
            if (loadout != null)
            {
                if (ch == SpellChannel.Hand1) loadout.rightHandMagic = false;
                else loadout.leftHandMagic = false;
            }
            if (sword) DrawSword();
            else DrawShield();
            return;
        }

        if (sword) ToggleSword();
        else ToggleShield();
    }
}
