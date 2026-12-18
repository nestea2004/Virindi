namespace AcClient.Core.Automation.MagTools;

/// <summary>
/// A Mag-Tools feature (trackers, helpers, chat commands): a module of the bot engine that
/// runs all the time, macro on or off, and never takes control from the macro. Settings are
/// saved in the character's profile like LifeTank's. The engine finds subclasses by reflection,
/// so a feature is just a new file; its page in the Mag-Tools window is a
/// <c>Virindi.Ui.MagTools.MagToolsPage</c> subclass.
/// </summary>
public abstract class MagToolsFeature<TSettings> : BotModule<TSettings> where TSettings : class, new()
{
    public override MacroState State => MacroState.Idle;
    public override int Priority => 0;
    public override bool RunsWhenStopped => true;
    public override bool WantsControl(BotContext ctx) => false;
}
