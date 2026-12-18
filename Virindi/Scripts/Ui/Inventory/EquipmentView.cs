using AcClient.Core.World;
using AcClient.Core.World.Inventory;
using Godot;
using Virindi.World;

namespace Virindi.Ui.Inventory;

/// <summary>
/// Equipment slots around a live 3D view of your character, for the character sheet: armour
/// down the left, clothing and the trinket down the right, jewellery and weapons underneath.
/// Slots work like the paperdoll's (drop to wear, drag off or double-click to remove,
/// right-click to inspect). Drag across the model to turn it. Without models it shows a drawn figure.
/// </summary>
public partial class EquipmentView : VBoxContainer
{
    private const int SlotSize = 40;

    private readonly InventoryContext _context;
    private readonly List<ItemSlot> _slots = new();
    private readonly SubViewport _viewport;
    private readonly Node3D _turntable = new();
    private readonly Camera3D _camera = new() { Fov = 32 };
    private ObjectMarker? _marker;
    private string _shownLook = "";
    private bool _turning;

    public EquipmentView(InventoryContext context)
    {
        _context = context;
        AddThemeConstantOverride("separation", 8);

        var figureRow = new HBoxContainer();
        figureRow.AddThemeConstantOverride("separation", 8);
        AddChild(figureRow);
        figureRow.AddChild(Column(PaperdollWindow.Left));

        // The character, in its own little world.
        var frame = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(230, PaperdollWindow.Left.Length * (SlotSize + 3)) };
        frame.AddThemeStyleboxOverride("panel", Palette.Box(new Color(0.02f, 0.02f, 0.03f, 0.9f), new Color(0.32f, 0.26f, 0.17f), border: 1, radius: 3, margin: 0));
        var container = new DollContainer(_context) { Stretch = true, MouseFilter = MouseFilterEnum.Stop, TooltipText = "Drag to turn. Drop a mana stone here to charge your items, or gear to wear it." };
        container.GuiInput += OnModelInput;
        frame.AddChild(container);
        _viewport = new SubViewport { OwnWorld3D = true, TransparentBg = true, Msaa3D = Viewport.Msaa.Msaa4X };
        container.AddChild(_viewport);
        _viewport.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0, 0, 0, 0),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.85f, 0.8f, 0.75f), AmbientLightEnergy = 0.55f,
            },
        });
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-35, 25, 0), LightEnergy = 1.1f });
        _viewport.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-10, 200, 0), LightEnergy = 0.35f, LightColor = new Color(0.6f, 0.7f, 1f) });
        _viewport.AddChild(_turntable);
        _viewport.AddChild(_camera);
        figureRow.AddChild(frame);

        figureRow.AddChild(Column(PaperdollWindow.Right));
        AddChild(Row(PaperdollWindow.Jewelry));
        AddChild(Row(PaperdollWindow.Weapons));
    }

    /// <summary>Your character as the server describes it (setup, motion table, look); null shows nothing.</summary>
    public Func<WorldObject?>? Character { get; set; }

    /// <summary>The models to draw it with.</summary>
    public ModelCache? Models { get; set; }

    public void Refresh()
    {
        foreach (var slot in _slots) slot.SetItem(_context.Model.EquippedAt(slot.Target.Slot));
        RefreshModel();
    }

    /// <summary>Rebuilds the 3D character when its look changed (new armour, new palette).</summary>
    private void RefreshModel()
    {
        if (Models is null || Character?.Invoke() is not { SetupId: not 0 } me) return;
        var held = _context.Model.Equipped.Select(e => e.Item).Where(i => i.ParentLocation != 0).Distinct().ToList();
        string look = $"{me.SetupId}:{me.MotionTableId}:{me.Appearance?.GetHashCode()}:{_context.Model.Equipped.Count}:"
            + string.Join(",", held.Select(i => $"{i.Guid:X}@{i.ParentLocation}/{i.PlacementId}"));
        if (look == _shownLook && _marker is not null) return;
        _shownLook = look;
        _marker?.QueueFree();
        // A copy without a position, so it stands at the origin of this little world.
        var copy = new WorldObject(me.Guid) { Name = me.Name, SetupId = me.SetupId, MotionTableId = me.MotionTableId, Appearance = me.Appearance, Scale = me.Scale, Type = me.Type };
        _marker = new ObjectMarker(copy, false, Models);
        _turntable.AddChild(_marker);
        // What is in its hands (a bow, a sword, a shield), as drawn in the world.
        foreach (var item in held)
        {
            var hand = new WorldObject(item.Guid) { Name = item.Name, SetupId = item.SetupId, Appearance = item.Appearance, Scale = item.Scale, PlacementId = item.PlacementId, ParentLocation = item.ParentLocation, WielderId = me.Guid };
            var itemMarker = new ObjectMarker(hand, false, Models);
            if (!_marker.Hold(itemMarker, item.ParentLocation)) itemMarker.QueueFree();
        }
        // No floating name over the model: the sheet's title already says who it is.
        foreach (var label in _marker.FindChildren("*", nameof(Label3D), recursive: true, owned: false)) ((Label3D)label).Visible = false;
        float height = Math.Max(_marker.PickHeight, 1.2f);
        var centre = new Vector3(0, height * 0.5f, 0);
        _camera.LookAtFromPosition(centre + new Vector3(0, height * 0.05f, height * 2.6f), centre, Vector3.Up);
        // Facing the viewer.
        _turntable.Rotation = new Vector3(0, Mathf.Pi, 0);
    }

    private void OnModelInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left } b) _turning = b.Pressed;
        else if (e is InputEventMouseMotion m && _turning) _turntable.RotateY(m.Relative.X * 0.01f);
    }

    private VBoxContainer Column((string Name, EquipMask Mask)[] slots)
    {
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 3);
        foreach (var (name, mask) in slots) column.AddChild(MakeSlot(name, mask));
        return column;
    }

    private HBoxContainer Row((string Name, EquipMask Mask)[] slots)
    {
        var row = new HBoxContainer { Alignment = AlignmentMode.Center };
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

    /// <summary>The 3D character: drop a mana stone or kit on it to use it on yourself, or gear to wear it.</summary>
    private sealed partial class DollContainer(InventoryContext context) : SubViewportContainer
    {
        public override bool _CanDropData(Vector2 atPosition, Variant data) =>
            InventoryContext.ReadDrag(data) is { } drag && context.CanDropOnCharacter(drag.Guid);

        public override void _DropData(Vector2 atPosition, Variant data)
        {
            if (InventoryContext.ReadDrag(data) is { } drag) context.DropOnCharacter(drag.Guid);
        }
    }
}
