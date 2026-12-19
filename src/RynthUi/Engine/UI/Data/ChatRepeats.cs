// ============================================================================
//  RynthCore.Engine - UI/Data/ChatRepeats.cs
//  "Collapse repeated lines" (2026-12-11, players on Discord 2026-12-09/10: a
//  repeated line of chat should make the line flash instead of piling up). When
//  the same line arrives again within WindowMs, among the last LookBack lines,
//  the chat keeps one line for it: the newest arrival, with a "×N" count, and
//  the window flashes it for FlashMs. The older copy leaves the scrollback.
//
//  Only the scrollback the chat windows show: ChatSource still hands every
//  arrival to the chat log and the Discord relay, and plugins and metas get
//  every line from their own hooks. Player chat is never folded (a player
//  saying the same thing twice said it twice).
//  Pure (no ImGui, no engine state), so tools/ChatFilterTests runs it as is.
// ============================================================================

using System;
using System.Collections.Generic;

namespace RynthCore.Engine.UI.Data;

internal static class ChatRepeats
{
    /// <summary>A line again within this long of its last arrival folds into it.</summary>
    public const long WindowMs = 10_000;
    /// <summary>How far back (lines still shown) a repeat is looked for.</summary>
    public const int LookBack = 8;
    /// <summary>How long a folded line flashes.</summary>
    public const long FlashMs = 1_200;
    /// <summary>The count's colour (0xAARRGGBB).</summary>
    public const uint CountArgb = 0xFFB8C4D0;

    /// <summary>The same line: text, chat type, channel and the plugin's own colour; never player chat.</summary>
    public static bool Same(ChatLine a, ChatLine b) =>
        !a.IsPlayerChat && !b.IsPlayerChat
        && a.ChatType == b.ChatType
        && a.OwnArgb == b.OwnArgb
        && string.Equals(a.Channel, b.Channel, StringComparison.Ordinal)
        && string.Equals(a.Text, b.Text, StringComparison.Ordinal);

    /// <summary>
    /// Folds the repeats among <paramref name="added"/> (new lines, oldest first, not yet published)
    /// into what came before them. A new line that repeats an earlier one (in <paramref name="kept"/>
    /// or earlier in <paramref name="added"/>, within <paramref name="windowMs"/> of that one's arrival
    /// and among the <paramref name="lookBack"/> lines before it) gets that one's count + 1, and the
    /// earlier one is left out. Returns the kept lines without the folded ones (the same array when
    /// none was) and the new lines to publish; <paramref name="added"/> itself is not changed.
    /// </summary>
    public static (ChatLine[] Kept, List<ChatLine> Publish) Fold(ChatLine[] kept, IReadOnlyList<ChatLine> added,
        long windowMs = WindowMs, int lookBack = LookBack)
    {
        var publish = new List<ChatLine>(added);
        if (added.Count == 0 || lookBack <= 0) return (kept, publish);
        HashSet<long>? gone = null;
        int total = kept.Length + added.Count;
        ChatLine At(int i) => i < kept.Length ? kept[i] : added[i - kept.Length];
        for (int a = 0; a < added.Count; a++)
        {
            ChatLine line = added[a];
            if (line.IsPlayerChat) continue;
            int seen = 0;
            for (int j = kept.Length + a - 1; j >= 0 && seen < lookBack; j--)
            {
                ChatLine earlier = At(j);
                if (gone != null && gone.Contains(earlier.Id)) continue;
                seen++;
                if (!Same(earlier, line)) continue;
                if (line.ArrivedMs - earlier.ArrivedMs > windowMs) break;   // the last copy is too old
                line.Repeat = earlier.Repeat + 1;
                (gone ??= new HashSet<long>()).Add(earlier.Id);
                break;
            }
        }
        if (gone == null) return (kept, publish);
        publish.RemoveAll(l => gone.Contains(l.Id));
        var left = new List<ChatLine>(kept.Length);
        foreach (ChatLine l in kept) if (!gone.Contains(l.Id)) left.Add(l);
        return (left.Count == kept.Length ? kept : left.ToArray(), publish);
    }

    /// <summary>The count shown after a folded line's text ("" for a line that came once).</summary>
    public static string Suffix(int repeat) => repeat > 1 ? "  ×" + repeat : "";

    /// <summary>How strong the flash of a line that folded <paramref name="ageMs"/> ago is: 1 at once, 0 after FlashMs.</summary>
    public static float FlashStrength(long ageMs) =>
        ageMs < 0 ? 1f : ageMs >= FlashMs ? 0f : 1f - (float)ageMs / FlashMs;

    /// <summary>The flash band's colour for <paramref name="strength"/> (a light band, at most 35%).</summary>
    public static uint FlashArgb(float strength) =>
        ((uint)(Math.Clamp(strength, 0f, 1f) * 0x5A) << 24) | 0x00FFE08A;
}
