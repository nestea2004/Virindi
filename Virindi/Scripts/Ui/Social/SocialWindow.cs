using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World;
using AcClient.Core.World.Character;
using AcClient.Core.World.Social;
using Godot;
using Virindi.Ui.Options;

namespace Virindi.Ui.Social;

/// <summary>
/// The social window (O), as AC++'s Community section of the main menu window (ACUI
/// layouts/windows/community): pages Allegiance, Fellowship, Friends and Squelch.
/// Allegiance: the allegiance's name and rank, Monarch and Patron, Swear (to the current target),
/// Break and Kick, and the vassals; who is online is marked green, with a count on the Vassals line
/// (ACE's update covers the monarch, patron, the player and direct vassals; logins flip it live and
/// the page asks for a fresh update when shown and every minute while it is).
/// Fellowship: create (name, share XP), or the fellowship's members with their vitals, and Leader,
/// Quit, Open, Recruit (the named player or the current target), Dismiss, Disband.
/// Friends: the Friend and Status table, Send Tell and Remove, Add a Friend.
/// Squelch: the squelch list, Remove, Squelch Character.
/// Server events arrive on the network thread; the pages rebuild on the main thread.
/// </summary>
public partial class SocialWindow : MenuWindow
{
    public enum Page { Allegiance, Fellowship, Friends, Ignored }

    private const float LeftWidth = 330, RightX = 354, RightWidth = 486, ListTop = 28;
    private const double AllegianceRefresh = 60;

    private readonly GameClient? _client;
    private readonly Control _allegiance, _fellowship, _friendsPage, _squelchPage;
    private readonly MenuTable _friends, _squelches;
    private readonly Control _friendSide, _squelchSide;
    private Label _status = null!;
    private IReadOnlyList<Friend> _friendList = [];
    private IReadOnlyList<string> _squelchList = [];
    private Allegiance _allegianceData = Allegiance.None;
    private Fellowship? _fellowshipData;
    private uint? _selectedVassal, _selectedFellow;
    private uint? _selectedFriend;
    private string? _selectedSquelch;
    private bool _allegianceRequested;
    private double _sinceRefresh;

    /// <summary>A name was clicked: start a tell.</summary>
    public event Action<string>? TellRequested;

    /// <summary>The current target, for Recruit and Swear.</summary>
    public Func<WorldObject?>? Target { get; set; }

    public SocialWindow(GameClient? client) : base("Community", "Close (O)")
    {
        _client = client;
        Name = "Social";
        Visible = false;

        _allegiance = Content(AddPage("Allegiance"));
        _fellowship = Content(AddPage("Fellowship"));
        _friendsPage = Content(AddPage("Friends"));
        _squelchPage = Content(AddPage("Squelch"));

        // Friends: the table at the left, the selected friend and Add a Friend at the right.
        _friends = new MenuTable(("Friend", 351), ("Status", 165)) { Position = Vector2.Zero, Size = new Vector2(516, 582) };
        _friends.Selected += tag => { _selectedFriend = tag as uint?; ShowFriendSide(); };
        _friendsPage.AddChild(_friends);
        _friendSide = new Control { Position = new Vector2(540, 0), Size = new Vector2(300, 582), MouseFilter = MouseFilterEnum.Pass };
        _friendsPage.AddChild(_friendSide);

        _squelches = new MenuTable(("Squelch", 351), ("Type", 165)) { Position = Vector2.Zero, Size = new Vector2(516, 582) };
        _squelches.Selected += tag => { _selectedSquelch = tag as string; ShowSquelchSide(); };
        _squelchPage.AddChild(_squelches);
        _squelchSide = new Control { Position = new Vector2(540, 0), Size = new Vector2(300, 582), MouseFilter = MouseFilterEnum.Pass };
        _squelchPage.AddChild(_squelchSide);

        PageChanged += _ => OnPageShown();
        VisibilityChanged += OnPageShown;
        ShowPage((int)Page.Friends);
    }

    public override void _Ready()
    {
        if (_client is not null)
        {
            var social = _client.Social;
            social.FriendsChanged += OnFriends;
            social.FellowshipChanged += OnFellowship;
            social.AllegianceChanged += OnAllegiance;
            social.SquelchesChanged += OnSquelches;
        }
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

    public override void _Process(double delta)
    {
        base._Process(delta);
        // ACE pushes logins only to members who asked for them: ask again now and then while shown.
        if (!_allegianceRequested || _client is null) return;
        _sinceRefresh += delta;
        if (_sinceRefresh < AllegianceRefresh) return;
        _sinceRefresh = 0;
        Send(s => ChatMessages.AllegianceUpdateRequest(s, true));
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
            Position = ((view - Size) / 2).Round();
        }
        if (page is { } p) ShowPage((int)p);
        Visible = true;
    }

    public Page Current => (Page)CurrentPage;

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

    /// <summary>The allegiance page asks the server for a fresh AllegianceUpdate while it is shown.</summary>
    private void OnPageShown()
    {
        bool want = Visible && Current == Page.Allegiance;
        if (want == _allegianceRequested || _client is null) return;
        _allegianceRequested = want;
        _sinceRefresh = 0;
        Send(s => ChatMessages.AllegianceUpdateRequest(s, want));
    }

    // ------------------------------------------------------------------ Friends

    public void ShowFriends(IReadOnlyList<Friend> friends)
    {
        _friendList = friends;
        _friends.Clear();
        foreach (var f in friends.OrderByDescending(f => f.Online).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            string name = f.Name == "" ? $"0x{f.Guid:X8}" : f.Name;
            var colour = f.Online ? MenuKit.Ink : MenuKit.Muted;
            _friends.Add(f.Guid, (name, colour), (f.Online ? "Online" : "Offline", f.Online ? MenuKit.Value : MenuKit.Muted));
        }
        if (_selectedFriend is { } guid && friends.Any(f => f.Guid == guid)) _friends.Select(guid);
        else _selectedFriend = null;
        ShowFriendSide();
    }

    private void ShowFriendSide()
    {
        Clear(_friendSide);
        var friend = _friendList.FirstOrDefault(f => f.Guid == _selectedFriend);
        if (friend is not null) Place(_friendSide, MenuKit.Heading(friend.Name), 0, 6, 300);
        var tell = MenuKit.Button("Send Tell", () => { if (friend is not null) TellRequested?.Invoke(friend.Name); });
        tell.Disabled = friend is not { Online: true };
        Place(_friendSide, tell, 12, 32);
        var remove = MenuKit.Button("Remove", () =>
        {
            if (friend is null) return;
            QuestionWindow.Ask(this, "", $"Remove {friend.Name} from your friends?", ("Cancel", null),
                ("Remove", () => Send(s => ChatMessages.RemoveFriend(s, friend.Guid))));
        });
        remove.Disabled = friend is null;
        Place(_friendSide, remove, 12 + tell.CustomMinimumSize.X + 8, 32);

        Place(_friendSide, MenuKit.Heading("Add a Friend"), 0, 84, 300);
        Place(_friendSide, MenuKit.Text("Friend Name"), 12, 118);
        var field = MenuKit.Field("", 172);
        Place(_friendSide, field, 12, 143);
        var add = MenuKit.Button("Add", null, low: true);
        void Add()
        {
            string name = field.Text.Trim();
            if (name == "") return;
            field.Clear();
            field.ReleaseFocus();
            Send(s => ChatMessages.AddFriend(s, name));
        }
        add.Pressed += Add;
        add.Disabled = true;
        field.TextChanged += t => add.Disabled = t.Trim() == "" || _friendList.Count >= 50;
        field.TextSubmitted += _ => Add();
        Place(_friendSide, add, 12 + 172 + 8, 143);
        _status = MenuKit.Text("", MenuKit.Muted);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Place(_friendSide, _status, 12, 195, 276);
        if (_friendList.Count == 0) _status.Text = "No friends yet. Add one by name.";
    }

    // ------------------------------------------------------------------ Squelch

    public void ShowIgnored(IReadOnlyList<string> names)
    {
        _squelchList = names;
        _squelches.Clear();
        foreach (var name in names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            _squelches.Add(name, (name, MenuKit.Ink), ("Character", MenuKit.Muted));
        if (_selectedSquelch is { } s && names.Contains(s)) _squelches.Select(s);
        else _selectedSquelch = null;
        ShowSquelchSide();
    }

    private void ShowSquelchSide()
    {
        Clear(_squelchSide);
        string? selected = _selectedSquelch;
        if (selected is not null) Place(_squelchSide, MenuKit.Heading(selected), 0, 6, 300);
        var remove = MenuKit.Button("Remove", () => { if (selected is not null) Send(s => ChatMessages.Squelch(s, false, 0, selected)); });
        remove.Disabled = selected is null;
        Place(_squelchSide, remove, 12, 32);

        Place(_squelchSide, MenuKit.Heading("Squelch"), 0, 84, 300);
        Place(_squelchSide, MenuKit.Text("Character"), 12, 118);
        var field = MenuKit.Field("", 276);
        Place(_squelchSide, field, 12, 143);
        var squelch = MenuKit.Button("Squelch Character", null, 276);
        void Go()
        {
            string name = field.Text.Trim();
            if (name == "") return;
            field.Clear();
            field.ReleaseFocus();
            Send(s => ChatMessages.Squelch(s, true, 0, name));
        }
        squelch.Pressed += Go;
        squelch.Disabled = true;
        field.TextChanged += t => squelch.Disabled = t.Trim() == "" || _squelchList.Count >= 50;
        field.TextSubmitted += _ => Go();
        Place(_squelchSide, squelch, 12, 187);
        _status = MenuKit.Text(_squelchList.Count == 0 ? "Nobody is squelched." : "", MenuKit.Muted);
        Place(_squelchSide, _status, 12, 235, 276);
    }

    // ------------------------------------------------------------------ Fellowship

    public void ShowFellowship(Fellowship? fellowship)
    {
        _fellowshipData = fellowship;
        Clear(_fellowship);
        if (fellowship is null) { CreateForm(); return; }

        uint me = _client?.Social.PlayerGuid ?? 0;
        bool leading = fellowship.Leader == me || _client is null;
        if (_selectedFellow is { } sel && fellowship.Find(sel) is null) _selectedFellow = null;

        Centred(_fellowship, fellowship.Name, $"{fellowship.Members.Count} Member{(fellowship.Members.Count == 1 ? "" : "s")}");
        Place(_fellowship, AcuiArt.Rule(), 0, 50, LeftWidth);

        float y = 75;
        var share = MenuKit.Check("Share Fellowship Experience", fellowship.ShareXp);
        share.Disabled = true;
        share.TooltipText = fellowship.ShareXp ? (fellowship.EvenShare ? "Experience is shared evenly." : "Experience is shared by level.") : "Set when the fellowship was made.";
        Place(_fellowship, share, 12, y, 306);
        y += 29;
        var loot = MenuKit.Check("Share Fellowship Loot", fellowship.Find(me)?.ShareLoot ?? false);
        loot.Disabled = true;
        Place(_fellowship, loot, 12, y, 306);
        y += 29;
        var open = MenuKit.Check("Open Fellowship (any member may recruit)", fellowship.Open);
        open.Disabled = true;
        Place(_fellowship, open, 12, y, 306);
        y += 29;
        if (fellowship.Locked)
        {
            Place(_fellowship, MenuKit.Text("The fellowship is locked.", MenuKit.Warning), 12, y);
            y += 29;
        }

        // Leader, Quit, Open over Recruit, Dismiss, Disband: thirds of the column, 8 apart, 40 apart.
        y += 8;
        var chosen = _selectedFellow is { } g && g != me ? fellowship.Find(g) : null;
        float third = (LeftWidth - 16) / 3;
        void Button(int col, float row, string text, string tip, bool enabled, Action act)
        {
            var b = MenuKit.Button(text, act, third);
            b.CustomMinimumSize = new Vector2(col == 1 ? MathF.Floor(third) : MathF.Ceiling(third), MenuKit.ButtonHeight);
            b.TooltipText = tip;
            b.Disabled = !enabled;
            Place(_fellowship, b, col * (third + 8), row);
        }
        Button(0, y, "Leader", chosen is null ? "Select a fellow to make the leader" : $"Make {chosen.Name} the leader", leading && chosen is not null,
            () => Send(s => ChatMessages.FellowshipAssignNewLeader(s, chosen!.Guid)));
        Button(1, y, "Quit", "Leave the fellowship", true, () => Send(s => ChatMessages.FellowshipQuit(s, disband: false)));
        Button(2, y, fellowship.Open ? "Close" : "Open", fellowship.Open ? "Only the leader may recruit" : "Let any member recruit", leading,
            () => Send(s => ChatMessages.FellowshipChangeOpenness(s, !fellowship.Open)));
        bool canRecruit = (leading || fellowship.Open) && fellowship.Members.Count < 9;
        Button(0, y + 40, "Recruit", "Recruit the named player, or your current target", canRecruit, () => Recruit());
        Button(1, y + 40, "Dismiss", chosen is null ? "Select a fellow to dismiss" : $"Remove {chosen.Name} from the fellowship", leading && chosen is not null,
            () => Send(s => ChatMessages.FellowshipDismiss(s, chosen!.Guid)));
        Button(2, y + 40, "Disband", "Break up the fellowship for everyone", leading, () => Send(s => ChatMessages.FellowshipQuit(s, disband: true)));

        // Virindi: recruit by name too (the player must be near).
        Place(_fellowship, MenuKit.Text("Player Name"), 12, y + 92);
        _recruitName = MenuKit.Field("Your target if empty", 306);
        _recruitName.Editable = canRecruit;
        _recruitName.TextSubmitted += _ => Recruit();
        Place(_fellowship, _recruitName, 12, y + 117);
        _status = MenuKit.Text("", MenuKit.Muted);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Place(_fellowship, _status, 12, y + 157, 306);

        // Fellows: the list box with a block per fellow.
        var heading = MenuKit.Heading("Fellows");
        Place(_fellowship, heading, RightX, 0, RightWidth);
        var note = MenuKit.Text("Level / XP Share", MenuKit.Muted);
        note.HorizontalAlignment = HorizontalAlignment.Right;
        Place(_fellowship, note, RightX, 0, RightWidth);
        heading.RightInset = note.GetMinimumSize().X + 24;
        var (box, scroll) = MenuKit.ScrollBox(dark: true);
        box.Position = new Vector2(RightX, ListTop);
        box.Size = new Vector2(RightWidth, 554);
        _fellowship.AddChild(box);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(list);
        int count = fellowship.Members.Count;
        foreach (var m in fellowship.Members)
        {
            string share100 = !fellowship.ShareXp ? "0%" : fellowship.EvenShare && count > 0 ? $"{100 / count}%" : "--";
            var block = new FellowBlock(m, m.Guid == fellowship.Leader, $"{m.Level}/{share100}", m.Guid == _selectedFellow);
            block.Clicked += () => { _selectedFellow = m.Guid; ShowFellowship(_fellowshipData); };
            block.DoubleClicked += () => TellRequested?.Invoke(m.Name);
            list.AddChild(block);
        }
    }

    private LineEdit? _recruitName;

    private void Recruit()
    {
        string n = _recruitName?.Text.Trim() ?? "";
        _recruitName?.Clear();
        _recruitName?.ReleaseFocus();
        if (n != "")
        {
            if (FindPlayer(n) is { } guid) Invite(guid, n);
            else Status($"{n} is not near enough to recruit.");
        }
        else if (Target?.Invoke() is { IsPlayer: true } t) Invite(t.Guid, t.Name);
        else Status("Select a player, or type a name, to recruit.");
    }

    private void CreateForm()
    {
        // A column 306 wide at 28 (12 in from the left column).
        const float x = 12, w = 306;
        var head = MenuKit.Text("You do not belong to a fellowship.", MenuKit.Gold, bold: true, size: 17);
        head.HorizontalAlignment = HorizontalAlignment.Center;
        Place(_fellowship, head, x, 2, w);
        var help = MenuKit.Text("Name a fellowship to create it. You lead it and can recruit nearby players into it.", MenuKit.Muted);
        help.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        help.HorizontalAlignment = HorizontalAlignment.Center;
        Place(_fellowship, help, x, 26, w);
        Place(_fellowship, AcuiArt.Rule(), 0, 80, LeftWidth);
        Place(_fellowship, MenuKit.Text("Fellowship Name"), x, 104);
        var name = MenuKit.Field("", w, 32);
        Place(_fellowship, name, x, 129);
        var share = MenuKit.Check("Share Fellowship Experience", true);
        Place(_fellowship, share, x, 175, w);
        // The character's own option, as in the original.
        _fellowship.VisibilityChanged += () => share.SetPressedNoSignal(_client?.Option(CharacterOption.ShareFellowshipExperience) ?? true);
        share.Toggled += on => { if (_client?.CharacterOptions1 is not null) _client.SetOption(CharacterOption.ShareFellowshipExperience, on); };
        var create = MenuKit.Button("Create Fellowship", null, w);
        create.Disabled = true;
        void Create()
        {
            string n = name.Text.Trim();
            if (n == "") return;
            name.ReleaseFocus();
            Send(s => ChatMessages.FellowshipCreate(s, n, share.ButtonPressed));
        }
        create.Pressed += Create;
        name.TextChanged += t => create.Disabled = t.Trim() == "";
        name.TextSubmitted += _ => Create();
        Place(_fellowship, create, x, 214);
        _status = MenuKit.Text("", MenuKit.Muted);
        Place(_fellowship, _status, x, 258, w);

        Place(_fellowship, MenuKit.Heading("Fellows"), RightX, 0, RightWidth);
        var (box, _) = MenuKit.ScrollBox(dark: true);
        box.Position = new Vector2(RightX, ListTop);
        box.Size = new Vector2(RightWidth, 554);
        _fellowship.AddChild(box);
    }

    private void Invite(uint guid, string name)
    {
        Send(s => ChatMessages.FellowshipRecruit(s, guid));
        Status($"Invited {name}.");
    }

    /// <summary>A fellow: the name and level/share on one line, the three vitals bars under it, 58 high.</summary>
    private sealed partial class FellowBlock : Control
    {
        private readonly bool _selected;
        private bool _hover;
        public event Action? Clicked, DoubleClicked;

        public FellowBlock(Fellow m, bool leader, string share, bool selected)
        {
            _selected = selected;
            CustomMinimumSize = new Vector2(0, 58);
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Pass;
            TooltipText = (leader ? "Leader. " : "") + "Double-click to send a tell.";
            var name = MenuKit.Text(m.Name, leader ? MenuKit.Gold : MenuKit.Ink);
            name.ClipText = true;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            name.Position = new Vector2(20, 6);
            name.Size = new Vector2(330, 22);
            AddChild(name);
            var level = MenuKit.Text(share, MenuKit.Value);
            level.HorizontalAlignment = HorizontalAlignment.Right;
            level.AnchorRight = 1;
            level.OffsetLeft = 300;
            level.OffsetRight = -10;
            level.OffsetTop = 6;
            level.OffsetBottom = 28;
            AddChild(level);
            int i = 0;
            foreach (var (vital, kind) in new[] { (m.Health, "health"), (m.Stamina, "stamina"), (m.Mana, "mana") })
                AddChild(new VitalMeter(kind, vital) { Position = new Vector2(10 + i++ * 157.5f, 32), Size = new Vector2(151, 20) });
            MouseEntered += () => { _hover = true; QueueRedraw(); };
            MouseExited += () => { _hover = false; QueueRedraw(); };
        }

        public override void _GuiInput(InputEvent e)
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click) return;
            if (click.DoubleClick) DoubleClicked?.Invoke();
            else Clicked?.Invoke();
            AcceptEvent();
        }

        public override void _Draw()
        {
            if (_selected) DrawRect(new Rect2(Vector2.Zero, Size), MenuKit.RowSelected);
            else if (_hover) DrawRect(new Rect2(Vector2.Zero, Size), MenuKit.RowHover);
        }
    }

    /// <summary>A small vitals bar: the empty piece, the full piece cut at the share, current/maximum bold 10.</summary>
    private sealed partial class VitalMeter : Control
    {
        private readonly string _kind;
        private readonly Vital _vital;

        public VitalMeter(string kind, Vital vital)
        {
            _kind = kind;
            _vital = vital;
            MouseFilter = MouseFilterEnum.Ignore;
        }

        private static StyleBoxTexture? Piece(string name) => AcuiArt.Get(name) is { } t
            ? new StyleBoxTexture { Texture = t, TextureMarginLeft = 9, TextureMarginRight = 9, ExpandMarginLeft = 4, ExpandMarginRight = 4, ExpandMarginTop = 4, ExpandMarginBottom = 4 }
            : null;

        public override void _Ready()
        {
            float share = _vital.Max > 0 ? Math.Clamp((float)_vital.Current / _vital.Max, 0, 1) : 0;
            var clip = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(-4, -4), Size = new Vector2(4 + Size.X * share, Size.Y + 8) };
            var full = new Panel { MouseFilter = MouseFilterEnum.Ignore, Position = new Vector2(4, 4), Size = Size };
            if (Piece($"meter_vital_sm_{_kind}_full") is { } p) full.AddThemeStyleboxOverride("panel", p);
            clip.AddChild(full);
            AddChild(clip);
            var text = new Label
            {
                Text = _vital.Max > 0 ? $"{_vital.Current}/{_vital.Max}" : "",
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Size = Size, MouseFilter = MouseFilterEnum.Ignore,
            };
            text.AddThemeFontOverride("font", Palette.SerifBold);
            text.AddThemeFontSizeOverride("font_size", 10);
            text.AddThemeColorOverride("font_color", MenuKit.Ink);
            text.AddThemeColorOverride("font_outline_color", Colors.Black);
            text.AddThemeConstantOverride("outline_size", 3);
            AddChild(text);
        }

        public override void _Draw()
        {
            Piece($"meter_vital_sm_{_kind}_empty")?.Draw(GetCanvasItem(), new Rect2(Vector2.Zero, Size));
        }
    }

    // ------------------------------------------------------------------ Allegiance

    public void ShowAllegiance(Allegiance a)
    {
        _allegianceData = a;
        Clear(_allegiance);
        uint me = _client?.Social.PlayerGuid ?? a.Self?.Guid ?? 0;

        if (!a.IsMember && a.Vassals.Count == 0)
            Centred(_allegiance, "No Allegiance", "Select a player and Swear to make them your patron.");
        else
            Centred(_allegiance, a.HasName ? a.Name : $"Allegiance of {a.Monarch?.Name}", $"Rank: {a.Rank} · Followers: {a.Followers}");
        Place(_allegiance, AcuiArt.Rule(), 0, 50, LeftWidth);

        float y = 73;
        void Member(string role, AllegianceMember m, string right, Color rightColour)
        {
            Place(_allegiance, MenuKit.Heading(role), 0, y, LeftWidth);
            var row = new Control { MouseFilter = MouseFilterEnum.Pass, TooltipText = MemberTip(m) };
            row.AddChild(Dot(m.Online, new Vector2(0, 0)));
            var name = MenuKit.Text(m.Name, m.Online ? MenuKit.Ink : MenuKit.Muted);
            name.Position = new Vector2(14, -2);
            name.Size = new Vector2(220, 21);
            name.ClipText = true;
            row.AddChild(name);
            var value = MenuKit.Text(right, rightColour, bold: true);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.Position = new Vector2(200, -2);
            value.Size = new Vector2(LeftWidth - 8 - 8 - 200, 21);
            row.AddChild(value);
            row.GuiInput += e =>
            {
                if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, DoubleClick: true } && m.Online) TellRequested?.Invoke(m.Name);
            };
            Place(_allegiance, row, 8, y + 37, LeftWidth - 16);
            row.Size = new Vector2(LeftWidth - 16, 17);
            y += 72;
        }
        if (a.Monarch is { } monarch && !a.IsMonarch)
        {
            if (a.Patron is { } patron && patron.Guid != monarch.Guid)
            {
                Member("Monarch", monarch, $"{a.TotalMembers:N0} Members", MenuKit.Value);
                Member("Patron", patron, $"Rank {patron.Rank}", MenuKit.Ink);
            }
            else Member("Patron / Monarch", monarch, $"{a.TotalMembers:N0} Members", MenuKit.Value);
        }
        else if (a.Self is { } self && a.IsMonarch) Member("Monarch", self, $"{a.TotalMembers:N0} Members", MenuKit.Value);

        // Swear, Break and Kick: 96 wide, 8 apart.
        y = Math.Max(y + 10, 117);
        bool hasPatron = a.Patron is not null && !a.IsMonarch;
        var vassal = a.Vassals.FirstOrDefault(v => v.Guid == _selectedVassal);
        var swear = MenuKit.Button("Swear", () =>
        {
            if (Target?.Invoke() is { IsPlayer: true } t) { Send(s => ChatMessages.SwearAllegiance(s, t.Guid)); Status($"Swearing allegiance to {t.Name}..."); }
            else Status("Select a player to swear allegiance to.");
        });
        swear.TooltipText = "Swear allegiance to the player you have selected";
        swear.Disabled = hasPatron;
        Place(_allegiance, swear, 0, y);
        var breakButton = MenuKit.Button("Break", () =>
        {
            if (a.Patron is not { } p) return;
            QuestionWindow.Ask(this, "", $"Break allegiance with {p.Name}?", ("Cancel", null), ("Break", () => Send(s => ChatMessages.BreakAllegiance(s, p.Guid))));
        });
        breakButton.Disabled = !hasPatron;
        Place(_allegiance, breakButton, 104, y);
        var kick = MenuKit.Button("Kick", () =>
        {
            if (vassal is null) return;
            QuestionWindow.Ask(this, "", $"Release {vassal.Name} from your service?", ("No", null), ("Yes", () => Send(s => ChatMessages.BreakAllegiance(s, vassal.Guid))));
        });
        kick.TooltipText = "Release the selected vassal";
        kick.Disabled = vassal is null;
        Place(_allegiance, kick, 208, y);
        _status = MenuKit.Text("", MenuKit.Muted);
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Place(_allegiance, _status, 0, y + 44, LeftWidth);
        if (a.IsMember) AllegianceProfile(a, me, y + 84);

        // Vassals: rows of 32, who is online first; the count of those online on the heading's line.
        var vassals = MenuKit.Heading("Vassals");
        Place(_allegiance, vassals, RightX, 0, RightWidth);
        var known = a.Known;
        if (known.Count > 0)
        {
            var online = MenuKit.Text($"{a.OnlineCount} of {known.Count} shown online", MenuKit.Muted);
            online.HorizontalAlignment = HorizontalAlignment.Right;
            online.TooltipText = "Of your monarch, patron, you and your vassals: the server reports these, not the whole allegiance.";
            online.MouseFilter = MouseFilterEnum.Pass;
            Place(_allegiance, online, RightX, 0, RightWidth);
            vassals.RightInset = online.GetMinimumSize().X + 24;
        }
        var (box, scroll) = MenuKit.ScrollBox();
        box.Position = new Vector2(RightX, ListTop);
        box.Size = new Vector2(RightWidth, 554);
        _allegiance.AddChild(box);
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 0);
        scroll.AddChild(list);
        if (a.Vassals.Count == 0)
        {
            var none = MenuKit.Text("No vassals.", MenuKit.Muted);
            none.CustomMinimumSize = new Vector2(0, 32);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            list.AddChild(none);
        }
        foreach (var v in a.Vassals.OrderByDescending(v => v.Online).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
            list.AddChild(VassalRow(v));
        _ = me;
    }

    /// <summary>
    /// The allegiance-wide part under the buttons: the message of the day (which the monarch and
    /// officers can change), the officers and their titles, and the hometown recall and lock state.
    /// </summary>
    private void AllegianceProfile(Allegiance a, uint me, float y)
    {
        bool canEdit = a.IsMonarch || a.OfficerLevel(me) > 0;
        Place(_allegiance, MenuKit.Heading("Message of the Day"), 0, y, LeftWidth);
        y += 30;
        string motd = a.Motd.Trim();
        var text = MenuKit.Text(motd == "" ? "No message set." : motd, motd == "" ? MenuKit.Muted : MenuKit.Ink);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.MaxLinesVisible = 3;
        text.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        text.MouseFilter = MouseFilterEnum.Pass;
        if (motd != "") text.TooltipText = motd + (a.MotdSetBy != "" ? $"\n\nSet by {a.MotdSetBy}" : "");
        Place(_allegiance, text, 8, y, LeftWidth - 8);
        y += Math.Min(text.Size.Y, 3 * 21f) + 2;
        if (motd != "" && a.MotdSetBy != "")
        {
            Place(_allegiance, MenuKit.Text($"— {a.MotdSetBy}", MenuKit.Muted), 8, y, LeftWidth - 8);
            y += 21;
        }
        if (canEdit)
        {
            y += 4;
            var field = MenuKit.Field("New message of the day", 222, 250);
            Place(_allegiance, field, 0, y);
            void SetMotd()
            {
                string m = field.Text.Trim();
                if (m == "") return;
                if (Command("motd set " + m)) Status("Setting the message of the day...");
                field.Clear();
                field.ReleaseFocus();
            }
            var set = MenuKit.Button("Set", SetMotd, low: true);
            set.TooltipText = "Set the message every member sees at login";
            field.TextSubmitted += _ => SetMotd();
            Place(_allegiance, set, 230, y);
            y += 36;
        }

        // Officers: highest first, each with its title; a name only when the update or the world knows it.
        y += 8;
        var heading = MenuKit.Heading("Officers");
        Place(_allegiance, heading, 0, y, LeftWidth - 72);
        var list = MenuKit.Button("List", () => { if (Command("officer list")) Status("The officer list is in chat."); }, min: 64, low: true);
        list.TooltipText = "Ask the server for every officer's name (shown in chat)";
        Place(_allegiance, list, LeftWidth - 64, y - 3);
        y += 30;
        var officers = a.Officers.OrderByDescending(o => o.Value).ToList();
        if (officers.Count == 0)
        {
            Place(_allegiance, MenuKit.Text("No officers.", MenuKit.Muted), 8, y, LeftWidth - 8);
            y += 21;
        }
        const int Shown = 4;
        foreach (var (guid, level) in officers.Take(Shown))
        {
            string name = OfficerName(a, guid);
            var row = MenuKit.Text(name, name.StartsWith('(') ? MenuKit.Muted : MenuKit.Ink);
            row.ClipText = true;
            row.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            Place(_allegiance, row, 8, y, 200);
            var title = MenuKit.Text(a.OfficerTitle(level), MenuKit.Value, bold: true);
            title.HorizontalAlignment = HorizontalAlignment.Right;
            Place(_allegiance, title, 208, y, LeftWidth - 208);
            y += 21;
        }
        if (officers.Count > Shown)
        {
            var more = MenuKit.Text($"and {officers.Count - Shown} more", MenuKit.Muted);
            more.MouseFilter = MouseFilterEnum.Pass;
            more.TooltipText = string.Join("\n", officers.Skip(Shown).Select(o => $"{OfficerName(a, o.Key)}: {a.OfficerTitle(o.Value)}"));
            Place(_allegiance, more, 8, y, LeftWidth - 8);
            y += 21;
        }

        // Hometown recall and whether new vassals may swear.
        y += 10;
        var hometown = MenuKit.Button("Hometown", () => { if (Command("hometown")) Status("Recalling to the allegiance hometown..."); });
        hometown.TooltipText = a.HometownCell != 0 ? "Recall to the allegiance hometown" : "The monarch hasn't set a hometown";
        hometown.Disabled = a.HometownCell == 0;
        Place(_allegiance, hometown, 0, y);
        var locked = MenuKit.Text(a.Locked ? "Locked: no new vassals" : "Open to new vassals", a.Locked ? MenuKit.Gold : MenuKit.Muted);
        locked.HorizontalAlignment = HorizontalAlignment.Right;
        locked.MouseFilter = MouseFilterEnum.Pass;
        locked.TooltipText = a.Locked ? "The monarch has locked the allegiance: only an approved vassal can swear in." : "Anyone may swear allegiance to a member.";
        Place(_allegiance, locked, 104, y + 6, LeftWidth - 104);
    }

    /// <summary>An officer's name: from the allegiance update, else a player in view, else a note that it isn't known here.</summary>
    private string OfficerName(Allegiance a, uint guid)
    {
        if (a.Known.FirstOrDefault(m => m.Guid == guid) is { } known) return known.Name;
        try
        {
            if (_client?.Objects.TryGetValue(guid, out var o) == true && o.Name != "") return o.Name;
        }
        catch (InvalidOperationException) { /* changed on the network thread mid-read */ }
        return "(not in view: use List)";
    }

    /// <summary>Sends an @allegiance sub-command as the chat line would.</summary>
    private bool Command(string allegianceArgs)
    {
        if (GameCommands.Parse("allegiance", allegianceArgs)?.Message is not { } message) return false;
        Send(message);
        return true;
    }

    private static string MemberTip(AllegianceMember m) =>
        $"{(m.Online ? "Online" : "Offline")}. Level {m.Level}, rank {m.Rank}. Loyalty {m.Loyalty}, leadership {m.Leadership}.";

    private static Control Dot(bool online, Vector2 at)
    {
        // dot_green for online; offline, the same dot greyed out.
        var dot = new TextureRect { Texture = AcuiArt.Trimmed("dot_green"), Position = at + new Vector2(0, 3), Size = new Vector2(10, 10), MouseFilter = MouseFilterEnum.Ignore };
        dot.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
        dot.StretchMode = TextureRect.StretchModeEnum.Scale;
        if (!online) dot.Modulate = new Color(0.25f, 0.25f, 0.25f, 0.9f);
        return dot;
    }

    /// <summary>A vassal's row: the row piece (hover, selected), a dot, the name and XP Produced at the right.</summary>
    private Control VassalRow(AllegianceMember v)
    {
        bool selected = v.Guid == _selectedVassal;
        var row = new Panel { CustomMinimumSize = new Vector2(0, 32), SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Pass, TooltipText = MemberTip(v) + " Double-click to send a tell." };
        var ready = AcuiArt.Row(selected ? "selected" : "ready", 8, 4);
        var hover = AcuiArt.Row(selected ? "selected" : "hover", 8, 4);
        row.AddThemeStyleboxOverride("panel", ready);
        row.MouseEntered += () => row.AddThemeStyleboxOverride("panel", hover);
        row.MouseExited += () => row.AddThemeStyleboxOverride("panel", ready);
        row.AddChild(Dot(v.Online, new Vector2(8, 8)));
        var name = MenuKit.Shadow(MenuKit.Text(v.Name, selected ? MenuKit.Gold : v.Online ? MenuKit.Ink : MenuKit.Muted));
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        name.Position = new Vector2(22, 0);
        name.Size = new Vector2(280, 32);
        row.AddChild(name);
        var xp = MenuKit.Shadow(MenuKit.Text($"XP Produced: {v.PassedUp()}", MenuKit.Muted));
        xp.HorizontalAlignment = HorizontalAlignment.Right;
        xp.AnchorRight = 1;
        xp.OffsetLeft = 290;
        xp.OffsetRight = -8;
        xp.OffsetBottom = 32;
        row.AddChild(xp);
        row.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } click) return;
            if (click.DoubleClick) { if (v.Online) TellRequested?.Invoke(v.Name); return; }
            _selectedVassal = v.Guid;
            Callable.From(() => ShowAllegiance(_allegianceData)).CallDeferred();
        };
        return row;
    }

    // ------------------------------------------------------------------ building blocks

    /// <summary>The left column's head: a name bold 17 gold and a muted line under it, centered.</summary>
    private static void Centred(Control page, string title, string line)
    {
        var name = MenuKit.Text(title, MenuKit.Gold, bold: true, size: 17);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.ClipText = true;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        Place(page, name, 0, 1, LeftWidth);
        var sub = MenuKit.Text(line, MenuKit.Muted);
        sub.HorizontalAlignment = HorizontalAlignment.Center;
        sub.ClipText = true;
        Place(page, sub, 0, 23, LeftWidth);
    }

    private static void Place(Control parent, Control child, float x, float y, float width = 0)
    {
        parent.AddChild(child);
        child.Position = new Vector2(x, y);
        // A wrapping label needs its width before it can say how tall it is (and grows with its text).
        if (child is Label { AutowrapMode: not TextServer.AutowrapMode.Off } && width > 0) child.CustomMinimumSize = new Vector2(width, 0);
        var min = child.GetCombinedMinimumSize();
        child.Size = new Vector2(width > 0 ? width : min.X, min.Y);
    }

    private static void Clear(Node n)
    {
        foreach (var child in n.GetChildren()) { n.RemoveChild(child); child.QueueFree(); }
    }

    private void Status(string text)
    {
        if (IsInstanceValid(_status)) _status.Text = text;
    }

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
