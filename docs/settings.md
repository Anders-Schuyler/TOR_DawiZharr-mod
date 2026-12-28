# Settings

The mod's balance numbers can be changed without a new version: prices, weekly stocks, yields, chances. There are 65 of them.

## How to change a number

1. Make a text file named `TOR_DawiZharr_settings.xml` in `Documents/Mount and Blade II Bannerlord/Configs` (the folder that holds the game's own settings).
2. Put in it only the numbers you want to change, like this:

```xml
<DawiZharrSettings>
  <Setting name="BlackOrcBlackshard" value="15" />
  <Setting name="MachineDenars" value="100000" />
</DawiZharrSettings>
```

3. Start the game anew. The numbers are read once, as the game starts.

Good to know:

- Your file is left alone by updates of the mod. The mod's own file, `ModuleData/dz_custom_xmls/dz_config.xml` in the TOR_DawiZharr folder, lists every setting with its default and is written anew by each update: read it, do not edit it.
- A changed number takes hold in a running campaign too. Weekly stocks follow from the next week on.
- Whole numbers stay whole. The others take a point, not a comma: `0.25`.
- A number outside its range is set to the nearest end. One that cannot be read keeps its default.
- The game's log names, under `settings:`, every number that differs from its default and anything wrong in your file.
- This guide and a few texts in the game give the defaults. They do not follow your changes.
- When you [report a bug](help.md), say that you changed settings.
- To go back to the defaults, delete your file.

## The settings

<!-- Written by tools/settings_file.py from the mod's code. -->

### Blackshard

| Setting | Default | Range | What it is |
|---|---|---|---|
| `BlackshardDenars` | 100 | 20 to 1000 | Denars one Blackshard is worth wherever denars or goods are turned into it: the Daemonsmiths' spell prices, the Blackshard asked for the Forge's arms and armour, and the furnaces' yield for gear (four times this in gear's worth for one Blackshard). |
| `PrisonerOrcFactor` | 1.25 | 0.5 to 5 | The furnaces' yield for an orc prisoner, times this (rounded up). |
| `PrisonerDawiFactor` | 1.5 | 0.5 to 5 | The furnaces' yield for a prisoner of the western Dawi, times this (rounded up). |
| `LordClanWeeklyBlackshard` | 40 | 0 to 1000 | Blackshard every Dawi Zharr lord's clan earns a week for its promotions, guns and machines. |
| `LordClanBlackshardCap` | 2000 | 100 to 5000 | The most Blackshard a lord's clan can hold. |
| `PrisonerBlackshardByTier` | 1, 1, 2, 3, 5, 7, 10, 13 | 0 to 100 | Blackshard the furnaces give for one prisoner, by troop tier: eight numbers, tier 0 to tier 7 and above. |

### The Forge Muster

| Setting | Default | Range | What it is |
|---|---|---|---|
| `BlackOrcBlackshard` | 25 | 0 to 1000 | Blackshard for one Black Orc at the Forge Muster. |
| `EngineerBlackshard` | 10 | 0 to 1000 | Blackshard for one engineer at the Forge Muster. |
| `KdaaiBlackshard` | 100 | 0 to 5000 | Blackshard for one K'daai Fireborn at the Forge Muster. |
| `BullCentaurBlackshard` | 75 | 0 to 5000 | Blackshard for one Bull Centaur at the Forge Muster. |
| `GoblinThrallGoldShare` | 0.4 | 0.05 to 3 | A goblin thrall's price in denars, as a share of what the culture's basic recruit costs you. |
| `OrcThrallGoldShare` | 0.6 | 0.05 to 3 | An orc thrall's price in denars, as a share of what the culture's basic recruit costs you. |
| `BlackOrcStockMin` | 5 | 0 to 200 | Black Orcs a town's Forge Muster has each week: at least. |
| `BlackOrcStockMax` | 15 | 0 to 200 | Black Orcs a town's Forge Muster has each week: at most. |
| `EngineerStockMin` | 2 | 0 to 200 | Engineers a week: at least. |
| `EngineerStockMax` | 4 | 0 to 200 | Engineers a week: at most. |
| `BullCentaurStockMin` | 5 | 0 to 200 | Bull Centaurs a week: at least. |
| `BullCentaurStockMax` | 15 | 0 to 200 | Bull Centaurs a week: at most. |
| `GoblinThrallStockMin` | 10 | 0 to 200 | Goblin thralls a week: at least. |
| `GoblinThrallStockMax` | 25 | 0 to 200 | Goblin thralls a week: at most. |
| `OrcThrallStockMin` | 5 | 0 to 200 | Orc thralls a week: at least. |
| `OrcThrallStockMax` | 12 | 0 to 200 | Orc thralls a week: at most. |
| `OgreStockMin` | 2 | 0 to 200 | Ogre Loaders a week: at least. |
| `OgreStockMax` | 4 | 0 to 200 | Ogre Loaders a week: at most. |

### The great guns

| Setting | Default | Range | What it is |
|---|---|---|---|
| `MagmaCannonBlackshard` | 120 | 0 to 5000 | Blackshard for a Magma Cannon. |
| `MagmaCannonDenars` | 25000 | 0 to 2000000 | Denars for a Magma Cannon. |
| `DeathshriekerBlackshard` | 140 | 0 to 5000 | Blackshard for a Deathshrieker Rocket Launcher. |
| `DeathshriekerDenars` | 40000 | 0 to 2000000 | Denars for a Deathshrieker Rocket Launcher. |
| `DreadquakeBlackshard` | 160 | 0 to 5000 | Blackshard for a Dreadquake Mortar. |
| `DreadquakeDenars` | 50000 | 0 to 2000000 | Denars for a Dreadquake Mortar. |

### The machines

| Setting | Default | Range | What it is |
|---|---|---|---|
| `MachineBlackshard` | 300 | 0 to 5000 | Blackshard for an Iron Daemon or a Daemon's Tongue. |
| `MachineDenars` | 150000 | 0 to 2000000 | Denars for an Iron Daemon or a Daemon's Tongue. |
| `HellboundDenars` | 50000 | 0 to 2000000 | Denars to have a machine made Hellbound. |
| `UnpaidMachineMorale` | -20 | -100 to 0 | Party morale while a machine's daily Blackshard cannot be paid. |
| `CustomBattleSteamEngines` | 4 | 0 to 100 | The most steam engines on one side of a custom battle; the rest of those chosen are left out. |
| `MachineWage` | 100 | 0 to 2000 | A machine's wage in denars a day. |
| `HellboundMachineWage` | 120 | 0 to 2000 | A Hellbound machine's wage in denars a day. |

### Dwarf troops

| Setting | Default | Range | What it is |
|---|---|---|---|
| `DwarfTroopCostFactor` | 1.5 | 0.5 to 5 | Wage, recruitment and upgrade denars of Dawi Zharr dwarf troops, against other troops of their tier. |

### Hashut's altar

| Setting | Default | Range | What it is |
|---|---|---|---|
| `SacrificeWeeklyDevotion` | 10 | 0 to 100 | The most devotion to Hashut that burning captives brings in one week. |
| `SacrificeWorthForBlessing` | 50 | 1 to 10000 | Worth of an offering (the Blackshard the Forge would have paid) that brings a blessing of 7 days. |
| `SacrificeWorthForLongerBlessing` | 100 | 1 to 10000 | Worth of an offering for a blessing of 14 days. |
| `SacrificeWorthForLongestBlessing` | 200 | 1 to 10000 | Worth of an offering for a blessing of 21 days. |
| `HashutsHungerYieldFactor` | 1.25 | 1 to 5 | Hashut's Hunger: the furnaces' yield for prisoners, times this. |
| `BullsBargainPriceFactor` | 0.8 | 0.1 to 1 | The Bull's Bargain: the Forge's Blackshard prices, times this. |
| `FireInTheVeinsWinds` | 1 | 0 to 10 | Fire in the Veins: added to your Winds of Magic regeneration. |

### Edicts and the Tower

| Setting | Default | Range | What it is |
|---|---|---|---|
| `EdictDaysBetween` | 42 | 7 to 400 | Days from one Edict of the Tower to the next. |
| `EdictDaysToMeet` | 30 | 3 to 400 | Days to meet an Edict. |
| `EdictDaysToConquer` | 60 | 3 to 400 | Days to meet an Edict that asks for a fortress. |
| `TowerGiftBlackshard` | 300 | 0 to 5000 | The Tower's Gift after three Edicts met in a row, when it is Blackshard. |

### Slaves

| Setting | Default | Range | What it is |
|---|---|---|---|
| `EscapeMoraleThreshold` | 30 | 0 to 100 | Below this party morale, slaves and Black Orcs who are not held may run in the night. |
| `EscapeMaxDailyChance` | 0.08 | 0 to 1 | Each one's chance a day to run at morale 0 (0.08 is 8%); it falls to nothing at the threshold. |
| `SlavesHeldPerHobgoblin` | 3 | 0 to 50 | Slaves one hobgoblin of tier 4 or above holds in your party (a Black Orc counts as three slaves). |
| `TownSlavesHeldPerSoldier` | 2 | 0 to 50 | Slaves of a town's labour that one garrison soldier holds. |
| `TownSlavesHeldPerOverseer` | 5 | 0 to 50 | Slaves that one garrison hobgoblin of tier 4 or above holds. |
| `TownRisingMaxChance` | 0.30 | 0 to 1 | The highest weekly chance of a slave rising in a town (0.3 is 30%). |

### K'daai

| Setting | Default | Range | What it is |
|---|---|---|---|
| `KdaaiSpeedFactor` | 1.5 | 0.5 to 3 | The K'daai's running speed in battle, times this (1 is a man's). |
| `KdaaiGlow` | 100 | 0 to 1000 | How strongly the K'daai's burning body glows in battle, in percent. The game's own light for the hour and the weather is reckoned in, so a number looks the same at noon and at night. |

### Glow

| Setting | Default | Range | What it is |
|---|---|---|---|
| `GearGlow` | 100 | 0 to 1000 | How strongly molten helmets, burning blades, runes, glowing beards and Astragoth's walker glow in battle, in percent. The light of the hour and the weather is reckoned in. |

### K'daai

| Setting | Default | Range | What it is |
|---|---|---|---|
| `KdaaiShieldForce` | 28 | 0 to 100 | The force a K'daai's swing needs to break through a raised shield. His blows have about 28 on average and 44 at most; other men need 70. |
| `KdaaiPerLordParty` | 3 | 0 to 50 | The most K'daai a lord's party takes from the shrine. |
| `KdaaiPerLegionParty` | 6 | 0 to 50 | The most K'daai a party of Drazhoath's clan takes from the shrine. |

### Bull Centaurs

| Setting | Default | Range | What it is |
|---|---|---|---|
| `BullCentaurHitPoints` | 150 | 0 to 1000 | Hit points a Bull Centaur has beyond a man of his level: he is rider and horse in one. |
| `BullCentaurSpeedFactor` | 1.9 | 0.5 to 3 | A Bull Centaur's running speed in battle, times this (1 is a man's; at 1.9 he keeps up with cavalry). |
| `BullCentaurCharge` | 60 | 0 to 300 | How hard a Bull Centaur at a gallop hits the men he runs down, as a horse's charge damage (horses 10 to 30, demigryphs 70). 0 stops it. |
| `BullCentaurPerDisciplesParty` | 5 | 0 to 50 | Bull Centaurs a lord of the Disciples of Hashut fills his party up to at a Forge. |
