# Virindi compared with the retail client

What the retail Asheron's Call client has, and where Virindi stands on each.
Tick items off as they land. "In game?" says whether it has been tried on a live
server, not just in a preview. [in-game-checklist.md](in-game-checklist.md) says how to try the rest.

Status: **Done** · **Partial** (works, but something retail has is missing) · **Missing**

## Missing

| Retail feature | Notes |
|---|---|
| (nothing at the moment) | |

## Partial

| Retail feature | What's there | What's missing |
|---|---|---|
| Character sheet | Attributes, vitals, skills, raising, credits, XP, titles, spellbook, vassals, Info tab (birth, played, deaths, enlightenment, endurance grades, innates, masteries, augmentations, auras). | The endurance grades follow ACE's numbers as summarised; check them against your own character. |
| Allegiance | Patron and vassals tree, swear and break. Message of the day (monarch and officers can set it), officers with their titles, hometown recall, lock state. | Officers not in the update or in view show by name only through List (in chat). Not tried in game yet. |
| Fellowship | Social window page, party frames, LifeTank's Fellowship page. | Check the recruit, leave, disband and loot-sharing buttons in game. |
| Vault and chests | Opened from the ground container window, with a quantity slider. | Check in game. |
| Housing | My House (H): houses for sale by type with location, nearest town and map; upkeep, guests and storage, open house, allegiance access, boot, hooks, recalls, abandon. House sign window: price, requirements, Buy, Pay upkeep. | Not tried in game yet. Apartments aren't in the for-sale list, and your own house's location isn't shown. |
| Tinkering and other server questions | When the server asks before a craft, the Tinkering window shows the tool and the item (workmanship, times tinkered), the chance of success and Apply or Cancel. Fellowship invites, allegiance oaths, augmentations and other yes/no questions get a question window. Ones Mag-Tools or a plugin answers at once don't show. | Not tried in game yet. The server only asks when your character's "use crafting chance of success dialog" option is on,: turn it on under Settings, Interface, "Ask before crafting". |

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
| Combining part stacks: the Stack button on the backpack | Not yet |
| Emote menu: the gesture wheel (hold or tap G), every emote the server knows, by all the original's names | Not yet |
| Vendors: buy, sell, quantity slider and box | Not yet |
| Player trade window, and marks on items offered | Not yet |
| Item and creature appraisal (inspect windows) | Yes |
| Chat with channels, tabs and squelch; friends and ignore lists | Yes |
| Books, parchments and signs: read, write, add and tear out pages | Not yet |
| Chess: use a game board in a town to play another player there; the window (also in the Escape menu) has the board, Stalemate and Resign. The original's icon at the top right is left out on purpose | Not yet |
| Barber: skin, hair, eyes, nose, mouth, and crown, flames or floating, with a live picture | Not yet |
| Inscribing items, from the inspect window | Not yet |
| Salvaging by hand with the Ust, with results in chat | Not yet |
| Character ratings (Info tab; also on inspected people and creatures) | Not yet |
| Map, minimap / radar (floor plans in dungeons, names on hover, click to target) | Yes |
| Quests and quest timers | Yes |
| Contracts (quest log, Contracts tab: progress, places on the map, tracking, abandon) | Not yet |
| Spell components: a drawer at the side of the backpack with what you carry and how many to keep, Refill at vendors, @fillcomps | Not yet |
| Buffs and debuffs bar; Vitae shown first | Vitae order not yet |
| Society tab on the character panel: society, rank, standing, ribbons carried and the way to the next rank; also on inspected players | Not yet |
| Burden readout | Not yet |
| Floating combat text, low health warning | Yes |
| Options: video, audio, interface, keybindings | Yes |
| Character options kept on the server: requests, sharing, repeat attacks, auto-target, what others see | Not yet |
| Always daylight, weather and distance fog off, locked windows, chat text size | Not yet |
| First-person view | Not yet |
| Camera keys on the numpad: swing, raise, lower, zoom | Not yet |
| Examine key; select last attacker, previous selection and yourself | Not yet |
| Sitting, crouching and lying down | Not yet |
| Deleting a spell from the spellbook | Yes |
| Deleting a character | Yes |
| Restoring a deleted character | Not yet |
| Chat lines for players killed nearby | Not yet |
| Sound effects and ambient sound, spell casting sounds | Spell sounds not yet |
| Interface sounds: buttons, sliders, drags, targets, warnings, questions, portals | Not yet |
| General, Trade, LFG, Roleplay, Society and Allegiance chat turned on and off on the server | Not yet |
| Window places per character, `@saveui` and `@loadui`; four more chat windows with their own filters | Not yet |
| Private houses: the barrier, and its glow (Options, Character) | Not yet |
| Radar: fellows as green triangles (the leader's points up), allegiance as hollow squares | Not yet |
| Server pop-ups in a window | Not yet |
| Selected item: mana, stack count and a slider for how many to take | Not yet |
| Item level and XP on Aetheria, cloaks and other things that earn it (inspect window, tooltip, chat line), with a star on the icon at the maximum | Not yet |
| Mute while in the background | Not yet |
| Music: retail had none (no music in its dats). Virindi plays your own files by place: login, town, wilderness, dungeon, combat | Not yet |
| Screenshots | Yes |
| Unlocking (lockpicks, keys) | Check |
| Player killer status on frames | Check |

## Beyond retail (Virindi's own)

LifeTank (built from scratch in C#, with VTank file support) and Mag-Tools (written anew, after
Mag-Tools by Mag-nus) are not part of retail and aren't tracked here.
