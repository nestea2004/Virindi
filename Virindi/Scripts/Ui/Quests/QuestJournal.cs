using AcClient.Core.Messages;
using AcClient.Core.Session;
using AcClient.Core.World.Map;
using AcClient.Core.World.Quests;
using Godot;
using FileAccess = Godot.FileAccess;

namespace Virindi.Ui.Quests;

/// <summary>
/// Keeps the character's <see cref="QuestLog"/>: loads and saves it (one file per character under
/// user://quests), records what NPCs say, and refreshes it from the server's <c>@myquests</c>
/// a few seconds after entering the world, after an NPC talks to you, and when the window opens.
/// Everything runs on the main thread (chat lines are posted there first).
/// </summary>
public partial class QuestJournal : Node
{
    private const double LoginDelay = 6, AfterSpeechDelay = 2.5, MinGap = 8;

    private readonly GameClient _client;
    private string? _file;
    private double _refreshIn = -1, _saveIn = -1, _sinceRefresh = 999, _tick;

    public QuestJournal(GameClient client)
    {
        _client = client;
        Name = "QuestJournal";
        Log.Changed += OnLogChanged;
        LoadWords();
    }

    /// <summary>
    /// The word lists for reading run-together quest flags (user://quest-words.txt and
    /// user://quest-names.txt, built by tools/quest-words.py from a data package the player has),
    /// read in the background. Without them, flags read as they always did.
    /// </summary>
    public static void LoadWords()
    {
        if (QuestWords.Loaded) return;
        string words = ProjectSettings.GlobalizePath("user://quest-words.txt");
        string names = ProjectSettings.GlobalizePath("user://quest-names.txt");
        if (!System.IO.File.Exists(words)) return;
        Task.Run(() =>
        {
            try { QuestWords.Load(System.IO.File.ReadAllText(words), System.IO.File.Exists(names) ? System.IO.File.ReadAllText(names) : null); }
            catch (System.IO.IOException e) { GD.PushWarning($"Quest words not read: {e.Message}"); }
        });
    }

    private bool _wordsShown;

    private static volatile QuestCatalog? _catalog;
    private static int _catalogLoading;

    /// <summary>
    /// The quest list (Assets/quests/quests.csv, after Oracle of Dereth), read in the background the
    /// first time it is asked for; null until it has been read.
    /// </summary>
    public static QuestCatalog? Catalog
    {
        get
        {
            if (_catalog is null && Interlocked.Exchange(ref _catalogLoading, 1) == 0)
            {
                string text;
                using (var f = FileAccess.Open("res://Assets/quests/quests.csv", FileAccess.ModeFlags.Read)) text = f?.GetAsText() ?? "";
                Task.Run(() => _catalog = QuestCatalog.Parse(text));
            }
            return _catalog;
        }
    }

    public QuestLog Log { get; private set; } = new();

    /// <summary>The contracts the character holds, by id, as the server last sent them.</summary>
    public IReadOnlyDictionary<uint, HeldContract> HeldContracts => _client.Contracts.All;
    private IReadOnlyDictionary<uint, HeldContract>? _contractsSeen;

    /// <summary>What the game files say about each contract (set by the world screen).</summary>
    public IReadOnlyDictionary<uint, AcClient.Core.Dat.ContractInfo> ContractInfos { get; set; } = new Dictionary<uint, AcClient.Core.Dat.ContractInfo>();

    /// <summary>Gives a contract up; the server answers by taking it off the list.</summary>
    public void Abandon(uint contract) => _client.SendAction(seq => ContractBook.Abandon(seq, contract));

    /// <summary>The log changed, or was replaced by the character's saved one.</summary>
    public event Action? Changed;

    /// <summary>
    /// Reads a chat line (on the main thread). Returns true when the chat should not show it: a
    /// quest stamp the player didn't ask to see (see <see cref="Stamps"/>).
    /// </summary>
    public bool Offer(ChatLine line)
    {
        var now = DateTimeOffset.Now;
        if (line.Type is ChatMessageType.Tell or ChatMessageType.Speech or ChatMessageType.Emote
            && line.SenderGuid is { } from && IsNpc(from, out string? place))
        {
            Log.RecordSpeech(line.Sender, line.Text, place, now);
            ScheduleRefresh(AfterSpeechDelay); // a talking NPC may have just given (or finished) a quest
        }
        bool ours = Log.Offer(line, now);
        // Note a /myquests list's lines for UbNotice: shown when the lines are; else plugins alone
        // are told (metas wait for it).
        if (line.Type is ChatMessageType.Broadcast or ChatMessageType.System
            && (QuestLog.IsStampLine(line.Text) || line.Text.Contains("Quest list is empty")))
        {
            _ubQuiet = 0;
            bool hide = Stamps.Hides(ours, GameSettings.Current.ShowQuestStamps, now);
            _ubShown |= !hide;
            return hide;
        }
        return ours;
    }

    /// <summary>UtilityBelt's line once a /myquests list has all arrived; metas written for UB wait for it.</summary>
    public const string UbNotice = "[UB] Quest data updated";

    /// <summary>
    /// A /myquests list has finished arriving (a second with no more of it): say <see cref="UbNotice"/>,
    /// as UtilityBelt does. True: show it in chat (the stamps were shown); false: tell plugins only.
    /// </summary>
    public event Action<bool>? QuestListArrived;

    /// <summary>Which quest stamp lines chat shows; the chat box tells it what the player types.</summary>
    public QuestStampFilter Stamps { get; } = new();

    private double _ubQuiet = -1;
    private bool _ubShown;

    /// <summary>Asks the server for the quest list now (unless it was asked a moment ago).</summary>
    public void Refresh()
    {
        if (_client.Stage == ClientStage.Disconnected || _client.PlayerGuid is null || _sinceRefresh < MinGap || Log.Refreshing) return;
        _sinceRefresh = 0;
        _refreshIn = -1;
        Log.BeginRefresh(DateTimeOffset.Now);
        _client.Say(QuestLog.RefreshCommand);
    }

    /// <summary>Refreshes in <paramref name="seconds"/> (sooner if one is already due).</summary>
    public void ScheduleRefresh(double seconds) =>
        _refreshIn = _refreshIn < 0 ? seconds : Math.Min(_refreshIn, seconds);

    public override void _Process(double delta)
    {
        using var watch = FrameWatch.Time("quests");
        if (!_wordsShown && QuestWords.Loaded)
        {
            _wordsShown = true;
            QuestWords.Describe(Log.Quests.Select(q => q.Message));
            Changed?.Invoke(); // the titles read better now
        }
        if (!ReferenceEquals(_contractsSeen, HeldContracts)) // the book is filled on the network thread
        {
            _contractsSeen = HeldContracts;
            Changed?.Invoke();
        }
        _sinceRefresh += delta;
        if (_ubQuiet >= 0 && (_ubQuiet += delta) >= 1.0)
        {
            _ubQuiet = -1;
            QuestListArrived?.Invoke(_ubShown);
            _ubShown = false;
        }
        if (_file is null) TryLoad();
        if (_refreshIn >= 0 && (_refreshIn -= delta) < 0) Refresh();
        if (_saveIn >= 0 && (_saveIn -= delta) < 0) Save();
        if ((_tick -= delta) <= 0)
        {
            _tick = 0.5;
            Log.Tick(DateTimeOffset.Now);
        }
    }

    public override void _ExitTree() => Save();

    /// <summary>Once the character's name is known: its saved journal, then a first refresh.</summary>
    private void TryLoad()
    {
        if (_client.PlayerGuid is not { } me || !_client.Objects.TryGetValue(me, out var self) || string.IsNullOrEmpty(self.Name)) return;
        string safe = string.Concat(self.Name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
        _file = $"user://quests/{safe}.json";
        string? json = null;
        if (FileAccess.FileExists(_file))
            using (var f = FileAccess.Open(_file, FileAccess.ModeFlags.Read)) json = f?.GetAsText();
        Log.Changed -= OnLogChanged;
        Log = QuestLog.FromJson(json);
        Log.Changed += OnLogChanged;
        QuestWords.Describe(Log.Quests.Select(q => q.Message));
        Changed?.Invoke();
        ScheduleRefresh(LoginDelay);
    }

    private void OnLogChanged()
    {
        _saveIn = 2;
        Changed?.Invoke();
    }

    private void Save()
    {
        _saveIn = -1;
        QuestWords.Describe(Log.Quests.Select(q => q.Message)); // descriptions the last refresh brought
        if (_file is null) return;
        DirAccess.MakeDirRecursiveAbsolute("user://quests");
        using var f = FileAccess.Open(_file, FileAccess.ModeFlags.Write);
        f?.StoreString(Log.ToJson());
    }

    /// <summary>Whether the speaker is an NPC (not a player), and where they stand.</summary>
    private bool IsNpc(uint guid, out string? place)
    {
        place = null;
        try
        {
            if (guid == _client.PlayerGuid || !_client.Objects.TryGetValue(guid, out var o) || o.IsPlayer) return false;
            // A monster's taunts and emotes aren't quest talk: each asked for the quest list again,
            // every 8 s through a fight (2026-12-24).
            if (AcClient.Core.Automation.Combat.Targeting.IsMonster(o, _client.PlayerGuid)) return false;
            place = PlaceOf(o.Position ?? (_client.PlayerGuid is { } me && _client.Objects.TryGetValue(me, out var self) ? self.Position : null));
            return true;
        }
        catch (InvalidOperationException) { return false; } // the object table changed under us (network thread)
    }

    /// <summary>A town name, else map coordinates ("12.3N, 45.6E"), for where something happened.</summary>
    public static string? PlaceOf(AcClient.Core.World.Position? position)
    {
        if (position is not { } p) return null;
        var g = p.Global;
        return Towns.Near(g.X, g.Y)?.Name ?? MapCoordinates.FromGlobal(g).ToString();
    }
}
