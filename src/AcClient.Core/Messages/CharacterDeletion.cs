using AcClient.Core.Net;

namespace AcClient.Core.Messages;

/// <summary>How a request to delete or restore a character went: <see cref="Problem"/> is empty when it worked.</summary>
public sealed record CharacterChange(string Problem)
{
    public static readonly CharacterChange Done = new("");
    public static readonly CharacterChange NoAnswer = new("The server didn't answer. Log out and back in to see whether it went through.");
    public bool Ok => Problem == "";
}

/// <summary>Deleting a character from character select, and restoring one that is still waiting to be deleted.</summary>
public static class CharacterDeletion
{
    /// <summary>CharacterDelete: account (String16L), then the character's position in the list the server sent.</summary>
    public static GameMessage Delete(string account, int slot)
    {
        var w = new PacketWriter();
        w.WriteString16L(account);
        w.Write((uint)slot);
        return new GameMessage(Opcode.CharacterDelete, w.ToArray(), MessageQueue.Login);
    }

    /// <summary>CharacterRestore: the character's guid.</summary>
    public static GameMessage Restore(uint characterId)
    {
        var w = new PacketWriter();
        w.Write(characterId);
        return new GameMessage(Opcode.CharacterRestore, w.ToArray(), MessageQueue.Login);
    }

    /// <summary>The list that follows a deletion has the character marked, or no longer has it.</summary>
    public static CharacterChange AfterDelete(CharacterList list, uint id) =>
        list.Characters.FirstOrDefault(c => c.Id == id) is { PendingDeletion: false }
            ? new("The server did not delete this character.")
            : CharacterChange.Done;

    /// <summary>The list with the restored character playable again, under the name the server gave.</summary>
    public static CharacterList AfterRestore(CharacterList list, CharacterCreateResponse response) => list with
    {
        Characters = list.Characters.Select(c => c.Id != response.Guid ? c
            : c with { Name = response.Name != "" ? response.Name : c.Name, DeletionSeconds = 0 }).ToArray()
    };

    public static CharacterChange RestoreAnswer(CharacterCreateResponse response) => response.Result switch
    {
        CharacterCreateResult.Ok => CharacterChange.Done,
        CharacterCreateResult.NameInUse => new("It can't be restored: another character has taken its name."),
        _ => new($"The server could not restore this character ({response.Result})."),
    };

    /// <summary>A CharacterError in answer to either request.</summary>
    public static CharacterChange Refused(uint error, bool restoring) => new(error switch
    {
        0x06 => "The server could not delete this character.",
        0x0F when restoring => "It is too late to restore this character.",
        0x15 => "The server isn't taking changes right now. Try again later.",
        _ => $"The server could not {(restoring ? "restore" : "delete")} this character: {ServerMessages.DescribeCharacterError(error)}.",
    });
}
