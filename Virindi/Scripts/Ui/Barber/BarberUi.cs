using System;
using System.Collections.Generic;
using System.Linq;
using AcClient.Core.Dat;
using AcClient.Core.Dat.CharGen;
using AcClient.Core.Dat.Models;
using AcClient.Core.Dat.Textures;
using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using Godot;
using Virindi.Ui.Options;
using Virindi.World;

namespace Virindi.Ui.Barber;

/// <summary>
/// The barber: opens when the server says a barber is ready for you, and sends the look you
/// choose. The server answers by showing everyone the new look, or not at all.
/// </summary>
public partial class BarberUi : Node
{
    private const double AnswerWait = 6;

    private readonly Dictionary<uint, PaletteSet?> _sets = new();
    private readonly Dictionary<uint, IReadOnlySet<uint>?> _heads = new();
    private CharGenData? _data;
    private double _waiting;
    private bool _nextLogin; // the new crown, flames or none show only after logging in again

    public BarberWindow Window { get; }

    /// <summary>Sends one action (built with the next action number).</summary>
    public Action<Func<uint, GameMessage>>? Send { get; set; }
    /// <summary>Your character as the server describes it.</summary>
    public Func<WorldObject?>? Me { get; set; }
    /// <summary>Your heritage and gender, 0 when not known.</summary>
    public Func<(int Heritage, int Gender)>? Kind { get; set; }
    /// <summary>Puts a line in the chat.</summary>
    public Action<string>? Say { get; set; }
    public DatDatabase? Portal { get; set; }

    public BarberUi(ModelCache? models, Effects.EffectResources? effects = null)
    {
        Name = "Barber";
        Window = new BarberWindow(models, effects) { Visible = false };
        Window.Accepted += Accept;
        Window.Closed += () => _waiting = 0;
    }

    public override void _Ready()
    {
        var layer = new CanvasLayer { Layer = 3 };
        AddChild(layer);
        var root = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Theme = MenuKit.Theme };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(root);
        root.AddChild(Window);
        var view = GetViewport().GetVisibleRect().Size;
        Window.Position = ((view - Window.Size) / 2 - new Vector2(0, 40)).Max(Vector2.Zero).Floor();
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Window.Visible || !Keybinds.Matches(e, GameAction.Menu)) return;
        Window.Close();
        GetViewport().SetInputAsHandled();
    }

    public override void _Process(double delta)
    {
        if (_waiting <= 0 || (_waiting -= delta) > 0) return;
        _waiting = 0;
        Window.Refused();
    }

    /// <summary>The barber is ready: this is how you look now.</summary>
    public void Start(BarberLook look)
    {
        try { _data ??= Portal is { } p ? CharGenData.Load(p) : null; }
        catch (Exception ex) { GD.PushWarning($"The character creation table could not be read ({ex.Message})."); }
        var (heritage, gender) = Kind?.Invoke() ?? (0, 0);
        if (_data is null || Me?.Invoke() is not { } me || BarberDraft.Find(_data, heritage, gender, look) is not { } found)
        {
            Say?.Invoke("The barber can't work with this character's looks.");
            return;
        }
        _waiting = 0;
        var draft = new BarberDraft(found.Heritage.Id, found.Sex, look, SetFor, TexturesOf);
        Window.Open(draft, me);
    }

    private void Accept(BarberDraft draft)
    {
        var look = draft.Build();
        _nextLogin = Me?.Invoke() is { SetupId: var setup } && setup != look.Setup;
        _waiting = AnswerWait;
        Send?.Invoke(seq => BarberMessages.Finish(seq, look));
    }

    /// <summary>Your character's look arrived from the server: after accepting, that is the barber's yes.</summary>
    public void LookArrived()
    {
        if (_waiting <= 0) return;
        _waiting = 0;
        Window.Close();
        Say?.Invoke(_nextLogin ? "The barber is done. The rest of your new look shows the next time you log in." : "The barber is done.");
    }

    private PaletteSet? SetFor(uint id)
    {
        if (_sets.TryGetValue(id, out var set)) return set;
        try { set = PaletteSet.Load(Portal!, id); }
        catch (Exception ex) { GD.PushWarning($"Palette set 0x{id:X8} could not be read ({ex.Message})."); }
        return _sets[id] = set;
    }

    /// <summary>The textures on a head model, to tell which of a face's textures fits it.</summary>
    private IReadOnlySet<uint>? TexturesOf(uint head)
    {
        if (_heads.TryGetValue(head, out var on)) return on;
        try
        {
            if (Portal!.Read(head) is { } data)
                on = GfxObj.Parse(data).Surfaces.Select(s => Portal.Read(s) is { } d ? SurfaceInfo.Parse(s, d).TextureId : 0).ToHashSet();
        }
        catch (Exception ex) { GD.PushWarning($"Head 0x{head:X8} could not be read ({ex.Message})."); }
        return _heads[head] = on;
    }

    /// <summary>The usual wiring: the barber's event from the client, your choice back to it.</summary>
    public static BarberUi ForClient(GameClient client, Main main)
    {
        var ui = new BarberUi(main.Models, main is { Dats: { } dats, Models: { } models } ? Effects.EffectResources.For(dats, models) : null)
        {
            Portal = main.Dats?.Portal,
            Send = make => { try { client.SendAction(make); } catch (InvalidOperationException) { /* not connected */ } },
            Me = () => client.PlayerGuid is { } me && client.Objects.TryGetValue(me, out var o) ? o : null,
            Kind = () => (client.Character.Heritage, client.Character.Gender),
        };
        client.UnhandledMessage += m =>
        {
            if (m.Opcode != Opcode.GameEvent) return;
            try
            {
                var r = m.Reader();
                if ((uint)GameEventHeader.Read(ref r).Type != BarberMessages.StartEvent) return;
                var look = BarberLook.Read(ref r);
                Callable.From(() => { if (IsInstanceValid(ui)) ui.Start(look); }).CallDeferred();
            }
            catch (System.IO.EndOfStreamException) { }
        };
        client.ObjectAppearanceChanged += (guid, _) =>
        {
            if (guid == client.PlayerGuid) Callable.From(() => { if (IsInstanceValid(ui)) ui.LookArrived(); }).CallDeferred();
        };
        return ui;
    }
}
