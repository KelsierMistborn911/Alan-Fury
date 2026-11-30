using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Факел в руке. Смотрит PlayerLoadout: если в левой/правой руке WeaponType.Torch —
/// строит палку + пламя + TorchLight у кисти, иначе убирает (света нет).
/// Добавляется сам из Inventory.Start. Префаб не трогает.
/// </summary>
[DisallowMultipleComponent]
public class TorchHand : MonoBehaviour
{
    [Header("Ссылки (пусто — найдутся сами)")]
    public PlayerLoadout loadout;
    public WeaponVisual weaponVisual;
    public HumanoidCombat combat;
    public Transform leftHandBone;
    public Transform rightHandBone;

    [Header("Положение")]
    [Tooltip("Смещение хвата от кисти в осях игрока (x — наружу).")]
    public Vector3 gripOffset = new Vector3(0.02f, 0.02f, 0.06f);
    [Tooltip("Наклон верха вперёд, град.")]
    public float tiltForward = 12f;
    [Tooltip("Наклон верха наружу, град.")]
    public float tiltOutward = 8f;
    [Tooltip("Если кость руки не нашлась (x — наружу).")]
    public Vector3 fallbackOffset = new Vector3(0.35f, 1.05f, 0.3f);

    [Header("Свет")]
    [Tooltip("Множитель круга на кронах и траве (LocalLightNature).")]
    public float natureStrength = 1.6f;
    [Range(0.5f, 4f)] public float natureFalloff = 1.5f;

    [Tooltip("Прятать щит/меч в той руке, где факел.")]
    public bool hideHandGear = true;

    public bool IsLit => _torch != null;
    public bool InLeftHand => _hand == Hand.Left;
    public TorchLight Flame => _flame;

    enum Hand { None, Left, Right }

    static readonly string[] LeftNames = { "LeftHand", "Hand_L", "Hand.L", "L_Hand", "Left_Hand", "L Hand", "Hand_Left" };
    static readonly string[] RightNames = { "RightHand", "Hand_R", "Hand.R", "R_Hand", "Right_Hand", "R Hand", "Hand_Right" };
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    Hand _hand = Hand.None;
    GameObject _torch;
    TorchLight _flame;
    Material _stickMat;
    Material _headMat;
    Material _flameMat;
    bool _hidShield;
    bool _hidSword;
    bool _bonesSearched;

    void Awake()
    {
        if (loadout == null) loadout = GetComponent<PlayerLoadout>();
        if (weaponVisual == null) weaponVisual = GetComponent<WeaponVisual>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();
    }

    void OnDisable()
    {
        Drop();
        _hand = Hand.None;
    }

    void LateUpdate()
    {
        Hand want = WantedHand();
        if (want != _hand)
        {
            Drop();
            _hand = want;
            if (want != Hand.None) Build();
        }
        if (_torch == null) return;

        Follow();
        HideGear();
    }

    Hand WantedHand()
    {
        if (loadout == null) return Hand.None;
        if (TorchKit.IsTorch(loadout.leftHandWeapon)) return Hand.Left;
        if (TorchKit.IsTorch(loadout.rightHandWeapon)) return Hand.Right;
        return Hand.None;
    }

    void Build()
    {
        if (!_bonesSearched)
        {
            if (leftHandBone == null) leftHandBone = FindBone(true);
            if (rightHandBone == null) rightHandBone = FindBone(false);
            _bonesSearched = true;
        }

        _torch = new GameObject("Torch");
        _torch.transform.SetParent(transform, false);

        _stickMat = MakePart(PrimitiveType.Cylinder, "TorchStick",
            new Vector3(0f, 0.15f, 0f), new Vector3(0.045f, 0.3f, 0.045f),
            new Color(0.32f, 0.2f, 0.11f), true, out _);
        _headMat = MakePart(PrimitiveType.Cylinder, "TorchHead",
            new Vector3(0f, 0.46f, 0f), new Vector3(0.075f, 0.06f, 0.075f),
            new Color(0.12f, 0.09f, 0.07f), true, out _);
        _flameMat = MakePart(PrimitiveType.Sphere, "TorchFlame",
            new Vector3(0f, 0.58f, 0f), new Vector3(0.11f, 0.17f, 0.11f),
            new Color(1f, 0.62f, 0.25f), false, out Transform flameT);
        if (_flameMat != null) _flameMat.EnableKeyword("_EMISSION");

        var lightGo = new GameObject("TorchLight");
        lightGo.transform.SetParent(_torch.transform, false);
        lightGo.transform.localPosition = new Vector3(0f, 0.66f, 0f);
        var l = lightGo.AddComponent<Light>();
        l.type = LightType.Point;
        l.intensity = 0f;

        var nature = lightGo.AddComponent<LocalLightNature>();
        nature.affectNature = true;
        nature.useLightColor = true;
        nature.natureStrength = natureStrength;
        nature.falloff = natureFalloff;
        nature.rangeOverride = 0f;

        _flame = lightGo.AddComponent<TorchLight>();
        _flame.SetFlame(flameT, _flameMat);

        Follow();
    }

    Material MakePart(PrimitiveType shape, string partName, Vector3 localPos, Vector3 scale,
        Color c, bool castShadows, out Transform part)
    {
        var go = GameObject.CreatePrimitive(shape);
        go.name = partName;
        var col = go.GetComponent<Collider>();
        if (col != null)
        {
            col.enabled = false;
            Destroy(col);
        }
        go.transform.SetParent(_torch.transform, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        part = go.transform;

        var r = go.GetComponent<Renderer>();
        if (r == null) return null;
        r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        var mat = new Material(r.sharedMaterial);
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, c);
        if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, c);
        r.sharedMaterial = mat;
        return mat;
    }

    void Follow()
    {
        if (_torch == null) return;
        bool left = _hand == Hand.Left;
        Transform bone = left ? leftHandBone : rightHandBone;
        float side = left ? -1f : 1f;

        Vector3 pos;
        if (bone != null)
        {
            var off = new Vector3(gripOffset.x * side, gripOffset.y, gripOffset.z);
            pos = bone.position + transform.rotation * off;
        }
        else
        {
            var off = new Vector3(fallbackOffset.x * side, fallbackOffset.y, fallbackOffset.z);
            pos = transform.TransformPoint(off);
        }

        Vector3 fwd = transform.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
        Quaternion rot = Quaternion.LookRotation(fwd.normalized, Vector3.up)
            * Quaternion.Euler(tiltForward, 0f, left ? tiltOutward : -tiltOutward);
        _torch.transform.SetPositionAndRotation(pos, rot);
    }

    void HideGear()
    {
        if (!hideHandGear || weaponVisual == null) return;
        if (_hand == Hand.Left)
        {
            var g = weaponVisual.combatShield;
            if (g != null && g.activeSelf)
            {
                g.SetActive(false);
                _hidShield = true;
            }
        }
        else if (_hand == Hand.Right)
        {
            var g = weaponVisual.combatSword;
            if (g != null && g.activeSelf)
            {
                g.SetActive(false);
                _hidSword = true;
            }
        }
    }

    void RestoreGear()
    {
        if (weaponVisual == null)
        {
            _hidShield = false;
            _hidSword = false;
            return;
        }
        if (_hidShield)
        {
            _hidShield = false;
            if (combat != null)
            {
                if (combat.IsShieldArmed) weaponVisual.SetShieldDrawn();
                else weaponVisual.SetShieldSheathed();
            }
            else if (weaponVisual.combatShield != null) weaponVisual.combatShield.SetActive(true);
        }
        if (_hidSword)
        {
            _hidSword = false;
            if (combat != null)
            {
                if (combat.IsArmed) weaponVisual.SetSwordDrawn();
                else weaponVisual.SetSwordSheathed();
            }
            else if (weaponVisual.combatSword != null) weaponVisual.combatSword.SetActive(true);
        }
    }

    void Drop()
    {
        RestoreGear();
        if (_torch != null) Destroy(_torch);
        _torch = null;
        _flame = null;
        if (_stickMat != null) Destroy(_stickMat);
        if (_headMat != null) Destroy(_headMat);
        if (_flameMat != null) Destroy(_flameMat);
        _stickMat = null;
        _headMat = null;
        _flameMat = null;
    }

    Transform FindBone(bool left)
    {
        var anim = GetComponentInChildren<Animator>();
        if (anim != null && anim.isHuman)
        {
            var b = anim.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (b != null) return b;
        }

        string[] keys = left ? LeftNames : RightNames;
        var all = GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            string n = all[i].name;
            for (int k = 0; k < keys.Length; k++)
                if (n.EndsWith(keys[k], System.StringComparison.OrdinalIgnoreCase))
                    return all[i];
        }
        return null;
    }
}
