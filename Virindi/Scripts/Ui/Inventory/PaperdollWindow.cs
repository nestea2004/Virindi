using AcClient.Core.World.Inventory;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The paperdoll: the equipment part of AC++'s Backpack page, a model box with the 24 equipment
/// places beside it where that page has them, each a 40 slot_equip. Drop an item on a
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

    /// <summary>
    /// The equipment places of AC++'s Backpack page (ACUI standards/windows/backpack.md), from the
    /// equipment area's top left. The left column on screen holds the right wrist and ring: the
    /// character faces the viewer. One weapon place takes any weapon, caster or held item.
    /// </summary>
    internal static readonly (string Name, EquipMask Mask, int X, int Y)[] Places =
    {
        ("Neck", EquipMask.NeckWear, 0, 0), ("Trinket", EquipMask.TrinketOne, 0, 45), ("R wrist", EquipMask.WristWearRight, 0, 90),
        ("R ring", EquipMask.FingerWearRight, 0, 136), ("Shield", EquipMask.Shield, 0, 205),
        ("Upper arms", EquipMask.UpperArmArmor, 50, 70), ("Lower arms", EquipMask.LowerArmArmor, 50, 115), ("Hands", EquipMask.HandWear, 50, 160),
        ("Head", EquipMask.HeadWear, 95, 26), ("Chest", EquipMask.ChestArmor, 95, 70), ("Waist", EquipMask.AbdomenArmor, 95, 115),
        ("Upper legs", EquipMask.UpperLegArmor, 140, 115), ("Lower legs", EquipMask.LowerLegArmor, 140, 160), ("Feet", EquipMask.FootWear, 140, 205),
        ("L wrist", EquipMask.WristWearLeft, 185, 90), ("L ring", EquipMask.FingerWearLeft, 185, 136),
        ("Weapon", EquipMask.MeleeWeapon | EquipMask.TwoHanded | EquipMask.MissileWeapon | EquipMask.Held, 185, 205),
        ("Cloak", EquipMask.Cloak, 230, 45), ("Shirt", EquipMask.ChestWear | EquipMask.AbdomenWear | EquipMask.UpperArmWear | EquipMask.LowerArmWear, 230, 90),
        ("Pants", EquipMask.UpperLegWear | EquipMask.LowerLegWear, 230, 136), ("Ammo", EquipMask.MissileAmmo, 228, 205),
        ("Blue", EquipMask.SigilOne, 148, 0), ("Yellow", EquipMask.SigilTwo, 188, 0), ("Red", EquipMask.SigilThree, 228, 0),
    };

    /// <summary>The model box (190 by 245) and the equipment area 16 to its right, as on the Backpack page.</summary>
    private const int ModelWidth = 190, ModelHeight = 245, AreaLeft = ModelWidth + 16, AreaWidth = 270;

    private readonly InventoryContext _context;
    private readonly List<ItemSlot> _slots = new();

    public PaperdollWindow(InventoryContext context) : base("Equipment")
    {
        _context = context;

        // Room for the model box's 2 px edge round it.
        var area = new Control { CustomMinimumSize = new Vector2(AreaLeft + AreaWidth + 4, ModelHeight + 4), MouseFilter = MouseFilterEnum.Ignore };
        Body.AddChild(area);
        area.AddChild(new Figure { Position = new Vector2(2, 2), Size = new Vector2(ModelWidth, ModelHeight) });
        foreach (var (name, mask, x, y) in Places)
        {
            var slot = MakeSlot(name, mask);
            slot.Position = new Vector2(AreaLeft + 2 + x, 2 + y);
            slot.Size = new Vector2(SlotSize, SlotSize);
            area.AddChild(slot);
        }
    }

    public void Refresh()
    {
        foreach (var slot in _slots) slot.SetItem(_context.Model.EquippedAt(slot.Target.Slot));
        int count = _context.Model.Equipped.Count;
        Status = count == 0 ? "" : $"{count} worn";
    }

    /// <summary>The slot with this caption ("Head", "L ring", "Weapon"), or null.</summary>
    public ItemSlot? SlotNamed(string caption) => _slots.FirstOrDefault(s => s.Caption == caption);

    private ItemSlot MakeSlot(string name, EquipMask mask)
    {
        var slot = new ItemSlot(_context, new DropTarget(Slot: mask), SlotSize, name);
        _slots.Add(slot);
        return slot;
    }

    /// <summary>A plain figure in the model box (the Backpack page's), drawn in the panel's edge colour, so the slots read as a body.</summary>
    private partial class Figure : Control
    {
        public Figure() => MouseFilter = MouseFilterEnum.Ignore;

        public override void _Draw()
        {
            var box = new Rect2(Vector2.Zero, Size);
            PackArt.DrawModelBox(this, box);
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
            PackArt.DrawModelGlow(this, box);
        }
    }
}
