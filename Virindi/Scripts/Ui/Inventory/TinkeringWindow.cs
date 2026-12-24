using System;
using System.Globalization;
using AcClient.Core.World;
using AcClient.Core.World.Appraisal;
using AcClient.Core.World.Interaction;
using Godot;

namespace Virindi.Ui.Inventory;

/// <summary>
/// The crafting question, in the salvage window's look. When the player uses one item on another
/// and the server asks first (tinkering, imbuing, cooking...), this shows the tool and the item it
/// goes on side by side, the server's chance of success in large type, coloured by how likely it
/// is, and the item's workmanship and times tinkered. Apply answers yes; Cancel, Close or Escape
/// answer no (the world screen sends Escape here). Only one question shows at a time: a new one takes its place.
/// </summary>
public partial class TinkeringWindow : FramelessWindow
{
    private const int Width = 360, Height = 320, Head = 36, Side = 18;
    private const int SlotTop = 52, ColumnWidth = 140;

    private readonly InventoryContext _context;
    private readonly ItemSlot _tool, _target;
    private readonly Label _title, _toolName, _toolInfo, _targetName, _targetInfo, _chance, _text;
    private double _refresh;

    /// <summary>Sends the player's answer to the question.</summary>
    public Action<ServerQuestion, bool>? Answer { get; set; }

    /// <summary>The question on show, or null.</summary>
    public ServerQuestion? Question { get; private set; }

    public TinkeringWindow(InventoryContext context)
    {
        _context = context;
        Name = "Tinkering";
        Visible = false;
        Layout(new Vector2(Width, Height), new Vector2(Width - 37, 11));
        _title = Text("Tinkering", PackArt.Bold, 16, PackArt.Name, new Rect2(Side, 11, Width - 70, 21));

        float left = Side, right = Width - Side - ColumnWidth;
        _tool = new ShowSlot(context) { Position = new Vector2(left + (ColumnWidth - PackArt.Slot) / 2f, SlotTop) };
        _target = new ShowSlot(context) { Position = new Vector2(right + (ColumnWidth - PackArt.Slot) / 2f, SlotTop) };
        AddChild(_tool);
        AddChild(_target);
        var arrow = Text("→", PackArt.Bold, 22, PackArt.Dim, new Rect2(left + ColumnWidth, SlotTop, right - left - ColumnWidth, PackArt.Slot));
        arrow.HorizontalAlignment = HorizontalAlignment.Center;

        _toolName = Centred(left, SlotTop + PackArt.Slot + 6, PackArt.Name, 14, 38);
        _toolInfo = Centred(left, SlotTop + PackArt.Slot + 42, PackArt.Dim, 13, 44);
        _targetName = Centred(right, SlotTop + PackArt.Slot + 6, PackArt.Name, 14, 38);
        _targetInfo = Centred(right, SlotTop + PackArt.Slot + 42, PackArt.Dim, 13, 44);

        _chance = Text("", PackArt.Bold, 30, PackArt.Ink, new Rect2(Side, 192, Width - 2 * Side, 34));
        _chance.HorizontalAlignment = HorizontalAlignment.Center;
        _text = Text("", PackArt.Regular, 13, PackArt.Dim, new Rect2(Side, 228, Width - 2 * Side, 36));
        _text.HorizontalAlignment = HorizontalAlignment.Center;
        _text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _text.VerticalAlignment = VerticalAlignment.Top;
        _text.ClipText = true;

        var apply = PackArt.RedButton("Apply", new Vector2(150, 32));
        apply.Position = new Vector2(Side, Height - 50);
        apply.TooltipText = "Go ahead (the server rolls the chance shown)";
        apply.Pressed += () => Reply(true);
        AddChild(apply);
        var cancel = PackArt.RedButton("Cancel", new Vector2(150, 32));
        cancel.Position = new Vector2(Width - Side - 150, Height - 50);
        cancel.TooltipText = "Don't do it";
        cancel.Pressed += () => Reply(false);
        AddChild(cancel);
    }

    public override void _Draw()
    {
        PackArt.DrawFramedBack(this, Size, Head);
        PackArt.DrawRule(this, Side, 186, Width - 2 * Side);
    }

    protected override void DrawOver(CanvasItem canvas) => PackArt.DrawFrame(canvas, Size);

    /// <summary>Shows a craft question (it replaces any on show) and asks for the two items' appraisals.</summary>
    public void Show(ServerQuestion q)
    {
        Question = q;
        foreach (uint guid in new[] { q.Tool, q.Target })
            if (guid != 0 && _context.Appraisal?.Invoke(guid) is null) _context.RequestAppraisal?.Invoke(guid);
        Refresh();
        Visible = true;
        MoveToFront();
    }

    /// <summary>Closes without answering (the question was answered elsewhere or withdrawn).</summary>
    public void Withdraw(ServerQuestion q)
    {
        if (Question != q) return;
        Question = null;
        Visible = false;
    }

    protected override void OnClosePressed() => Reply(false);

    /// <summary>Answers no and closes (Escape).</summary>
    public void Cancel() => Reply(false);

    private void Reply(bool yes)
    {
        var q = Question;
        Question = null;
        Visible = false;
        if (q is not null) Answer?.Invoke(q, yes);
    }

    public override void _Process(double delta)
    {
        // Appraisals come in a moment after the question: keep the details current while open.
        if (!Visible || (_refresh -= delta) > 0) return;
        _refresh = 0.5;
        Refresh();
    }

    private void Refresh()
    {
        if (Question is not { } q) return;
        var tool = q.Tool != 0 ? _context.Model.Get(q.Tool) : null;
        var target = q.Target != 0 ? _context.Model.Get(q.Target) : null;
        bool tinkering = tool is not null && (tool.Type & ItemType.TinkeringMaterial) != 0;
        _title.Text = tinkering ? "Tinkering" : "Crafting";
        _tool.SetItem(tool);
        _target.SetItem(target);
        _toolName.Text = tool?.Name ?? "";
        _targetName.Text = target?.Name ?? "";
        _toolInfo.Text = tool is null ? "" : Details(_context.Appraisal?.Invoke(tool.Guid), tool, salvage: tinkering);
        _targetInfo.Text = target is null ? "" : Details(_context.Appraisal?.Invoke(target.Guid), target, salvage: false);

        if (q.Chance is { } p)
        {
            _chance.Text = p.ToString(p % 1 == 0 ? "0" : "0.##", CultureInfo.InvariantCulture) + "% chance";
            _chance.AddThemeColorOverride("font_color", ChanceColour(p));
        }
        else
        {
            _chance.Text = "";
        }
        // Anything the server adds to its chance line (an imbue's warning, say).
        _text.Text = System.Text.RegularExpressions.Regex.Replace(q.Text, @"^\s*You determine that you have a [\d.]+ percent chance to succeed\.?\s*", "");
    }

    /// <summary>Red under a third, amber under two thirds, green from there up (and bright at a sure thing).</summary>
    public static Color ChanceColour(double percent) => percent switch
    {
        >= 100 => new Color(0.45f, 1f, 0.45f),
        >= 67 => PackArt.Number,
        >= 34 => new Color(0.95f, 0.75f, 0.3f),
        _ => new Color(0.95f, 0.35f, 0.3f),
    };

    /// <summary>
    /// Workmanship, and for an item the times tinkered. A salvage bag's workmanship is the average of
    /// what went into it, as its description gives it; its appraisal may hold the total instead.
    /// </summary>
    public static string Details(ItemAppraisal? a, WorldObject item, bool salvage)
    {
        var parts = new System.Collections.Generic.List<string>();
        double? work = salvage && item.Details.Workmanship is > 0 ? item.Details.Workmanship
            : a?.Int(Prop.Int.ItemWorkmanship) is int w and > 0 ? w : item.Details.Workmanship;
        if (salvage && work is > 10 && a?.Int(Prop.Int.NumItemsInMaterial) is int n and > 1) work /= n;
        if (work is > 0) parts.Add("Workmanship " + work.Value.ToString(salvage ? "0.00" : "0.##", CultureInfo.InvariantCulture));
        if (!salvage && a is not null)
        {
            int tinks = a.Int(Prop.Int.NumTimesTinkered) ?? 0;
            parts.Add(tinks == 0 ? "Not tinkered" : $"Tinkered {tinks} time{(tinks == 1 ? "" : "s")}");
        }
        else if (a is null && !salvage) parts.Add("Appraising…");
        return string.Join("\n", parts);
    }

    private Label Centred(float x, float y, Color colour, int size, float height)
    {
        var label = Text("", size >= 14 ? PackArt.Bold : PackArt.Regular, size, colour, new Rect2(x, y, ColumnWidth, height));
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Top;
        label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        label.ClipText = true;
        return label;
    }

    private Label Text(string text, Font font, int size, Color colour, Rect2 at)
    {
        var label = PackArt.Text(text, font, size, colour, shadow: 1);
        label.Position = at.Position;
        label.Size = at.Size;
        AddChild(label);
        return label;
    }

    /// <summary>An item shown with its tooltip, which can't be dragged or dropped on.</summary>
    private sealed partial class ShowSlot(InventoryContext context) : ItemSlot(context, default, PackArt.Slot)
    {
        public override Variant _GetDragData(Vector2 atPosition) => default;
        public override bool _CanDropData(Vector2 atPosition, Variant data) => false;
        public override void _GuiInput(InputEvent e) { } // no clicks: a double click would use the item
    }
}
