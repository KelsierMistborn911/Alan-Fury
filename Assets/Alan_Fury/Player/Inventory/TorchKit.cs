using UnityEngine;

/// <summary>
/// Рантайм-предмет «Факел». Ассета нет — инстанс живёт сессию, кладётся в Inventory.
/// Надевается в левую или правую руку вместо щита/меча. Свет — TorchHand + TorchLight.
/// </summary>
public static class TorchKit
{
    public const string ItemName = "Факел";

    public static ItemData Item { get; private set; }
    public static WeaponData Weapon { get; private set; }

    static bool _ready;

    public static void Ensure()
    {
        if (_ready && Item != null && Weapon != null) return;

        var w = ScriptableObject.CreateInstance<WeaponData>();
        w.name = ItemName;
        w.type = WeaponData.WeaponType.Torch;
        w.weaponName = ItemName;
        w.damage = 6f;
        w.staggerForce = 3f;
        w.penetration = 0.6f;
        w.attackRange = 1.6f;
        w.attackRadius = 0.8f;
        w.attackHeight = 1.5f;
        w.hitboxOffset = Vector3.forward;
        w.isRanged = false;
        w.useCharge = false;
        w.minChargePercent = 0.3f;
        w.windupDuration = 0.16f;
        w.attackDuration = 0.2f;
        w.cooldownDuration = 0.35f;
        w.staminaCost = 10f;
        w.maxDurability = 0f;
        w.multFar = 0f;
        w.multSpecial = 0f;
        Weapon = w;

        var item = ScriptableObject.CreateInstance<ItemData>();
        item.name = ItemName;
        item.itemName = ItemName;
        item.type = ItemData.ItemType.Equipment;
        item.maxStack = 1;
        item.weapon = w;
        item.iconResource = "torch";
        item.width = 1;
        item.height = 3;
        ItemIcons.Resolve(item);
        Item = item;

        _ready = true;
    }

    public static void Grant(Inventory inventory)
    {
        if (inventory == null) return;
        Ensure();
        if (inventory.CountOf(Item) > 0) return;
        if (inventory.EquippedRight == Item || inventory.EquippedLeft == Item) return;
        inventory.Add(Item, 1);
    }

    public static bool IsTorch(WeaponData weapon)
    {
        return weapon != null && weapon.type == WeaponData.WeaponType.Torch;
    }
}
