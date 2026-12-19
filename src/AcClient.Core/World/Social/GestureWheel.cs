namespace AcClient.Core.World.Social;

/// <summary>One gesture on the wheel: the name under it and its motion command.</summary>
public sealed record GestureChoice(string Name, uint Motion);

/// <summary>One turn of the wheel: gestures that belong together.</summary>
public sealed record GesturePage(string Title, IReadOnlyList<GestureChoice> Choices);

/// <summary>
/// What the gesture wheel shows and which slice the pointer is on. Slices run clockwise with the
/// first one centred at the top; offsets are in pixels from the wheel's centre, y down.
/// </summary>
public static class GestureWheel
{
    /// <summary>Every standard emote once (<see cref="GameCommands.Gestures"/> also holds second names), by kind.</summary>
    public static readonly IReadOnlyList<GesturePage> Pages =
    [
        Page("Greetings", ("Wave", "wave"), ("Wave high", "wavehigh"), ("Wave low", "wavelow"), ("Bow", "bowdeep"), ("Salute", "salute"),
            ("Nod", "nod"), ("Beckon", "beckon"), ("Blow a kiss", "blowkiss"), ("Be seeing you", "beseeingyou"), ("Helper", "helper")),
        Page("Reactions", ("Laugh", "laugh"), ("Hearty laugh", "heartylaugh"), ("Cheer", "cheer"), ("Clap", "clap"), ("Shrug", "shrug"),
            ("Shake head", "shakehead"), ("Scratch head", "scratchhead"), ("Smack head", "smackhead"), ("Woah", "woah"), ("Cringe", "cringe"), ("Cry", "cry")),
        Page("Attitude", ("Point", "point"), ("Shake fist", "shakefist"), ("Mock", "mock"), ("Akimbo", "akimbo"), ("Tap foot", "tapfoot"),
            ("Shoo", "shoo"), ("Spit", "spit"), ("Slouch", "slouch"), ("Yawn", "yawn")),
        Page("Acting", ("Kneel", "kneel"), ("Pray", "pray"), ("Plead", "plead"), ("Surrender", "surrender"), ("Eat", "eat"), ("Drink", "drink"),
            ("Shiver", "shiver"), ("Warm hands", "warmhands"), ("Winded", "winded"), ("Teapot", "teapot"), ("YMCA", "ymca")),
    ];

    private static GesturePage Page(string title, params (string Name, string Gesture)[] gestures) =>
        new(title, gestures.Select(g => new GestureChoice(g.Name, GameCommands.Gestures[g.Gesture])).ToList());

    /// <summary>The page <paramref name="steps"/> on from <paramref name="page"/>, going round at the ends.</summary>
    public static int Turn(int page, int steps) => ((page + steps) % Pages.Count + Pages.Count) % Pages.Count;

    /// <summary>The slice under a pointer, or null inside the hub (<paramref name="inner"/>) or beyond <paramref name="outer"/>.</summary>
    public static int? SliceAt(float x, float y, int count, float inner, float outer = float.PositiveInfinity)
    {
        if (count <= 0) return null;
        float distance = MathF.Sqrt(x * x + y * y);
        if (distance < inner || distance > outer || distance == 0) return null;
        float turn = MathF.Atan2(x, -y) / MathF.Tau; // clockwise from the top, -0.5 to 0.5
        if (turn < 0) turn += 1;
        return (int)MathF.Floor(turn * count + 0.5f) % count;
    }

    /// <summary>The way from the centre to the middle of a slice, as a unit offset (y down).</summary>
    public static (float X, float Y) Direction(int slice, int count)
    {
        float angle = MathF.Tau * slice / Math.Max(1, count);
        return (MathF.Sin(angle), -MathF.Cos(angle));
    }
}
