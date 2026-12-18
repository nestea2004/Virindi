using AcClient.Core.Dat.CharGen;
using AcClient.Core.Net;

namespace AcClient.Core.Messages;

/// <summary>How far a skill is raised at creation (SkillAdvancementClass).</summary>
public enum SkillAdvancement : uint { Inactive = 0, Untrained = 1, Trained = 2, Specialized = 3 }

/// <summary>Everything CharacterCreate (0xF656) sends: heritage, gender, look, profession, attributes, skills, name, town.</summary>
public sealed record CharacterCreateRequest
{
    /// <summary>ACE insists on exactly this many skill entries (ids 0..54).</summary>
    public const int SkillCount = 55;

    public uint Heritage { get; init; }
    public uint Gender { get; init; }
    public CharGenAppearance Appearance { get; init; } = new();
    public int Template { get; init; }
    public uint Strength { get; init; }
    public uint Endurance { get; init; }
    public uint Coordination { get; init; }
    public uint Quickness { get; init; }
    public uint Focus { get; init; }
    public uint Self { get; init; }
    public int Slot { get; init; }
    public uint ClassId { get; init; }
    /// <summary>One entry per skill id 0..54.</summary>
    public IReadOnlyList<SkillAdvancement> Skills { get; init; } = new SkillAdvancement[SkillCount];
    public string Name { get; init; } = "";
    public uint StartArea { get; init; }
}

/// <summary>CharacterGenerationVerificationResponse: the server's verdict on a new character.</summary>
public enum CharacterCreateResult : uint
{
    Undefined = 0, Ok = 1, Pending = 2, NameInUse = 3, NameBanned = 4, Corrupt = 5, DatabaseDown = 6, AdminPrivilegeDenied = 7,
}

public sealed record CharacterCreateResponse(CharacterCreateResult Result, uint Guid, string Name)
{
    public bool Ok => Result == CharacterCreateResult.Ok;

    /// <summary>A CharacterError code, when the server answered with one instead.</summary>
    public uint Error { get; init; }

    public string Describe() => Result switch
    {
        CharacterCreateResult.Ok => $"{Name} was created.",
        CharacterCreateResult.NameInUse => "That name is already taken.",
        CharacterCreateResult.NameBanned => "That name is not allowed.",
        CharacterCreateResult.Corrupt => "The server refused this character (it did not pass its checks).",
        CharacterCreateResult.DatabaseDown => "The server's character database is unavailable. Try again later.",
        CharacterCreateResult.AdminPrivilegeDenied => "That requires admin rights.",
        _ when Error != 0 => $"The server could not create the character (error 0x{Error:X4}).",
        _ => $"The server could not create the character ({Result}).",
    };
}

public static class CharacterCreation
{
    public const Opcode CreateOpcode = (Opcode)0xF656;
    public const Opcode ResponseOpcode = (Opcode)0xF643;

    /// <summary>
    /// CharacterCreate: account (String16L), 1, heritage, gender, 14 appearance uints, 6 hue
    /// doubles, template, the six attributes, slot, class, skill count + one advancement each,
    /// name (String16L), start area, isAdmin, isEnvoy, validation.
    /// </summary>
    public static GameMessage Build(string account, CharacterCreateRequest c)
    {
        var w = new PacketWriter();
        w.WriteString16L(account);
        w.Write(1u);
        w.Write(c.Heritage).Write(c.Gender);
        var a = c.Appearance;
        w.Write(a.Eyes).Write(a.Nose).Write(a.Mouth).Write(a.HairColor).Write(a.EyeColor).Write(a.HairStyle)
         .Write(a.HeadgearStyle).Write(a.HeadgearColor).Write(a.ShirtStyle).Write(a.ShirtColor)
         .Write(a.PantsStyle).Write(a.PantsColor).Write(a.FootwearStyle).Write(a.FootwearColor);
        w.Write(a.SkinHue).Write(a.HairHue).Write(a.HeadgearHue).Write(a.ShirtHue).Write(a.PantsHue).Write(a.FootwearHue);
        w.Write(c.Template);
        w.Write(c.Strength).Write(c.Endurance).Write(c.Coordination).Write(c.Quickness).Write(c.Focus).Write(c.Self);
        w.Write(c.Slot).Write(c.ClassId);
        w.Write((uint)c.Skills.Count);
        foreach (var s in c.Skills) w.Write((uint)s);
        w.WriteString16L(c.Name);
        w.Write(c.StartArea);
        w.Write(0u).Write(0u).Write(0u); // isAdmin, isEnvoy, validation
        return new GameMessage(CreateOpcode, w.ToArray(), MessageQueue.Login);
    }

    /// <summary>CharacterCreateResponse: result, then (when ok) the new guid and name.</summary>
    public static CharacterCreateResponse ReadResponse(GameMessage m)
    {
        var r = new PacketReader(m.Payload);
        var result = (CharacterCreateResult)r.ReadUInt32();
        if (result != CharacterCreateResult.Ok || r.Remaining < 4) return new(result, 0, "");
        uint guid = r.ReadUInt32();
        string name = r.Remaining >= 2 ? r.ReadString16L() : "";
        return new(result, guid, name);
    }
}
