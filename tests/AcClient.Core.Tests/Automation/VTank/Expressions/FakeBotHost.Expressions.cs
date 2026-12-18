using AcClient.Core.World.Character;
using AcClient.Core.World.Quests;

namespace AcClient.Core.Tests.Automation;

/// <summary>The meta expressions' part of the fake game.</summary>
public sealed partial class FakeBotHost
{
    public CharacterStats ExprCharacter { get; } = new();
    public IReadOnlyDictionary<uint, SkillInfo>? ExprSkills { get; set; }
    public uint? ExprSelected { get; set; }
    public bool ExprSelect(uint guid) { ExprSelected = guid; Sent.Add($"Select {guid:X}"); return true; }
    public uint? ExprOpenContainer { get; set; }
    public QuestLog? ExprQuests { get; set; }
    public string ExprWorldName { get; set; } = "Test World";
    public double ExprServerTime { get; set; } = double.NaN;
    /// <summary>Whether typed commands are taken (recorded as "Command ...").</summary>
    public bool TakeCommands { get; set; } = true;
    public bool ExprCommand(string text)
    {
        if (!TakeCommands) return false;
        Sent.Add($"Command {text}");
        return true;
    }
}
