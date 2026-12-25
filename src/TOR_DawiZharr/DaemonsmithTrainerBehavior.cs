// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.ObjectSystem;
using TOR_Core.AbilitySystem.SpellBook;
using TOR_Core.Extensions;

namespace TOR_DawiZharr
{
    /// <summary>
    /// A Daemonsmith sorcerer in every Dawi-Zharr town and castle who teaches spells (Anders 2026-12-02), as TOR's
    /// spell trainers do for their cultures (SpellTrainerInTownBehavior at 9df5442, which skips cultures it does not
    /// know). Talking to him opens TOR's spell book in trainer mode: a caster in the party learns spells of the lores
    /// he knows, up to his caster level, for Blackshard (DaemonsmithShardPrices.cs; parties of other cultures pay TOR's gold). The Lore of Hashut is open to the Dawi-Zharr only.
    /// He works in the Daemonsmiths' hall: in towns house_1, TOR's dwarf runesmithy (dz_settlements.xslt), the house
    /// where TOR keeps every town's spell trainer and where its dwarf holds have that scene (Anders 2026-12-06: "use
    /// the dawi scenes for forge and the guilds"), reached by the town menu's "Go to the Daemonsmiths' hall"; until
    /// then he shared the Forge (house_2) with the Taskmaster. Castles have no houses, so there he waits in the keep.
    /// One hero per settlement, made at load (old saves too) and kept in the save.
    /// </summary>
    public class DaemonsmithTrainerBehavior : CampaignBehaviorBase
    {
        private const string TemplateId = "tor_cd_spelltrainer_daemonsmith_0";
        private const string TownLocation = "house_1";
        private const string CastleLocation = "lordshall";

        // settlementId -> heroId. TOR_Core registers Dictionary<string, string> for saving (its own trainers use it).
        private Dictionary<string, string> _trainers = new();

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
            CampaignEvents.GameMenuOpened.AddNonSerializedListener(this, args => PlaceTrainer());
            CampaignEvents.BeforeMissionOpenedEvent.AddNonSerializedListener(this, PlaceTrainer);
            // The game hands out the settlement's heroes to its locations as a scene's characters are about to spawn,
            // after the two events above, and put him in a town house (Anders 2026-12-02: "spell trainer is in a house
            // not in the forge scene"). This event comes later still; our listener runs after SandBox's.
            CampaignEvents.LocationCharactersAreReadyToSpawnEvent.AddNonSerializedListener(this, unused => PlaceTrainer());
        }

        public override void SyncData(IDataStore dataStore)
        {
            dataStore.SyncData("_dzDaemonsmithTrainers", ref _trainers);
            _trainers ??= new Dictionary<string, string>();
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            try
            {
                AddDialogs(starter);
                AddMenu(starter);
                Spells.LoreOfHashut.GiveMinorMagic();
                int made = 0;
                foreach (var settlement in Settlement.All.Where(IsDawiZharrFortress))
                    if (Trainer(settlement) == null && Create(settlement)) made++;
                ModLog.Info("Daemonsmith trainers: " + _trainers.Count + " (" + made + " new)");
            }
            catch (System.Exception e)
            {
                ModLog.Error("Daemonsmith trainers: " + e.Message);
            }
        }

        private static bool IsDawiZharrFortress(Settlement s) =>
            s != null && (s.IsTown || s.IsCastle) && s.Culture?.StringId == CultureGaps.CultureId;

        private Hero Trainer(Settlement settlement)
        {
            if (settlement == null || !_trainers.TryGetValue(settlement.StringId, out var id)) return null;
            var hero = Hero.FindFirst(h => h.StringId == id);
            return hero != null && hero.IsAlive ? hero : null;
        }

        private bool IsTrainer(Hero hero) => hero != null && _trainers.ContainsValue(hero.StringId);

        // as TOR's CreateTrainer
        private bool Create(Settlement settlement)
        {
            var template = MBObjectManager.Instance.GetObject<CharacterObject>(TemplateId);
            if (template == null)
            {
                ModLog.Error("Daemonsmith trainers: template " + TemplateId + " not found");
                return false;
            }
            var hero = HeroCreator.CreateSpecialHero(template, settlement, null, null, 50);
            hero.SupporterOf = settlement.OwnerClan;
            hero.Culture = settlement.Culture;
            var name = template.GetName();
            name.SetTextVariable("FIRSTNAME", hero.FirstName);
            hero.SetName(name, hero.FirstName);
            HeroHelper.SpawnHeroForTheFirstTime(hero, settlement);
            hero.CharacterObject.HiddenInEncyclopedia = true;
            _trainers[settlement.StringId] = hero.StringId;
            return true;
        }

        private static Location Workplace(Settlement settlement) =>
            settlement.LocationComplex?.GetLocationWithId(settlement.IsTown ? TownLocation : CastleLocation);

        // Where he stands. The runesmithy (TOR_POI_dwarf_runesmithy_001_atmo_w_night, TOR_Environment) has one NPC
        // point, an sp_npc_idle (tag npc_idle), besides the player's. (In the engineers' hall TOR's npc_common point is
        // disable_at_night, so with npc_common he did not appear at all, Anders 2026-12-02.) The castle keep keeps
        // npc_common. A tag the scene lacks falls back to the engine's choice (ForceSpawnInSpecialTargetTag stays false).
        private static string SpawnTag(Settlement settlement) => settlement.IsTown ? "npc_idle" : "npc_common";

        // as TOR's SpawnTrainerIfNeeded: settlement characters are rebuilt on each visit, so put him back each time
        private void PlaceTrainer()
        {
            var settlement = Settlement.CurrentSettlement;
            var trainer = Trainer(settlement);
            if (trainer == null) return;
            ForgeHall.Place(trainer, settlement, Workplace(settlement), SpawnTag(settlement), "Daemonsmith trainer", _loggedPlace);
        }

        private readonly HashSet<string> _loggedPlace = new();

        // ---------- the town menu: into the Daemonsmiths' hall, as "Go to the Forge" (TaskmasterBehavior)

        private void AddMenu(CampaignGameStarter starter)
        {
            starter.AddGameMenuOption("town", "dz_daemonsmith_enter",
                "{=dz_daemonsmith_enter}Go to the Daemonsmiths' hall",
                args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                    var settlement = Settlement.CurrentSettlement;
                    return settlement != null && settlement.IsTown && Trainer(settlement) != null && Workplace(settlement) != null;
                },
                args =>
                {
                    var hall = Workplace(Settlement.CurrentSettlement);
                    var center = LocationComplex.Current?.GetLocationWithId("center");
                    if (hall == null || PlayerEncounter.LocationEncounter == null) return;
                    PlayerEncounter.LocationEncounter.CreateAndOpenMissionController(hall, center, null, null);
                }, false, 5, false, null);
        }

        // ---------- dialogue: priority above TOR's lines, which do not know this trainer

        private void AddDialogs(CampaignGameStarter starter)
        {
            const int priority = 300;
            starter.AddDialogLine("dz_daemonsmith_start", "start", "dz_daemonsmith_choices",
                "{=dz_daemonsmith_start}The furnace-light shows you a dwarf half turned to stone, his beard bound in iron rings. \"Speak quickly. Hashut's fires do not wait.\"",
                () => IsTrainer(Hero.OneToOneConversationHero), null, priority, null);
            starter.AddDialogLine("dz_daemonsmith_hub", "dz_daemonsmith_hub", "dz_daemonsmith_choices",
                "{=dz_daemonsmith_hub}What more?",
                () => IsTrainer(Hero.OneToOneConversationHero), null, priority, null);

            starter.AddPlayerLine("dz_daemonsmith_learn", "dz_daemonsmith_choices", "dz_daemonsmith_book",
                "{=dz_daemonsmith_learn}Teach us the secrets of the Father of Darkness.",
                () => TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.HasSpellCasterMember(), null, priority, null);
            starter.AddDialogLine("dz_daemonsmith_after_book", "dz_daemonsmith_book", "dz_daemonsmith_hub",
                "{=dz_daemonsmith_after_book}Carry that knowledge carefully. It burns those who hold it loosely.",
                null, OpenSpellBook, priority, null);

            // A second lore, Fire or Metal, for gold (Anders 2026-12-14); TOR's college trainer lets a caster specialise
            // in one lore the same way (SpellTrainerInTownBehavior.chooseloreconsequence)
            starter.AddPlayerLine("dz_daemonsmith_lore", "dz_daemonsmith_choices", "dz_daemonsmith_lore_offer",
                "{=dz_daemonsmith_lore}Teach me another fire: the Lore of Fire, or of Metal.",
                () => CanBuySecondLore(), null, priority, null);
            starter.AddDialogLine("dz_daemonsmith_lore_offer", "dz_daemonsmith_lore_offer", "dz_daemonsmith_lore_answer",
                "{=dz_daemonsmith_lore_offer}Hashut's fire is not the only one that answers a smith. Aqshy burns, Chamon shapes the metal: the winds of Fire and of Metal. {LORE_PRICE}{GOLD_ICON}, and you learn one of them, not both. Choose carefully.",
                () => { MBTextManager.SetTextVariable("LORE_PRICE", SecondLorePrice); return true; }, null, priority, null);
            starter.AddPlayerLine("dz_daemonsmith_lore_pay", "dz_daemonsmith_lore_answer", "close_window",
                "{=dz_daemonsmith_lore_pay}Here is your price.",
                () => Hero.MainHero.Gold >= SecondLorePrice,
                () => Campaign.Current.ConversationManager.ConversationEndOneShot += ChooseSecondLore, priority, null);
            starter.AddPlayerLine("dz_daemonsmith_lore_later", "dz_daemonsmith_lore_answer", "dz_daemonsmith_hub",
                "{=dz_daemonsmith_lore_later}Not now.", null, null, priority, null);

            starter.AddPlayerLine("dz_daemonsmith_no_caster", "dz_daemonsmith_choices", "dz_daemonsmith_refuse",
                "{=dz_daemonsmith_no_caster}I would learn the sorcery of Hashut.",
                () => !TaleWorlds.CampaignSystem.Party.MobileParty.MainParty.HasSpellCasterMember(), null, priority, null);
            starter.AddDialogLine("dz_daemonsmith_refuse", "dz_daemonsmith_refuse", "dz_daemonsmith_hub",
                "{=dz_daemonsmith_refuse}You have no sorcerer among you. Hashut's fire would only eat you. Come back with one who can bear it.",
                null, null, priority, null);

            // Daemonbinding (Daemonbinding.cs): the choice opens once the conversation closes
            starter.AddPlayerLine("dz_daemonsmith_bind", "dz_daemonsmith_choices", "dz_daemonsmith_bind_reply",
                "{=dz_daemonsmith_bind}Bind a daemon into my wargear.",
                null, null, priority, Daemonbinding.CanStart, null);
            starter.AddDialogLine("dz_daemonsmith_bind_reply", "dz_daemonsmith_bind_reply", "close_window",
                "{=dz_daemonsmith_bind_reply}Show me the steel, and what you offer the furnace. The daemon will want flesh to cross over, and it will not go quietly.",
                null, () => Campaign.Current.ConversationManager.ConversationEndOneShot += Daemonbinding.Begin, priority, null);

            starter.AddPlayerLine("dz_daemonsmith_bye", "dz_daemonsmith_choices", "dz_daemonsmith_close",
                "{=dz_daemonsmith_bye}That is all.", null, null, priority, null);
            starter.AddDialogLine("dz_daemonsmith_close", "dz_daemonsmith_close", "close_window",
                "{=dz_daemonsmith_close}Then go. The forge needs me.", null, null, priority, null);
        }

        private const int SecondLorePrice = 5000;
        private static readonly string[] SecondLores = { "LoreOfFire", "LoreOfMetal" };

        /// <summary>The player is a caster of the Lore of Hashut who knows neither Fire nor Metal yet.</summary>
        private static bool CanBuySecondLore()
        {
            var hero = Hero.MainHero;
            return hero != null && hero.GetExtendedInfo() != null && hero.IsSpellCaster()
                   && hero.HasKnownLore(Spells.LoreOfHashut.LoreId) && !SecondLores.Any(hero.HasKnownLore);
        }

        private static void ChooseSecondLore()
        {
            var elements = TOR_Core.AbilitySystem.Spells.LoreObject.GetAll()
                .Where(l => SecondLores.Contains(l.ID))
                .Select(l => new InquiryElement(l, l.Name, null)).ToList();
            if (elements.Count == 0) return;
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=dz_lore_title}A second lore").ToString(),
                new TextObject("{=dz_lore_pick}The Daemonsmith will teach you one. Which wind?").ToString(),
                elements, true, 1, 1,
                new TextObject("{=dz_lore_confirm}Learn it").ToString(), new TextObject("{=dz_lore_cancel}Not now").ToString(),
                chosen =>
                {
                    var lore = (TOR_Core.AbilitySystem.Spells.LoreObject)chosen[0].Identifier;
                    var hero = Hero.MainHero;
                    if (hero.Gold < SecondLorePrice || !CanBuySecondLore()) return;
                    hero.ChangeHeroGold(-SecondLorePrice);
                    hero.AddKnownLore(lore.ID);
                    MBInformationManager.AddQuickInformation(new TextObject("{=dz_lore_learned}You have learned the {LORE}.")
                        .SetTextVariable("LORE", lore.Name));
                    ModLog.Info("lores: " + hero.Name + " bought " + lore.ID);
                }, null, "", true));
        }

        // TOR's openbookconsequence; the state's setters are internal to TOR_Core
        private static void OpenSpellBook()
        {
            var state = Game.Current.GameStateManager.CreateState<SpellBookState>();
            AccessTools.PropertySetter(typeof(SpellBookState), nameof(SpellBookState.IsTrainerMode)).Invoke(state, new object[] { true });
            AccessTools.PropertySetter(typeof(SpellBookState), nameof(SpellBookState.TrainerCulture)).Invoke(state, new object[] { CultureGaps.CultureId });
            Game.Current.GameStateManager.PushState(state);
        }
    }
}
