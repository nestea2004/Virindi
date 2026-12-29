using AcClient.Core.Automation.Combat;
using AcClient.Core.Automation.VTank.Loot;
using AcClient.Core.Messages;
using AcClient.Core.World.Inventory;

namespace AcClient.Core.Automation.VTank;

/// <summary>Serializes equipment changes through LifeTank and waits for the server after each action.</summary>
public sealed class EquipmentModule : BotModule<EquipmentSettings>
{
    public override MacroState State => MacroState.Equipment;
    public override int Priority => 75;
    public override bool RunsWhenStopped => true;
    public override bool WantsControl(BotContext ctx) => Pending;
    public bool Pending => _job != null;
    public string Status { get; private set; } = "";

    private sealed class Job(uint owner, string name, bool running, DateTime start)
    {
        public uint Owner => owner;
        public string Name => name;
        public bool Running => running;
        public DateTime Start => start;
        public VTankLootProfile? Profile;
        public List<GearItem>? Items;
        public DateTime Next;
        public string Action = "";
        public int Attempts;
    }
    private Job? _job;

    public override void Attach(BotContext ctx)
    {
        ctx.Engine.Loaded += () => _job = null;
        ctx.Engine.StateChanged += () =>
        {
            if (Pending && (ctx.Engine.Paused || _job!.Running != ctx.Engine.Running))
                Finish(ctx, "Gear change cancelled.");
        };
    }

    public IEnumerable<string> Profiles(BotContext ctx) => Settings.Sets.Select(s => s.Name)
        .Concat(GearProfiles.Files(ctx.Host, Settings.Folder).Select(path => Path.GetFileName(path)))
        .Order(StringComparer.OrdinalIgnoreCase);

    public string Command(BotContext ctx, string text)
    {
        try
        {
            var parts = text.Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
            string verb = parts[0].ToLowerInvariant();
            if (verb == "cancel") return Finish(ctx, "Gear change cancelled.");
            if (verb == "list") return Status = "Equipment profiles: " + string.Join(", ", Profiles(ctx));
            if (verb is not ("create" or "load" or "test") || (verb == "create" && parts.Length != 2))
                return Status = "Use /ub equip list, create NAME, test NAME, load NAME or cancel.";
            if (ctx.Host.PlayerGuid is not uint owner) return Status = "Log in before changing gear.";
            if (Pending) return Status = $"Already loading {_job!.Name}. Use /ub equip cancel first.";
            string name = parts.Length == 1 ? "default" : GearProfiles.Validate(parts[1].Trim('"'));
            var saved = Settings.Sets.FirstOrDefault(s => name.Equals(s.Name, StringComparison.OrdinalIgnoreCase));
            if (verb == "create")
            {
                var captured = ctx.Host.LootEquipped.Select(e => new GearItem(e.Item.Guid, e.Item.Name, e.Location)).ToList();
                GearProfiles.Check(ctx.Host, captured);
                if (saved is not null) Settings.Sets.Remove(saved);
                Settings.Sets.Add(new(name, captured));
                return Status = $"Saved {captured.Count} items to {name} in this LifeTank profile.";
            }
            var job = new Job(owner, name, ctx.Engine.Running, ctx.Now);
            if (saved is not null) job.Items = saved.Items;
            else
            {
                job.Profile = GearProfiles.Read(ctx.Host, Settings.Folder, name);
                job.Items = GearProfiles.Match(ctx.Host, job.Profile, out var identify);
                if (identify != null)
                {
                    if (verb == "test") return Status = $"Appraise {identify.Name} to preview {name}.";
                    job.Items = null;
                }
            }
            if (job.Items != null) GearProfiles.Check(ctx.Host, job.Items);
            if (verb == "test") return Status = $"{name}: " + string.Join(", ", job.Items!.Select(i => i.Name));
            if (ctx.Engine.Paused) return Status = "Resume LifeTank before loading gear.";
            _job = job;
            return Status = $"Loading {name}.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        {
            return Status = error.Message;
        }
    }

    public override void Background(BotContext ctx)
    {
        if (_job == null) return;
        if (ctx.Host.PlayerGuid != _job.Owner || ctx.Now - _job.Start > TimeSpan.FromSeconds(90))
            Finish(ctx, "Gear change expired or character changed.", true);
        else if (!ctx.Engine.Running) Tick(ctx); // An explicit chat or Profiles request while idle.
    }

    public override BotStatus Tick(BotContext ctx)
    {
        if (_job is not { } job) return BotStatus.Done;
        if (ctx.Busy || ctx.Now < job.Next) return BotStatus.Running;
        try
        {
            if (job.Items == null)
            {
                var items = GearProfiles.Match(ctx.Host, job.Profile!, out var identify);
                if (identify != null)
                    return Send(ctx, job, $"appraise {identify.Name} ({identify.Guid:X})", () => ctx.Host.Appraise(identify.Guid));
                job.Items = items;
            }
            GearProfiles.Check(ctx.Host, job.Items);
            var equipped = ctx.Host.LootEquipped;
            foreach (var pick in job.Items)
            {
                if (equipped.Any(e => e.Item.Guid == pick.Guid && e.Location == pick.Slot)) continue;
                if (CombatStances.ModeOf(ctx.Host.CombatStance) != CombatMode.NonCombat)
                    return Send(ctx, job, "enter peace mode", () => ctx.Host.SetCombatMode(CombatMode.NonCombat));
                var remove = WieldConflicts.For(pick.Guid, pick.Slot, equipped).FirstOrDefault()
                    ?? equipped.FirstOrDefault(e => e.Item.Guid == pick.Guid).Item;
                if (remove != null)
                {
                    if ((ctx.Host.VTankLootCharacter?.MainPackFreeSlots ?? ctx.Host.LootFreeSlots) < 1)
                        throw new FormatException("Free a main pack slot before changing gear.");
                    return Send(ctx, job, $"stow {remove.Name} ({remove.Guid:X})", () => ctx.Host.MoveItem(remove.Guid, job.Owner));
                }
                return Send(ctx, job, $"equip {pick.Name} ({pick.Guid:X})", () => ctx.Host.Wield(pick.Guid, pick.Slot));
            }
            if (ctx.TryModule<CombatModule>()?.Settings is { } combat)
                foreach (var item in job.Items)
                    switch (item.Slot)
                    {
                        case EquipMask.MeleeWeapon or EquipMask.TwoHanded: combat.WeaponGuid = item.Guid; break;
                        case EquipMask.Shield: combat.ShieldGuid = item.Guid; break;
                        case EquipMask.Held: combat.WandGuid = item.Guid; break;
                        case EquipMask.MissileWeapon: combat.BowGuid = item.Guid; break;
                        case EquipMask.MissileAmmo: combat.Arrows = item.Name; break;
                    }
            Finish(ctx, $"Equipped {job.Name} ({job.Items.Count} items).");
            return BotStatus.Done;
        }
        catch (Exception error)
        {
            Finish(ctx, $"Stopped changing gear. {error.Message}", true);
            return BotStatus.Failed;
        }
    }

    private static BotStatus Send(BotContext ctx, Job job, string action, Action issue)
    {
        if (action != job.Action) { job.Action = action; job.Attempts = 0; }
        if (++job.Attempts > 3) throw new FormatException($"Server did not confirm {action}.");
        issue();
        job.Next = ctx.Now.AddMilliseconds(750);
        ctx.Wait(TimeSpan.FromMilliseconds(250));
        return BotStatus.Running;
    }

    private string Finish(BotContext ctx, string message, bool error = false)
    {
        _job = null;
        ctx.Log(this, message, error ? BotLogLevel.Warning : BotLogLevel.Action);
        return Status = message;
    }
}
