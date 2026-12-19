# Virindi compared with the retail client

What the retail Asheron's Call client has, and where Virindi stands on each.
Tick items off as they land. "In game?" says whether it has been tried on a live
server, not just in a preview.

Status: **Done** · **Partial** (works, but something retail has is missing) · **Missing**

## Missing

| Retail feature | Notes |
|---|---|
| Books and parchments | Reading a book's pages, writing in a book or parchment, the author and title. |
| Emote menu | Picking emotes from a menu. The gesture wheel is planned for this. Typed emotes (`*wave*`, `@emote`) work. |
| Inscribing items | Writing an inscription on an item from its appraisal. Inscriptions are shown, not written. |
| Hand salvaging | Retail's salvage panel: drag items onto the Ust panel and salvage them. Today salvaging only goes through LifeTank's Salvage page. |
| Tinkering panel | Retail shows the chance of success before you apply a salvage bag or tool. Only Mag-Tools' tinkering helper exists. |
| Music | Retail's zone music. Sound effects and ambient sound work; there is no music player. |
| Chess | Playing chess against a player or an NPC (the board window). Chess rank shows on the Info tab. |
| Society panel | Society rank, ribbons and standing. Society chat works. |
| Allegiance message of the day / name and officers panel | Only through chat commands. |
| Ratings panel | Retail's damage, crit, healing and other ratings for the character. Ratings show only on item inspect. |

## Partial

| Retail feature | What's there | What's missing |
|---|---|---|
| Character sheet | Attributes, vitals, skills, raising, credits, XP, titles, spellbook, vassals, Info tab (birth, played, deaths, enlightenment, endurance grades, innates, masteries, augmentations, auras). | The endurance grades follow ACE's numbers as summarised; check them against your own character. |
| Allegiance | Patron and vassals tree, swear and break. | The officer and allegiance-name panel; see above. |
| Fellowship | Social window page, party frames, LifeTank's Fellowship page. | Check the recruit, leave, disband and loot-sharing buttons in game. |
| Vault and chests | Opened from the ground container window, with a quantity slider. | Check in game. |
| Housing | My House (H): houses for sale by type with location, nearest town and map; upkeep, guests and storage, open house, allegiance access, boot, hooks, recalls, abandon. House sign window: price, requirements, Buy, Pay upkeep. | Not tried in game yet. Apartments aren't in the for-sale list, and your own house's location isn't shown. |
| Spell components | Shown in packs. | Retail's components panel with buy/refill lists only exists through LifeTank. |

## Done

| Retail feature | In game? |
|---|---|
| Login, server list, character select, character creation | Yes |
| World: landscape, dungeons, sky and time of day, portals, collision | Yes |
| Movement, jumping (power bar), camera | Yes |
| Combat: melee, missile, magic stances, attack power, spell casting, cast bar | Yes |
| Spellbook and spell bars (action bar) | Yes |
| Inventory: packs, paperdoll, quick bar, ground containers, corpses | Yes |
| Splitting stacks by an amount | Not yet |
| Vendors: buy, sell, quantity slider and box | Not yet |
| Player trade window, and marks on items offered | Not yet |
| Item and creature appraisal (inspect windows) | Yes |
| Chat with channels, tabs and squelch; friends and ignore lists | Yes |
| Map, minimap / radar (floor plans in dungeons, names on hover, click to target) | Yes |
| Quests and quest timers | Yes |
| Buffs and debuffs bar; Vitae shown first | Vitae order not yet |
| Burden readout | Not yet |
| Floating combat text, low health warning | Yes |
| Options: video, audio, interface, keybindings | Yes |
| Sound effects and ambient sound, spell casting sounds | Spell sounds not yet |
| Mute while in the background | Not yet |
| Screenshots | Yes |
| Unlocking (lockpicks, keys) | Check |
| Player killer status on frames | Check |

## Beyond retail (Virindi's own)

LifeTank (built from scratch in C#, with VTank file support) and Mag-Tools (written anew, after
Mag-Tools by Mag-nus) are not part of retail and aren't tracked here.
