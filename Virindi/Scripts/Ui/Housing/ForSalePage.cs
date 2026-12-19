using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.World.Housing;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.Housing;

/// <summary>
/// The houses for sale, as the server lists them: villas, cottages and mansions each on a tab,
/// with where they are, the nearest town and how far away they are; found by town, shown on the map.
/// </summary>
public partial class ForSalePage : VBoxContainer
{
    private static readonly (HouseType Type, string Tab)[] Types =
        [(HouseType.Villa, "Villas"), (HouseType.Cottage, "Cottages"), (HouseType.Mansion, "Mansions")];
    /// <summary>Rows shown at once; the town field narrows a longer list.</summary>
    private const int MostRows = 150;

    private readonly HousingUi _ui;
    private readonly Control _window;
    private readonly AcppTabRow _tabs;
    private readonly LineEdit _town;
    private readonly Label _summary;
    private readonly MenuTable _table;
    private readonly HashSet<HouseType> _asked = new();

    private HouseType Type => Types[_tabs.Selected].Type;

    public ForSalePage(HousingUi ui, Control window)
    {
        _ui = ui;
        _window = window;
        AddThemeConstantOverride("separation", 8);
        _tabs = new AcppTabRow { CustomMinimumSize = new Vector2(0, 35) };
        foreach (var (_, tab) in Types) _tabs.Add(tab);
        _tabs.Clicked += i => { _tabs.Selected = i; Open(); };
        AddChild(_tabs);

        var find = new HBoxContainer();
        find.AddThemeConstantOverride("separation", 8);
        _town = MenuKit.Field("Find by town", 0, 32);
        _town.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _town.TextChanged += _ => Fill();
        find.AddChild(_town);
        var refresh = MenuKit.Button("Refresh", Ask);
        refresh.TooltipText = "Ask the server for the list again";
        find.AddChild(refresh);
        AddChild(find);

        _summary = HousingUi.Line("", MenuKit.Muted, size: 14);
        AddChild(_summary);
        _table = new MenuTable(("Location", 130), ("Nearest town", 210), ("From you", 80), ("", 88)) { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(_table);
    }

    /// <summary>Shows the chosen type, asking the server the first time.</summary>
    public void Open()
    {
        if (!_asked.Contains(Type)) Ask(); else Fill();
    }

    /// <summary>A list arrived.</summary>
    public void Listed(HouseType type)
    {
        if (Visible && type == Type) Fill();
    }

    private void Ask()
    {
        var type = Type;
        _asked.Add(type);
        _ui.Send?.Invoke(q => HouseMessages.ListForSale(q, type));
        Fill();
    }

    /// <summary>Points the house out on the map, moving this window left so neither covers the other.</summary>
    private void ShowOnMap(HousePlace p, HouseType type)
    {
        var r = _window.GetGlobalRect();
        if (_ui.ShowOnMap?.Invoke(p.Global.X, p.Global.Y, $"{HouseText.TypeName(type)}, {p.Coordinates}", r) is not { } mapLeft) return;
        _window.GlobalPosition = new Vector2(Math.Max(0, Math.Min(r.Position.X, mapLeft - r.Size.X - 8)), r.Position.Y);
    }

    private void Fill()
    {
        _table.Clear();
        string name = HouseText.TypeName(Type).ToLowerInvariant();
        if (!_ui.State.ForSale.TryGetValue(Type, out var list))
        {
            _summary.Text = $"Asking the server which {name}s are for sale…";
            return;
        }
        var from = _ui.Where?.Invoke();
        var places = HousePlace.Find(list, _town.Text, from, _ui.IndoorCell);
        _summary.Text = HouseText.ForSale(list, places.Count, MostRows, _town.Text, from is not null);
        foreach (var p in places.Take(MostRows))
        {
            var map = MenuKit.Button("Map", () => ShowOnMap(p, list.Type), min: 64, low: true);
            map.CustomMinimumSize = new Vector2(64, 24);
            map.TooltipText = "Show this place on the map";
            _table.Add(p, (p.Coordinates.ToString(), MenuKit.Ink), (p.NearTown, MenuKit.Ink),
                (from is { } me ? p.WayFrom(me) : "–", MenuKit.Muted), (map, null));
        }
        _table.Scroll.ScrollVertical = 0;
    }
}
