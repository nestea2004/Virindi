using AcClient.Core.Messages;
using Godot;

namespace Virindi.Ui.CharGen;

/// <summary>
/// The creation screen offline ("--chargen-preview [Page] [Heritage] [Female] [Random] [Name]"):
/// real dats, no server. Create pretends to succeed (or "Taken" pretends the name is in use).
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
        return new CharGenScreen(main, draft, async request =>
        {
            await Task.Delay(400);
            return new CharacterCreateResponse(taken ? CharacterCreateResult.NameInUse : CharacterCreateResult.Ok, 0x50000001, request.Name);
        }, () => GD.Print("Back"), page, grabFocus: false);
    }
}
