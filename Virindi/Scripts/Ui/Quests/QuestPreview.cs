using AcClient.Core.Messages;
using AcClient.Core.World.Quests;
using Godot;

namespace Virindi.Ui.Quests;

/// <summary>Development aid (<c>--quests-preview [conversation]</c>): the quest log and tracker with sample quests, no login.</summary>
public partial class QuestPreview : Control
{
    private readonly bool _conversation;

    public QuestPreview(bool conversation) => _conversation = conversation;

    public override void _Ready()
    {
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(new ColorRect { Color = new Color(0.16f, 0.2f, 0.15f) }.With(r => r.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect)));
        var theme = new Control { Theme = Palette.CreateTheme() };
        theme.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(theme);

        if (OS.GetCmdlineUserArgs().Contains("words") && System.IO.File.Exists(ProjectSettings.GlobalizePath("user://quest-words.txt")))
            QuestWords.Load(System.IO.File.ReadAllText(ProjectSettings.GlobalizePath("user://quest-words.txt")), System.IO.File.ReadAllText(ProjectSettings.GlobalizePath("user://quest-names.txt")));
        var now = DateTimeOffset.Now;
        var log = new QuestLog();
        string Ace(string name, int solves, DateTimeOffset? last, string message, int max, int delta) =>
            $"{name} - {solves} solves ({last?.ToUnixTimeSeconds() ?? 0})\"{message}\" {max} {delta}";
        log.BeginRefresh(now.AddDays(-2));
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("academyexittoken", 1, now.AddDays(-2), "", 1, 0)), now.AddDays(-2));
        log.Tick(now.AddDays(-2).AddSeconds(5));
        log.RecordSpeech("Arwic Town Crier", "Hear ye! Bloody pillagers have been raiding the farms to the south. The Captain pays well for every head.", "Arwic", now.AddMinutes(-50));
        log.RecordSpeech("Arwic Town Crier", "Bring proof to Captain Rodrick by the gate.", "Arwic", now.AddMinutes(-49));
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("arwicpillagerbounty", 3, now.AddMinutes(-20), "Arwic pillager bounty", -1, 3600)), now.AddMinutes(-48));
        log.RecordSpeech("Ella Phenwick", "If you find my locket in the old mine, I will see you rewarded.", "Arwic", now.AddMinutes(-30));
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("ellalocket", 0, null, "", 1, 0)), now.AddMinutes(-29));
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("pathwardenfinished", 1, now.AddDays(-2), "Pathwarden armor turned in", 1, 0)), now);
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("glendenwoodkill_0602", 7, now.AddHours(-5), "", -1, 72000)), now);
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("efllcentermanafieldused", 0, null, "Used Aligned Mana Stone in EF Lower Level Center Aetheria Mana Field", 1, 0)), now);
        log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace("sanamarunbiddendoor", 1, now.AddHours(-3), "The Unbidden Door, Sanamar - repeatable every 20 hours.", -1, 72000)), now);
        foreach (var realm in new[] { "torment", "torment-iii" })
        {
            log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace($"difficulty-{realm}:fachubcolierportal_flag", 1, now.AddDays(-1), "Player is flagged to use the Colier portal", 1, 0)), now);
            log.Offer(new ChatLine(ChatMessageType.Broadcast, "", Ace($"difficulty-{realm}:lugianassaultstarted_0913", 1, now.AddHours(-2), "quest timer", -1, 72000)), now);
        }
        log.Tick(now.AddSeconds(5));
        log.SetTracked("arwicpillagerbounty", true);
        log.SetTracked("ellalocket", true);

        var args0 = OS.GetCmdlineUserArgs();
        var window = new QuestLogWindow(null) { PreviewLog = log, Visible = true, Position = new Vector2(80, 60) };
        // Sample contracts in each stage, described by the game files.
        if (args0.Contains("contracts"))
        {
            var portal = System.IO.Path.Combine(Settings.Load().AcFolder, "client_portal.dat");
            if (System.IO.File.Exists(portal)) window.PreviewContractInfos = AcClient.Core.Dat.ContractTable.Load(new AcClient.Core.Dat.DatDatabase(portal));
            window.PreviewContracts = new[]
            {
                new HeldContract(57, HeldContract.ProgressCounter + 12, null, null), new HeldContract(50, HeldContract.ProgressCounter + 20, null, null),
                new HeldContract(1, HeldContract.Available, null, null), new HeldContract(41, HeldContract.InProgress, now.AddHours(3), null),
                new HeldContract(211, HeldContract.DoneOrPendingRepeat, null, now.AddHours(19)), new HeldContract(239, HeldContract.DoneOrPendingRepeat, null, null),
                new HeldContract(85, HeldContract.ProgressCounter + 7, null, null),
            }.ToDictionary(c => c.Id);
            log.SetContractTracked(57, true);
            log.SetContractTracked(50, true);
        }
        theme.AddChild(window);
        if (_conversation) window.CallDeferred(nameof(QuestLogWindow.ShowSpeaker), "Arwic Town Crier");
        else window.CallDeferred(nameof(QuestLogWindow.Select), "arwicpillagerbounty");
        var tracker = new QuestTracker(null) { PreviewLog = log, Position = new Vector2(1300, 300), PreviewContracts = window.PreviewContracts, PreviewContractInfos = window.PreviewContractInfos };
        theme.AddChild(tracker);
        var args = OS.GetCmdlineUserArgs();
        if (args.Contains("contracts")) window.CallDeferred(nameof(QuestLogWindow.SelectContract), args.Contains("dungeon") ? 50u : 57u);
        if (args.Contains("end")) // the bottom of the page
            GetTree().CreateTimer(1).Timeout += () => { foreach (var s in window.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>()) s.ScrollVertical = 9999; };
        if (args.Contains("done")) window.CallDeferred(nameof(QuestLogWindow.ShowTab), "Done");
        if (args.Contains("available"))
        {
            _ = QuestJournal.Catalog; // starts reading the list
            GetTree().CreateTimer(1.0).Timeout += () => window.SelectOffer("Death's Allure");
        }
        if (args.Contains("realm")) window.CallDeferred(nameof(QuestLogWindow.Select), "difficulty-torment:lugianassaultstarted_0913");
        if (args.Contains("aetheria")) window.CallDeferred(nameof(QuestLogWindow.Select), "efllcentermanafieldused");
        // "--shot file.png": save a frame once the window has laid out, and quit.
        if (Array.IndexOf(args, "--shot") is >= 0 and var shot && shot + 1 < args.Length)
        {
            string file = args[shot + 1];
            GetTree().CreateTimer(2.0).Timeout += () => { GetViewport().GetTexture().GetImage().SavePng(file); GetTree().Quit(); };
        }
    }
}

internal static class NodeExtensions
{
    public static T With<T>(this T node, Action<T> setup) where T : Node { setup(node); return node; }
}
