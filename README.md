# The Old Realms: Dawi-Zharr (source code)

The C# source of **TOR Dawi Zharr**, a submod for [The Old Realms](https://github.com/TheOldRealms/TOR_Core_public) (Mount & Blade II: Bannerlord). It adds the chaos dwarfs of Zharr-Naggrund to the campaign as a full
kingdom: three clans with their own troops, sorcerers, war machines, religion and careers, and a way to play as one of them.

**New to the mod? Read the [player guide](https://anders-schuyler.github.io/TOR_DawiZharr-mod/):** troops, the Forge, Blackshard, the great guns, the steam engines and more.

This repository holds **the source of the mod's DLL and the guide**. To play you need the finished mod, not these files. It comes as two items on the Steam Workshop:
[The Old Realms: Dawi-Zharr](https://steamcommunity.com/sharedfiles/filedetails/?id=3856894242) and its [Assets](https://steamcommunity.com/sharedfiles/filedetails/?id=3856893313). While an update of the main mod waits for its check on Steam, the same version is under [Releases](https://github.com/Anders-Schuyler/TOR_DawiZharr-mod/releases), with the steps to install it.

**The source on `main` is ahead of the released mod.** Players have v0.6.1; its source is under the tag [`v0.6.1`](https://github.com/Anders-Schuyler/TOR_DawiZharr-mod/tree/v0.6.1). What has changed since, not released yet, is at the top of the [changelog](CHANGELOG.md).

## Crashes and bugs

Please report them in [TOR_DawiZharr-issues](https://github.com/Anders-Schuyler/TOR_DawiZharr-issues/issues/new/choose), with the game's logs. The form asks for everything needed.

## What the mod needs

| Needed | Version |
|---|---|
| Mount & Blade II: Bannerlord | v1.3.15 |
| Harmony (Bannerlord.Harmony) | the current one |
| The Old Realms: TOR_Core, TOR_Armory, TOR_Environment | v1.3.15 |

## Build the DLL

You need Windows, the [.NET SDK](https://dotnet.microsoft.com/download) (8 or later), and the game, Harmony and The Old Realms installed through Steam.

```
dotnet build src/TOR_DawiZharr -c Release
```

The DLL lands in `modules/TOR_DawiZharr/bin/Win64_Shipping_Client`. To try it, put it in the same folder of the installed mod, in place of the DLL there.

The project looks for the game in Steam's usual places. If yours is somewhere else, name its folder:

```
dotnet build src/TOR_DawiZharr -c Release -p:BannerlordDir="X:\Games\steamapps\common\Mount & Blade II Bannerlord"
```

## Find your way in the code

| File | What it does |
|---|---|
| `SubModule.cs` | The start: loads our data and applies the patches, each on its own, so that one that fails is left out and the rest goes on |
| `TorDataMerge.cs` | Adds our items, units and religion to The Old Realms' own data |
| `CultureGaps.cs`, `CultureFlavour.cs`, `Holdings.cs`, `Diplomacy.cs` | Most of what The Old Realms decides by culture and does not know for ours |
| `ClanLeaders.cs`, `LeaderWargear.cs`, `AstragothWalker.cs` | The three clan leaders and what they carry |
| `Artillery.cs`, `GunAim.cs`, `CrewStrength.cs`, `DeckCrew.cs` | The great guns, how AI crews aim them, and the men who serve them |
| `IronDaemon.cs`, `DaemonTongue.cs`, `MachineCampaign.cs` | The two steam engines, in battle and in the campaign |
| `Forge*.cs`, `TaskmasterBehavior.cs`, `Edicts.cs`, `Slave*.cs` | The Forge, the Tower's edicts and the slave economy |
| `Careers.cs`, `CareerAbilities.cs`, `Spells.cs` | Careers and the Lore of Hashut |

The remarks in the code are working notes. Some name files (`docs/...`, `tools/...`, `ModuleData/...`) of the private working repository that are not here: the game data comes with the mod itself, the rest is notes and
art tools. "Anders" is the mod's author; a date beside the name marks a decision about how something should play.

## Licence

- The C# source here is under the [GNU General Public License v3.0](LICENSE), like TOR_Core, on which it is built. Some parts are adapted from TOR_Core, copyright The Old Realms team, GPL-3.0.
- The mod's models, textures, sounds and game data are **not** in this repository and not under that licence. Neither are the guide's pictures in `docs/img`: all rights to them stay with the author.
- The game's own DLLs, Harmony and The Old Realms are not included. They belong to their makers.

## Credits

- **Thank you to The Old Realms team for making such a great mod: without it there would be no Dawi-Zharr.**
- Built on **The Old Realms** by The Old Realms team.
- By Anders Schuyler, with Claude (Anthropic) as pair programmer.
- **scycry** created the Infernal Guard's Barred Helm, Visored Sallet, Scale Hauberk, Gauntlets, and Box and Spiked Pauldrons. The Infernal Deathmasks' hauberk and gauntlets, the Blackshard pauldrons and the Daemon-Forged and Ironsworn shoulderpads use the same models.
- Who made the other models and the pictures stands on the mod's own page.

Warhammer, the Dawi-Zharr and related names belong to Games Workshop. This is a free, unofficial fan mod, not endorsed by Games Workshop or TaleWorlds.
