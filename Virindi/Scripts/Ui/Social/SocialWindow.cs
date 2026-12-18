using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Social;
using Godot;

namespace Virindi.Ui.Social;

/// <summary>
/// The social window (O), WoW-style: one window with tabs Friends, Fellowship, Allegiance and
/// Ignored. Friends: online first, click to tell, add by name, remove. Fellowship: create (name,
/// share XP), invite by name or the current target, kick, give leadership, open/closed, leave,
/// disband. Allegiance: monarch, patron, you and your vassals with swear to the target, break and
/// release. Ignored: the squelch list, add and remove. Server events arrive on the network thread;
/// the pages rebuild on the main thread. Movable by its title grip.
/// </summary>
public partial class SocialWindow : PanelContainer
{
    public enum Page { Friends, Fellowship, Allegiance, Ignored }

    private static readonly Color Online = new(0.35f, 0.9f, 0.35f);
    private static readonly Color Offline = new(0.35f, 0.35f, 0.35f);
    private static readonly Color Leader = new(1f, 0.82f, 0.30f);

    private readonly GameClient? _client;
    private readonly TabContainer _tabs;
    private readonly VBoxContainer _friendRows, _fellowBody, _allegianceBody, _ignoredRows;
    private readonly Label _friendsEmpty, _ignoredEmpty, _status;
    private readonly LineEdit _addFriend, _addIgnored;
    private bool _allegianceRequested;

    /// <summary>A name was clicked: start a tell.</summary>
    public event Action<string>? TellRequested;

    /// <summary>The current target, for "Invite target" and "Swear to target".</summary>
    public Func<WorldObject?>? Target { get; set; }

    public SocialWindow(GameClient? client)
    {
        _client = client;
        Name = "Social";
        Visible = false;
        CustomMinimumSize = new Vector2(420, 460);
        AddThemeStyleboxOverride("panel", AcuiArt.Window());

        var stack = new VBoxContainer();
        stack.AddThemeConstantOverride("separation", 6);
        AddChild(stack);

        // ACUI title bar: drag it to move the window.
        var title = Palette.TitleRow("Social", out _);
        title.GuiInput += e =>
        {
            if (e is InputEventMouseMotion { ButtonMask: MouseButtonMask.Left } m) Position += m.Relative;
        };
        var close = AcuiArt.CloseButton("Close (O)");
        close.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        close.Pressed += () => Visible = false;
        title.AddChild(close);
        stack.AddChild(title);

        _tabs = new TabContainer { SizeFlagsVertical = SizeFlags.ExpandFill, TabFocusMode = FocusModeEnum.None, ClipTabs = false };
        _tabs.AddThemeFontSizeOverride("font_size", 14);
        stack.AddChild(_tabs);

        // Friends.
        var friends = Tab("Friends");
        _friendRows = List(friends);
        _friendsEmpty = Screen.Caption("No friends yet. Add one below.");
        friends.AddChild(_friendsEmpty);
        _addFriend = AddRow(friends, "Character name", "Add friend", name => Send(s => ChatMessages.AddFriend(s, name)));

        // Fellowship.
        var fellowship = Tab("Fellowship");
        var fellowScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        fellowship.AddChild(fellowScroll);
        _fellowBody = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _fellowBody.AddThemeConstantOverride("separation", 4);
        fellowScroll.AddChild(_fellowBody);

        // Allegiance.
        var allegiance = Tab("Allegiance");
        var allegianceScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        allegiance.AddChild(allegianceScroll);
        _allegianceBody = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _allegianceBody.AddThemeConstantOverride("separation", 4);
        allegianceScroll.AddChild(_allegianceBody);

        // Ignored (squelched).
        var ignored = Tab("Ignored");
        _ignoredRows = List(ignored);
        _ignoredEmpty = Screen.Caption("Nobody is squelched.");
        ignored.AddChild(_ignoredEmpty);
        _addIgnored = AddRow(ignored, "Character name", "Squelch", name => Send(s => ChatMessages.Squelch(s, true, 0, name)));

        _status = Screen.Caption("");
        _status.AddThemeColorOverride("font_color", Palette.TextDim);
        stack.AddChild(_status);

        _tabs.TabChanged += _ => OnPageShown();
        VisibilityChanged += OnPageShown;
    }

    public override void _Ready()
    {
        if (_client is null) { ShowAll(); return; }
        var social = _client.Social;
        social.FriendsChanged += OnFriends;
        social.FellowshipChanged += OnFellowship;
        social.AllegianceChanged += OnAllegiance;
        social.SquelchesChanged += OnSquelches;
        ShowAll();
    }

    public override void _ExitTree()
    {
        if (_client is null) return;
        var social = _client.Social;
        social.FriendsChanged -= OnFriends;
        social.FellowshipChanged -= OnFellowship;
        social.AllegianceChanged -= OnAllegiance;
        social.SquelchesChanged -= OnSquelches;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (!Keybinds.Matches(e, GameAction.OpenFriends) || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
        Toggle();
        GetViewport().SetInputAsHandled();
    }

    public void Toggle()
    {
        if (Visible) Visible = false;
        else Open();
    }

    public void Open() => Open(null);

    /// <summary>Opens the window, on <paramref name="page"/> if given.</summary>
    public void Open(Page? page)
    {
        if (!Visible && Position == Vector2.Zero)
        {
            var view = GetViewportRect().Size;
            Position = new Vector2(view.X * 0.5f - 210, view.Y * 0.2f);
        }
        if (page is { } p) _tabs.CurrentTab = (int)p;
        Visible = true;
    }

    public Page Current => (Page)_tabs.CurrentTab;

    // ---- data in (network thread -> main thread) ----

    private void OnFriends(IReadOnlyList<Friend> f) => Callable.From(() => ShowFriends(f)).CallDeferred();
    private void OnFellowship(Fellowship? f) => Callable.From(() => ShowFellowship(f)).CallDeferred();
    private void OnAllegiance(Allegiance a) => Callable.From(() => ShowAllegiance(a)).CallDeferred();
    private void OnSquelches(IReadOnlyList<string> s) => Callable.From(() => ShowIgnored(s)).CallDeferred();

    private void ShowAll()
    {
        var social = _client?.Social;
        ShowFriends(social?.Friends ?? []);
        ShowFellowship(social?.Fellowship);
        ShowAllegiance(social?.Allegiance ?? Allegiance.None);
        ShowIgnored(social?.Squelched ?? []);
    }

    /// <summary>The allegiance tab asks the server for a fresh AllegianceUpdate while it is shown.</summary>
    private void OnPageShown()
    {
        bool want = Visible && Current == Page.Allegiance;
        if (want == _allegianceRequested || _client is null) return;
        _allegianceRequested = want;
        Send(s => ChatMessages.AllegianceUpdateRequest(s, want));
    }

    // ---- Friends ----

    public void ShowFriends(IReadOnlyList<Friend> friends)
    {
        Clear(_friendRows);
        _friendsEmpty.Visible = friends.Count == 0;
        foreach (var f in friends.OrderByDescending(f => f.Online).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var row = Row(f.Online, f.Name == "" ? $"0x{f.Guid:X8}" : f.Name, f.Online ? "Online. Click to send a tell" : "Offline");
            row.AddChild(Small("x", "Remove from friends", () => Send(s => ChatMessages.RemoveFriend(s, f.Guid))));
            _friendRows.AddChild(row);
        }
    }

    // ---- Fellowship ----

    public void ShowFellowship(Fellowship? fellowship)
    {
        Clear(_fellowBody);
        if (fellowship is null) { CreateForm(); return; }

        uint me = _client?.Social.PlayerGuid ?? 0;
        bool leading = fellowship.Leader == me || _client is null;
        _fellowBody.AddChild(Heading(fellowship.Name));
        string sharing = fellowship.ShareXp ? (fellowship.EvenShare ? "Sharing experience evenly" : "Sharing experience") : "Not sharing experience";
        _fellowBody.AddChild(Screen.Caption($"{fellowship.Members.Count} of 9 members. {sharing}." + (fellowship.Locked ? " Locked." : "")));

        if (leading)
        {
            var open = new CheckBox
            {
                Text = "Open: any member may invite",
                ButtonPressed = fellowship.Open,
                FocusMode = FocusModeEnum.None,
                TooltipText = "Leader only. Open fellowships let members recruit too.",
            };
            open.Toggled += on => Send(s => ChatMessages.FellowshipChangeOpenness(s, on));
            _fellowBody.AddChild(open);
        }

        foreach (var m in fellowship.Members)
        {
            bool isLeader = m.Guid == fellowship.Leader, isMe = m.Guid == me;
            var row = Row(true, (isLeader ? "★ " : "") + m.Name, isMe ? "You" : "Click to send a tell", isLeader ? Leader : null);
            var level = Screen.Caption(m.Level > 0 ? $"{m.Level}" : "");
            level.CustomMinimumSize = new Vector2(30, 0);
            level.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(level);
            row.AddChild(Health(m.Health));
            if (leading && !isMe)
            {
                row.AddChild(Small("Lead", $"Make {m.Name} the leader", () => Send(s => ChatMessages.FellowshipAssignNewLeader(s, m.Guid))));
                row.AddChild(Small("Kick", $"Remove {m.Name} from the fellowship", () => Send(s => ChatMessages.FellowshipDismiss(s, m.Guid)), danger: true));
            }
            _fellowBody.AddChild(row);
        }

        if (leading || fellowship.Open)
            InviteRow(fellowship);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 6);
        buttons.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        buttons.AddChild(Wide("Leave", "Leave the fellowship", () => Send(s => ChatMessages.FellowshipQuit(s, disband: false))));
        if (leading)
            buttons.AddChild(Wide("Disband", "Break up the fellowship for everyone", () => Send(s => ChatMessages.FellowshipQuit(s, disband: true)), danger: true));
        _fellowBody.AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });
        _fellowBody.AddChild(buttons);
    }

    private void CreateForm()
    {
        _fellowBody.AddChild(Heading("Create a fellowship"));
        _fellowBody.AddChild(Screen.Caption("You are not in a fellowship."));
        var name = new LineEdit { PlaceholderText = "Fellowship name", CustomMinimumSize = new Vector2(0, 30), MaxLength = 40 };
        _fellowBody.AddChild(name);
        var share = new CheckBox { Text = "Share experience", ButtonPressed = true, FocusMode = FocusModeEnum.None };
        _fellowBody.AddChild(share);
        var create = Wide("Create", "Start a fellowship with you as the leader", () =>
        {
            string n = name.Text.Trim();
            if (n == "") { Status("Give the fellowship a name."); return; }
            name.ReleaseFocus();
            Send(s => ChatMessages.FellowshipCreate(s, n, share.ButtonPressed));
        });
        name.TextSubmitted += _ => create.EmitSignal(BaseButton.SignalName.Pressed);
        var row = new HBoxContainer();
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        row.AddChild(create);
        _fellowBody.AddChild(row);
    }

    private void InviteRow(Fellowship fellowship)
    {
        _fellowBody.AddChild(new Control { CustomMinimumSize = new Vector2(0, 4) });
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        var name = new LineEdit { PlaceholderText = "Invite by name", SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 30) };
        void ByName()
        {
            string n = name.Text.Trim();
            name.Clear();
            name.ReleaseFocus();
            if (n == "") return;
            if (FindPlayer(n) is { } guid) Invite(guid, n);
            else Status($"{n} is not near enough to invite.");
        }
        name.TextSubmitted += _ => ByName();
        row.AddChild(name);
        row.AddChild(Wide("Invite", "Invite the named player (they must be nearby)", ByName));
        row.AddChild(Wide("Target", "Invite your current target", () =>
        {
            if (Target?.Invoke() is { IsPlayer: true } t) Invite(t.Guid, t.Name);
            else Status("Select a player to invite.");
        }));
        _fellowBody.AddChild(row);
        if (fellowship.Members.Count >= 9) foreach (var c in row.GetChildren()) if (c is Control ctl) ctl.Modulate = new Color(1, 1, 1, 0.5f);
    }

    private void Invite(uint guid, string name)
    {
        Send(s => ChatMessages.FellowshipRecruit(s, guid));
        Status($"Invited {name}.");
    }

    // ---- Allegiance ----

    public void ShowAllegiance(Allegiance a)
    {
        Clear(_allegianceBody);
        if (!a.IsMember && a.Vassals.Count == 0)
        {
            _allegianceBody.AddChild(Heading("No allegiance"));
            _allegianceBody.AddChild(Screen.Caption("You are not sworn to a patron. Select a player and swear allegiance to them."));
            _allegianceBody.AddChild(SwearRow());
            return;
        }

        _allegianceBody.AddChild(Heading(a.HasName ? a.Name : $"Allegiance of {a.Monarch?.Name}"));
        _allegianceBody.AddChild(Screen.Caption($"Rank {a.Rank}. {a.TotalMembers} members, {a.Followers} followers."));

        if (a.Monarch is { } monarch && !a.IsMonarch)
        {
            if (a.Patron is { } patron && patron.Guid != monarch.Guid)
            {
                Member("Monarch", monarch, null);
                Member("Patron", patron, ("Break", $"Break your allegiance to {patron.Name}"));
            }
            else Member("Monarch and patron", monarch, ("Break", $"Break your allegiance to {monarch.Name}"));
        }
        if (a.Self is { } self) Member(a.IsMonarch ? "You (monarch)" : "You", self, null);

        _allegianceBody.AddChild(Heading(a.Vassals.Count == 0 ? "No vassals" : $"Vassals ({a.Vassals.Count})"));
        foreach (var v in a.Vassals.OrderByDescending(v => v.Online).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            Member(null, v, ("Release", $"Release {v.Name} from your service"));

        if (a.IsMonarch) _allegianceBody.AddChild(SwearRow()); // a monarch may swear to someone else
    }

    private void Member(string? role, AllegianceMember m, (string Text, string Tip)? breakButton)
    {
        if (role is not null)
        {
            var label = Screen.Caption(role);
            label.AddThemeColorOverride("font_color", Palette.TextDim);
            _allegianceBody.AddChild(label);
        }
        var row = Row(m.Online, m.Name, m.Online ? "Online. Click to send a tell" : "Offline");
        var info = Screen.Caption($"{m.Level}  r{m.Rank}");
        info.TooltipText = $"Level {m.Level}, rank {m.Rank}. Loyalty {m.Loyalty}, leadership {m.Leadership}.";
        info.MouseFilter = MouseFilterEnum.Pass;
        row.AddChild(info);
        if (breakButton is { } b && m.Guid != (_client?.Social.PlayerGuid ?? 0))
            row.AddChild(Small(b.Text, b.Tip, () => Send(s => ChatMessages.BreakAllegiance(s, m.Guid)), danger: true));
        _allegianceBody.AddChild(row);
    }

    private Control SwearRow()
    {
        var row = new HBoxContainer();
        row.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        row.AddChild(Wide("Swear to target", "Swear allegiance to your current target (they must be a player near you)", () =>
        {
            if (Target?.Invoke() is { IsPlayer: true } t) { Send(s => ChatMessages.SwearAllegiance(s, t.Guid)); Status($"Swearing allegiance to {t.Name}..."); }
            else Status("Select a player to swear allegiance to.");
        }));
        return row;
    }

    // ---- Ignored ----

    public void ShowIgnored(IReadOnlyList<string> names)
    {
        Clear(_ignoredRows);
        _ignoredEmpty.Visible = names.Count == 0;
        foreach (var name in names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            var label = new Label { Text = name, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            label.AddThemeColorOverride("font_color", Palette.TextDim);
            row.AddChild(label);
            row.AddChild(Small("x", $"Stop squelching {name}", () => Send(s => ChatMessages.Squelch(s, false, 0, name))));
            _ignoredRows.AddChild(row);
        }
    }

    // ---- building blocks ----

    private VBoxContainer Tab(string title)
    {
        var page = new VBoxContainer { Name = title };
        page.AddThemeConstantOverride("separation", 6);
        _tabs.AddChild(page);
        return page;
    }

    private static VBoxContainer List(VBoxContainer page)
    {
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        page.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 2);
        scroll.AddChild(rows);
        return rows;
    }

    private LineEdit AddRow(VBoxContainer page, string placeholder, string button, Action<string> act)
    {
        var row = new HBoxContainer();
        page.AddChild(row);
        var field = new LineEdit { PlaceholderText = placeholder, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 30) };
        void Go()
        {
            string name = field.Text.Trim();
            field.Clear();
            field.ReleaseFocus();
            if (name != "") act(name);
        }
        field.TextSubmitted += _ => Go();
        row.AddChild(field);
        row.AddChild(Wide(button, null, Go));
        return field;
    }

    private HBoxContainer Row(bool online, string name, string tip, Color? colour = null)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(new ColorRect { Color = online ? Online : Offline, CustomMinimumSize = new Vector2(10, 10), SizeFlagsVertical = SizeFlags.ShrinkCenter });
        string tellName = name.TrimStart('★', ' ');
        var button = new Button
        {
            Text = name,
            Flat = true,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None,
            TooltipText = tip,
            ClipText = true,
        };
        button.AddThemeColorOverride("font_color", colour ?? (online ? Palette.Text : Palette.TextDim));
        button.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        button.Pressed += () => TellRequested?.Invoke(tellName);
        row.AddChild(button);
        return row;
    }

    private static Control Health(Vital v)
    {
        float f = v.Max > 0 ? Math.Clamp((float)v.Current / v.Max, 0, 1) : 0;
        var bar = new ProgressBar { MinValue = 0, MaxValue = 1, Step = 0.001, Value = f, ShowPercentage = false, CustomMinimumSize = new Vector2(50, 8), SizeFlagsVertical = SizeFlags.ShrinkCenter };
        bar.AddThemeStyleboxOverride("background", Palette.Box(new Color(0, 0, 0, 0.6f), Palette.PanelEdge, border: 1, radius: 2, margin: 0));
        bar.AddThemeStyleboxOverride("fill", Palette.Box(Palette.Health, Palette.Health, border: 0, radius: 2, margin: 0));
        bar.TooltipText = v.Max > 0 ? $"Health {v.Current} / {v.Max}" : "Health unknown";
        bar.MouseFilter = MouseFilterEnum.Pass;
        return bar;
    }

    private static Control Heading(string text) => AcuiArt.Heading(text, out _, 15);

    private static Button Small(string text, string tip, Action act, bool danger = false)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(text.Length <= 1 ? 24 : 0, 24), TooltipText = tip };
        b.AddThemeFontSizeOverride("font_size", 12);
        if (danger) b.AddThemeColorOverride("font_color", new Color(1f, 0.55f, 0.5f));
        b.Pressed += act;
        return b;
    }

    private static Button Wide(string text, string? tip, Action act, bool danger = false)
    {
        var b = new Button { Text = text, FocusMode = FocusModeEnum.None, CustomMinimumSize = new Vector2(64, 30), TooltipText = tip ?? "" };
        if (danger) b.AddThemeColorOverride("font_color", new Color(1f, 0.55f, 0.5f));
        b.Pressed += act;
        return b;
    }

    private static void Clear(Node n)
    {
        foreach (var child in n.GetChildren()) { n.RemoveChild(child); child.QueueFree(); }
    }

    private void Status(string text) => _status.Text = text;

    private uint? FindPlayer(string name)
    {
        if (_client is null) return null;
        try
        {
            return _client.Objects.Values.ToList()
                .FirstOrDefault(o => o.IsPlayer && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))?.Guid;
        }
        catch (InvalidOperationException) { return null; }
    }

    private void Send(Func<uint, GameMessage> build)
    {
        if (_client is null) return;
        try { _client.SendAction(build); }
        catch (InvalidOperationException) { Status("Not connected."); }
    }
}
