using AcClient.Core.Messages;
using Godot;

namespace Virindi.Ui.CharGen;

/// <summary>
/// The creation screen offline ("--chargen-preview [Page] [Heritage] [Female] [Random] [Name]"):
/// real dats, no server. Create pretends to succeed (or "Taken" pretends the name is in use).
/// "--shot file.png" saves a picture and quits; with "--lower n" it first clicks the first
/// skill's "-" n times.
/// </summary>
public static class CharGenPreview
{
    public static Node Create(Main main, string[] args)
    {
        var draft = CharGenScreen.NewDraft(main, out string? problem) ?? throw new InvalidOperationException(problem);
        var page = CharGenScreen.Page.Appearance;
        foreach (var a in args)
        {
            if (int.TryParse(a, out int t)) draft.ApplyTemplate(t);
            else if (Enum.TryParse<CharGenScreen.Page>(a, true, out var p)) page = p;
            else if (draft.Heritages.FirstOrDefault(h => h.Name.Equals(a, StringComparison.OrdinalIgnoreCase)) is { } h) draft.SetHeritage(h);
            else if (a.Equals("Female", StringComparison.OrdinalIgnoreCase) && draft.Heritage.Genders.Count > 1) draft.SetGender(draft.Heritage.Genders[1]);
            else if (a.Equals("Random", StringComparison.OrdinalIgnoreCase)) draft.RandomizeLook();
            else if (!a.Equals("Taken", StringComparison.OrdinalIgnoreCase)) draft.Name = a;
        }
        bool taken = args.Any(a => a.Equals("Taken", StringComparison.OrdinalIgnoreCase));
        var screen = new CharGenScreen(main, draft, async request =>
        {
            await Task.Delay(400);
            return new CharacterCreateResponse(taken ? CharacterCreateResult.NameInUse : CharacterCreateResult.Ok, 0x50000001, request.Name);
        }, () => GD.Print("Back"), page, grabFocus: false);
        var all = OS.GetCmdlineUserArgs();
        if (Array.IndexOf(all, "--shot") is >= 0 and var shot && shot + 1 < all.Length)
            screen.Ready += () => Shoot(screen, all[shot + 1], Array.IndexOf(all, "--lower") is >= 0 and var l && l + 1 < all.Length ? int.Parse(all[l + 1]) : 0);
        return screen;
    }

    private static async void Shoot(Node screen, string file, int lower)
    {
        async Task Wait(double s) => await screen.ToSignal(screen.GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        await Wait(3);
        for (int i = 0; i < lower; i++)
        {
            if (screen.FindChildren("*", nameof(Button), owned: false).OfType<Button>().FirstOrDefault(b => b is { Text: "-", Disabled: false } && b.IsVisibleInTree()) is not { } minus) break;
            var at = minus.GetGlobalTransformWithCanvas() * (minus.Size / 2);
            foreach (bool down in new[] { true, false })
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = down, Position = at, GlobalPosition = at });
            await Wait(0.5);
        }
        GD.Print($"chargen shot: {screen.GetViewport().GetTexture().GetImage().SavePng(file)}");
        screen.GetTree().Quit();
    }
}
