using AcClient.Core.World.Combat;

namespace AcClient.Core.Automation.MagTools.Macros;

public sealed class LogOutOnDeathSettings
{
    public bool Enabled { get; set; }
}

/// <summary>
/// Logs out to character select when the character dies, macro running or not (after
/// Mag-Tools by Mag-nus). LifeTank's own "log out on death" (Safety) only counts deaths while
/// the macro runs; when that has already logged out for this death, this leaves it to it.
/// </summary>
public sealed class LogOutOnDeathModule : MagToolsFeature<LogOutOnDeathSettings>, IMagToolsSwitch
{
    public string SwitchGroup => "Macros";
    public string SwitchLabel => "Log out on death";
    public string SwitchHelp => "Log out to character select when you die, macro on or off";
    public bool SwitchOn { get => Settings.Enabled; set => Settings.Enabled = value; }

    public override string Name => "MagLogOutOnDeath";

    public override void Attach(BotContext ctx)
    {
        ctx.Host.CombatNotice += n =>
        {
            if (n.Kind != CombatNoticeKind.YouDied || !Settings.Enabled) return;
            // LifeTank's safety check may already have asked to log out for this death.
            if (ctx.Host.SocialLoggingOut) return;
            ctx.Log(this, "You died: logging out", BotLogLevel.Warning);
            ctx.Host.SocialLogOut("Died (Mag-Tools: log out on death)");
        };
    }
}
