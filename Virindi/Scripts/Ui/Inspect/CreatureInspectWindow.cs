using AcClient.Core.World.Appraisal;
using Godot;

namespace Virindi.Ui.Inspect;

/// <summary>
/// The examine window for people and creatures (AC++'s examine, player and creature): the name in
/// the title bar; under it what they are (gender and heritage or creature kind, PK status) centred
/// at the left and the level boxed at the right ("Character Level", bold 28 gold, in a 1px ring),
/// ruled off with the title bar's foot line; then the attributes and vitals as rows (when the
/// appraisal succeeded), for players their allegiance (its name as a heading, Monarch, Patron,
/// Rank), fellowship and what else they share; for NPCs and monsters their description.
/// </summary>
public partial class CreatureInspectWindow : ExamineWindow
{
    public uint Shown { get; private set; }

    /// <summary>Shows a creature or player appraisal. <paramref name="titleName"/> names character titles.</summary>
    public void Show(ItemAppraisal a, string name, bool player, Func<uint, string>? titleName = null)
    {
        Shown = a.Guid;
        Begin();
        Title = name;

        var lines = new List<string>();
        string kind = CreatureSheet.Subtitle(a, player);
        if (CreatureSheet.Level(a) is int lv and > 0 && kind.StartsWith($"Level {lv}")) kind = kind[$"Level {lv}".Length..].Trim();
        if (kind != "") lines.Add(kind);
        if (player) lines.Add(CreatureSheet.PkStatus(a.Int(CreatureSheet.Ids.PlayerKillerStatus)) ?? "Non-Player Killer");
        if (!a.Success) lines.Add("Appraisal failed");
        Body.AddChild(new Head(lines, CreatureSheet.Level(a), player ? "Character Level" : "Level"));
        FootLine(0, 11);

        if (a.Creature?.Attributes is { Length: >= 10 } at)
        {
            string[] order = { "Strength", "Endurance", "Coordination", "Quickness", "Focus", "Self" };
            foreach (string attribute in order)
                Row(attribute, at[Array.IndexOf(CreatureSheet.AttributeNames, attribute)].ToString());
        }
        if (a.Creature is { MaxHealth: > 0 } c)
            Row("Health", $"{c.Health}/{c.MaxHealth} ({Math.Round(100.0 * c.Health / c.MaxHealth)}%)");
        if (a.Creature?.Attributes is { Length: >= 10 } v)
        {
            Row("Stamina", $"{v[6]}/{v[8]}");
            Row("Mana", $"{v[7]}/{v[9]}");
        }

        var ratings = CreatureSheet.Ratings(a);
        if (ratings.Count > 0)
        {
            Heading("Ratings");
            foreach (var (label, value) in ratings) Row(label, value.ToString("+0;-0"));
        }

        if (player)
        {
            var allegiance = CreatureSheet.Allegiance(a, name);
            string heading = allegiance.FirstOrDefault(r => r.Label == "Allegiance").Value is { Length: > 0 } n && n != "None" ? n : "Allegiance";
            Heading(heading);
            foreach (var (label, value) in allegiance.Where(r => r.Label != "Allegiance" || r.Value == "None"))
                Row(label, value, label is "Monarch" or "Patron" ? Acpp.Ink : value == "None" ? Acpp.Muted : null);
            string? fellowship = a.String(CreatureSheet.Ids.Fellowship);
            Row("Fellowship", CreatureSheet.Fellowship(a), fellowship is null ? Acpp.Muted : Acpp.Ink);
            var details = CreatureSheet.Details(a, titleName);
            if (details.Count > 0)
            {
                Gap(8);
                foreach (var (label, value) in details)
                    Row(label == "Played" ? "Time in Dereth" : label, value, label is "Played" or "Title" or "Born" ? Acpp.Ink : null);
            }
        }
        else if (CreatureSheet.Description(a) is { } description)
        {
            Gap(8);
            Paragraph(description);
        }

        Visible = true;
    }

    /// <summary>What they are, centred in 210 at the left on lines 21 apart; the level in its ring at the right.</summary>
    private sealed partial class Head : Control
    {
        private readonly int? _level;
        private readonly string _caption;

        public Head(List<string> lines, int? level, string caption)
        {
            _level = level;
            _caption = caption;
            MouseFilter = MouseFilterEnum.Ignore;
            CustomMinimumSize = new Vector2(TextWidth, 93);
            float top = 21 + (3 - Math.Min(lines.Count, 3)) * 10.5f;
            for (int i = 0; i < lines.Count && i < 3; i++)
                AddChild(Acpp.Text(lines[i], 15, Acpp.Ink, rect: new Rect2(0, top + 21 * i, 210, 17), align: HorizontalAlignment.Center, ellipsis: true));
        }

        public override void _Draw()
        {
            if (_level is not int level || level <= 0) return;
            var ring = new Rect2(208, 16, 114, 69);
            DrawRect(new Rect2(ring.Position, ring.Size.X, 1), Acpp.ThinLine);
            DrawRect(new Rect2(ring.Position.X, ring.End.Y - 1, ring.Size.X, 1), Acpp.ThinLine);
            DrawRect(new Rect2(ring.Position, 1, ring.Size.Y), Acpp.ThinLine);
            DrawRect(new Rect2(ring.End.X - 1, ring.Position.Y, 1, ring.Size.Y), Acpp.ThinLine);
            Acpp.DrawText(this, _caption, new Rect2(208, 28, 114, 14), 13, Acpp.Muted, align: HorizontalAlignment.Center);
            Acpp.DrawText(this, level.ToString(), new Rect2(208, 43, 114, 31), 28, Acpp.Gold, true, HorizontalAlignment.Center);
        }
    }
}
