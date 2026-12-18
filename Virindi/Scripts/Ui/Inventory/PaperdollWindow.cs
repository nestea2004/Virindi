using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The paperdoll: one slot per equipment location around a drawn figure. Drop an item on a
/// slot to wear or wield it there; drag it back to a pack (or double-click) to take it off.
/// Armour that covers several locations shows in each of them.
/// </summary>
public partial class PaperdollWindow : InventoryPanel
{
    private const int SlotSize = 40;

    internal static readonly (string Name, EquipMask Mask)[] Left =
    {
        ("Head", EquipMask.HeadWear), ("Neck", EquipMask.NeckWear), ("Chest", EquipMask.ChestArmor),
        ("Waist", EquipMask.AbdomenArmor), ("Upper arms", EquipMask.UpperArmArmor),
        ("Lower arms", EquipMask.LowerArmArmor), ("Hands", EquipMask.HandWear),
    };

    internal static readonly (string Name, EquipMask Mask)[] Right =
    {
        ("Cloak", EquipMask.Cloak), ("Shirt", EquipMask.ChestWear | EquipMask.AbdomenWear | EquipMask.UpperArmWear | EquipMask.LowerArmWear),
        ("Pants", EquipMask.UpperLegWear | EquipMask.LowerLegWear), ("Upper legs", EquipMask.UpperLegArmor),
        ("Lower legs", EquipMask.LowerLegArmor), ("Feet", EquipMask.FootWear), ("Trinket", EquipMask.TrinketOne),
    };

    internal static readonly (string Name, EquipMask Mask)[] Jewelry =
    {
        ("L wrist", EquipMask.WristWearLeft), ("R wrist", EquipMask.WristWearRight),
        ("L ring", EquipMask.FingerWearLeft), ("R ring", EquipMask.FingerWearRight),
        ("Blue", EquipMask.SigilOne), ("Yellow", EquipMask.SigilTwo), ("Red", EquipMask.SigilThree),
    };

    internal static readonly (string Name, EquipMask Mask)[] Weapons =
    {
        ("Weapon", EquipMask.MeleeWeapon | EquipMask.TwoHanded), ("Missile", EquipMask.MissileWeapon),
        ("Held", EquipMask.Held), ("Shield", EquipMask.Shield), ("Ammo", EquipMask.MissileAmmo),
    };

    private readonly InventoryContext _context;
    private readonly List<ItemSlot> _slots = new();

    public PaperdollWindow(InventoryContext context) : base("Equipment")
    {
        _context = context;

        var figureRow = new HBoxContainer();
        figureRow.AddThemeConstantOverride("separation", 10);
        Body.AddChild(figureRow);
        figureRow.AddChild(Column(Left));
        figureRow.AddChild(new Figure { CustomMinimumSize = new Vector2(150, Left.Length * (SlotSize + 3)) });
        figureRow.AddChild(Column(Right));

        Body.AddChild(Row(Jewelry));
        Body.AddChild(Row(Weapons));
    }

    public void Refresh()
    {
        foreach (var slot in _slots) slot.SetItem(_context.Model.EquippedAt(slot.Target.Slot));
        int count = _context.Model.Equipped.Count;
        Status = count == 0 ? "" : $"{count} worn";
    }

    /// <summary>The slot with this caption ("Head", "L ring", "Weapon"), or null.</summary>
    public ItemSlot? SlotNamed(string caption) => _slots.FirstOrDefault(s => s.Caption == caption);

    private VBoxContainer Column((string Name, EquipMask Mask)[] slots)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 3);
        foreach (var (name, mask) in slots) column.AddChild(MakeSlot(name, mask));
        return column;
    }

    private HBoxContainer Row((string Name, EquipMask Mask)[] slots)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 3);
        foreach (var (name, mask) in slots) row.AddChild(MakeSlot(name, mask));
        return row;
    }

    private ItemSlot MakeSlot(string name, EquipMask mask)
    {
        var slot = new ItemSlot(_context, new DropTarget(Slot: mask), SlotSize, name);
        _slots.Add(slot);
        return slot;
    }

    /// <summary>A plain figure drawn in the panel's edge colour, so the slots read as a body.</summary>
    private partial class Figure : Control
    {
        public Figure() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Draw()
        {
            var c = Palette.PanelEdge with { A = 0.55f };
            var fill = Palette.PanelEdge with { A = 0.12f };
            float cx = Size.X / 2, h = Size.Y;
            DrawCircle(new Vector2(cx, h * 0.09f), h * 0.055f, fill);
            DrawArc(new Vector2(cx, h * 0.09f), h * 0.055f, 0, Mathf.Tau, 32, c, 2);
            var torso = new[]
            {
                new Vector2(cx - h * 0.11f, h * 0.18f), new Vector2(cx + h * 0.11f, h * 0.18f),
                new Vector2(cx + h * 0.08f, h * 0.50f), new Vector2(cx - h * 0.08f, h * 0.50f),
            };
            DrawColoredPolygon(torso, fill);
            DrawPolyline([.. torso, torso[0]], c, 2);
            // Arms and legs.
            DrawLine(new Vector2(cx - h * 0.11f, h * 0.19f), new Vector2(cx - h * 0.17f, h * 0.48f), c, 5);
            DrawLine(new Vector2(cx + h * 0.11f, h * 0.19f), new Vector2(cx + h * 0.17f, h * 0.48f), c, 5);
            DrawLine(new Vector2(cx - h * 0.05f, h * 0.50f), new Vector2(cx - h * 0.07f, h * 0.92f), c, 6);
            DrawLine(new Vector2(cx + h * 0.05f, h * 0.50f), new Vector2(cx + h * 0.07f, h * 0.92f), c, 6);
        }
    }
}
