using System;
using System.IO;
using System.Reflection;
using System.Xml;
using HarmonyLib;

namespace DroneAutomation
{
    /// <summary>
    /// Drone Automation Mods — a pack of installable junk-drone modules, each opt-in and each
    /// unlocked by a looted schematic. Everything runs server-side via a single Harmony postfix
    /// on EntityDrone.OnUpdateEntity (see DronePatch), so clients install nothing.
    /// </summary>
    public class DroneAutomationMod : IModApi
    {
        // Must differ from every other mod's Harmony id (Loot Magnet uses com.tehaon.lootmagnet).
        public const string HarmonyId = "com.tehaon.droneautomation";

        // Drone-mod item_modifier names. Matched against EntityDrone.OriginalItemValue.Modifications
        // by ItemClass.Name, exactly as the game's own drone-mod code does.
        public const string AutoLootModuleName    = "modRoboticDroneAutoLootMod";
        public const string AutoSalvageModuleName = "modRoboticDroneAutoSalvageMod";
        public const string AutoHarvestModuleName = "modRoboticDroneAutoHarvestMod";
        public const string AutoRepairModuleName  = "modRoboticDroneAutoRepairMod";
        public const string AutoPlantModuleName   = "modRoboticDroneAutoPlantMod";
        public const string AutoDefenseModuleName = "modRoboticDroneAutoDefenseMod";

        // Enhancement meta-modules: no core of their own, they scale every installed core's knobs.
        public const string OverclockModuleName   = "modRoboticDroneOverclockMod";
        public const string AntennaModuleName     = "modRoboticDroneAntennaMod";

        // Per-player switches written by the drone's "Automation modules" talk menu (Config/dialogs.xml
        // draws the menu, Config/buffs.xml does the writing). Non-zero means the player has switched
        // that module OFF; the module stays installed and keeps its quality, it just stops acting.
        //
        // The flag has to mean DISABLED rather than enabled: EntityBuffs.GetCustomVar returns 0 for a
        // name it has never seen, and EntityBuffs.Write skips any CVar sitting at 0, so an "enabled"
        // flag would read as off for every player who has never opened the menu - and would leave
        // nothing on disk once switched back on.
        public const string LootOffCVar    = "daLootOff";
        public const string SalvageOffCVar = "daSalvageOff";
        public const string HarvestOffCVar = "daHarvestOff";
        public const string RepairOffCVar  = "daRepairOff";
        public const string PlantOffCVar   = "daPlantOff";
        public const string DefenseOffCVar = "daDefenseOff";

        // Which modules the drone you are standing at actually has fitted, published by
        // DronePatch.PublishFittedModules so the talk menu can say "no module installed" instead of
        // offering a switch for hardware that isn't there. No dialog requirement type can see an
        // entity's mod slots, so the only way the menu can know is for the server to tell it.
        //
        // Same polarity trap as the Off flags, mirrored: the flag means MISSING, so the value that
        // survives EntityBuffs.Write dropping zeroes - and the value a player who has never been near
        // a drone reads - is 0 = "fitted", which shows the ordinary switch rows. Naming it "Has"
        // would make an unwritten flag read as "no module installed" and hide every switch.
        public const string LootMissingCVar    = "daLootMissing";
        public const string SalvageMissingCVar = "daSalvageMissing";
        public const string HarvestMissingCVar = "daHarvestMissing";
        public const string RepairMissingCVar  = "daRepairMissing";
        public const string PlantMissingCVar   = "daPlantMissing";
        public const string DefenseMissingCVar = "daDefenseMissing";

        /// <summary>
        /// Auto-Defense's ammo, for the talk menu: 0 = no row, 1 = plenty, 2 = low, 3 = empty (see
        /// DefenseCore.AmmoState). Same reasoning as the Missing flags - 0, what an unwritten CVar
        /// reads as, is the value that leaves the menu exactly as it was before the row existed.
        /// </summary>
        public const string DefenseAmmoCVar = "daDefenseAmmo";

        /// <summary>
        /// 1 = the player's drones patrol around them (PatrolCore). The opposite polarity to the Off
        /// flags on purpose: patrol starts OFF, so the unwritten 0 is the state that has to mean off.
        /// </summary>
        public const string PatrolCVar = "daPatrol";

        /// <summary>
        /// Every buff the talk menu can add, kept permanently on the owner by
        /// <see cref="DronePatch.PrimeToggleBuffs"/>.
        ///
        /// They exist to be STACKED, not started. EntityBuffs.AddBuff fires nothing at all when it
        /// adds a buff the entity does not already have - onSelfBuffStart is raised later, on the
        /// buff's first tick - but the dialog rebuilds its row list once per click and evaluates each
        /// row's requirement only during that rebuild. A CVar written on buff start therefore lands
        /// after the only redraw, and every row shows the previous click's state. The stacking branch
        /// of AddBuff instead calls FireEvent(onSelfBuffStack) inline, so a buff that is already
        /// present writes its CVar before the menu redraws. Keeping all of these on the player is what
        /// guarantees every click takes the stacking branch.
        ///
        /// Safe to re-add only because none of them has an onSelfBuffStart effect (see Config/buffs.xml);
        /// the HasBuff guard in PrimeToggleBuffs is what keeps the drone's own tick from stacking them.
        /// </summary>
        public static readonly string[] ToggleBuffs =
        {
            "buffDaLootDisable",    "buffDaLootEnable",
            "buffDaSalvageDisable", "buffDaSalvageEnable",
            "buffDaHarvestDisable", "buffDaHarvestEnable",
            "buffDaRepairDisable",  "buffDaRepairEnable",
            "buffDaPlantDisable",   "buffDaPlantEnable",
            "buffDaDefenseDisable", "buffDaDefenseEnable",

            // Auto-Salvage's page: a take/leave pair per SalvageCategories group, plus
            // take-everything and take-nothing.
            "buffDaSalvVehiclesTake",   "buffDaSalvVehiclesLeave",
            "buffDaSalvAppliancesTake", "buffDaSalvAppliancesLeave",
            "buffDaSalvLightsTake",     "buffDaSalvLightsLeave",
            "buffDaSalvPlumbingTake",   "buffDaSalvPlumbingLeave",
            "buffDaSalvFurnitureTake",  "buffDaSalvFurnitureLeave",
            "buffDaSalvContainersTake", "buffDaSalvContainersLeave",
            "buffDaSalvOtherTake",      "buffDaSalvOtherLeave",
            "buffDaSalvAllTake",        "buffDaSalvAllLeave",

            // Its More page: one-shot requests the server answers in chat. See SalvageMenu.
            "buffDaSalvCmdSkipLast", "buffDaSalvCmdListLast", "buffDaSalvCmdUndoSkip",

            // "Patrol around me" / "Stop patrolling" on the drone's first page.
            "buffDaPatrolStart", "buffDaPatrolStop",
        };

        public static string ModPath;

        /// <summary>When set, every module logs (throttled) why it is or isn't acting.</summary>
        public static bool Debug;

        /// <summary>
        /// When set, a drone told to hold position (the vanilla "stay" command) keeps working the
        /// ground around the spot it was parked at, instead of around its owner. Its owner must still
        /// be online, but no longer has to be standing there - so a drone parked in the farm keeps
        /// reaping while you're out looting. Clear it to make a parked drone idle instead.
        /// </summary>
        public static bool WorkWhileParked = true;

        /// <summary>
        /// How far a FOLLOWING drone may be from its owner and still work (metres; 0 disables).
        /// The block modules act around the owner but deposit into the drone's bag, and drones are
        /// exempt from the chunk-loaded check, so without this a drone abandoned across the map keeps
        /// harvesting and salvaging around the player. A parked drone is exempt: working away from
        /// its owner is the entire point of parking it.
        /// </summary>
        public static float MaxOwnerDistance = 25f;

        /// <summary>Auto-Loot tunables. Generous by default - a mobile version of the loot vacuum.</summary>
        public static VacuumSettings AutoLootSettings = new VacuumSettings
        {
            ContainerRadius = 8f,
            EntityRadius = 15f,
            VerticalRadius = 6f,
        };

        /// <summary>Auto-Salvage tunables.</summary>
        public static SalvageSettings SalvageSettings = new SalvageSettings();

        /// <summary>Auto-Harvest tunables.</summary>
        public static HarvestSettings HarvestSettings = new HarvestSettings();

        /// <summary>Auto-Repair tunables.</summary>
        public static RepairSettings RepairSettings = new RepairSettings();

        /// <summary>Auto-Plant tunables.</summary>
        public static PlantSettings PlantSettings = new PlantSettings();

        /// <summary>Auto-Defense (bodyguard) tunables.</summary>
        public static DefenseSettings DefenseSettings = new DefenseSettings();

        /// <summary>Overclock meta-module tunables (speed boost for every core).</summary>
        public static OverclockSettings OverclockSettings = new OverclockSettings();

        /// <summary>Wide-Band Antenna meta-module tunables (reach boost for every core).</summary>
        public static AntennaSettings AntennaSettings = new AntennaSettings();

        /// <summary>Patrol (talk-menu order, not a module) tunables.</summary>
        public static PatrolSettings PatrolSettings = new PatrolSettings();

        public void InitMod(Mod _modInstance)
        {
            try
            {
                ModPath = _modInstance.Path;
                LoadSettings();

                // Bags, containers, item stacks and a drone's mod slots are reached by name (their shape
                // changed in game 3.3). If a later game moves them again, say so once and patch nothing,
                // rather than fail on every drone tick.
                string moved = MovedMembers();
                if (moved.Length > 0)
                {
                    TehAon.Compat.GameLog.Error("[DroneAutomation] switched off: this game build has moved " + moved
                            + ". Installed modules do nothing; drones otherwise behave as normal. Get a build for your game version.");
                    return;
                }

                // The /das command, through the game's own hook rather than a Harmony patch, so an
                // unmodified client can type into it. See DroneChat.
                ModEvents.ChatMessage.RegisterHandler(DroneChat.OnChat);

                Harmony harmony = new Harmony(HarmonyId);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
                DefenseGunRange.Install(harmony);

                int patched = 0;
                foreach (var _ in harmony.GetPatchedMethods()) patched++;
                if (patched == 0) Log.Warning("[DroneAutomation] No methods patched — every module will do nothing.");

                Log.Out($"[DroneAutomation] InitMod complete — {patched} method(s) patched, server-side only. Path: {ModPath}");
                if (AutoLootSettings.LogContainers)
                    Log.Out("[DroneAutomation][Auto-Loot] LogContainers is ON: every container the drone takes from is logged.");
            }
            catch (Exception e)
            {
                TehAon.Compat.GameLog.Error("[DroneAutomation] InitMod failed: " + e);
            }
        }

        /// <summary>The by-name accessors THIS mod calls that the running game could not supply. Only these:
        /// the shared shims carry accessors for other mods too, and one of those missing on some build
        /// is no reason to stop a drone.</summary>
        private static string MovedMembers()
        {
            var moved = new System.Collections.Generic.List<string>();
            foreach (string label in new[]
            {
                "TEFeatureStorage.items", "TEFeatureStorage.bPlayerStorage", "TEFeatureStorage.bTouched",
                "TEFeatureStorage.bTouched (write)", "LootManager.LootContainerOpened()",
                "Bag slots", "Bag.Touched", "Bag.Touched (write)", "Bag.SetSlot()",
            })
                if (TehAon.Compat.StorageCompat.IsMissing(label)) moved.Add(label);

            string items = ", " + TehAon.Compat.ItemCompat.Missing + ",";
            foreach (string label in new[]
            {
                "ItemStack.count", "ItemStack.count (write)", "ItemStack.itemValue", "ItemValue.type", "ItemValue.Quality",
            })
                if (items.Contains(", " + label + ",")) moved.Add(label);

            if (ModSlots.Missing.Length > 0) moved.Add(ModSlots.Missing);
            return string.Join(", ", moved);
        }

        /// <summary>
        /// Folds droneautomation.local.xml (if present) onto the shipped droneautomation.xml before
        /// anything is parsed.
        ///
        /// droneautomation.xml is ours: an update — a build, a re-extracted zip, a Nexus download —
        /// overwrites it, which is how new settings and their docs reach you. droneautomation.local.xml
        /// is yours: it ships in no package, so nothing ever writes over it. Put only the handful of
        /// values you want changed in it and they win over the shipped ones, e.g.
        ///
        ///     &lt;droneautomation MaxOwnerDistance="60"&gt;
        ///       &lt;autoLoot Radius="12" /&gt;
        ///     &lt;/droneautomation&gt;
        ///
        /// Attribute names and values are exactly the ones droneautomation.xml uses, so the same
        /// clamping applies. A broken local file is logged and skipped, never fatal.
        /// </summary>
        private static void ApplyLocalOverrides(XmlDocument _doc)
        {
            string localPath = Path.Combine(ModPath, "droneautomation.local.xml");
            if (!File.Exists(localPath)) return;

            try
            {
                XmlDocument local = new XmlDocument();
                local.Load(localPath);

                XmlElement baseRoot = _doc.DocumentElement;
                XmlElement localRoot = local.DocumentElement;
                if (baseRoot == null || localRoot == null) return;

                int n = MergeInto(baseRoot, localRoot);
                Log.Out($"[DroneAutomation] droneautomation.local.xml applied ({n} override(s)).");
            }
            catch (Exception e)
            {
                Log.Warning("[DroneAutomation] Ignoring malformed droneautomation.local.xml: " + e.Message);
            }
        }

        /// <summary>
        /// Copies every attribute of the local element onto the shipped one, then recurses into child
        /// elements. This config nests one level per module, so a merge that only handled the root
        /// would silently ignore every override that matters. Returns the attribute count applied.
        /// </summary>
        private static int MergeInto(XmlElement _base, XmlElement _local)
        {
            int n = 0;
            foreach (XmlAttribute a in _local.Attributes)
            {
                _base.SetAttribute(a.Name, a.Value);
                n++;
            }

            foreach (XmlNode child in _local.ChildNodes)
            {
                if (!(child is XmlElement le)) continue;

                XmlElement match = FindChild(_base, le);
                // No counterpart in the shipped file: take the local element wholesale, so a local file
                // can add a section as well as edit one.
                if (match == null)
                {
                    _base.AppendChild(_base.OwnerDocument.ImportNode(le, true));
                    n++;
                    continue;
                }
                n += MergeInto(match, le);
            }
            return n;
        }

        /// <summary>
        /// The shipped child matching a local one: same element name, and — for repeated elements that
        /// are distinguished by a name attribute — the same name. Without the name test, overriding the
        /// second of several same-named sections would edit the first.
        /// </summary>
        private static XmlElement FindChild(XmlElement _parent, XmlElement _like)
        {
            string key = _like.GetAttribute("name");
            if (string.IsNullOrEmpty(key)) key = null;

            foreach (XmlNode c in _parent.ChildNodes)
            {
                if (!(c is XmlElement ce) || ce.Name != _like.Name) continue;
                if (key == null) return ce;
                if (ce.GetAttribute("name") == key) return ce;
            }
            return null;
        }

        private static void LoadSettings()
        {
            string path = Path.Combine(ModPath, "droneautomation.xml");
            if (!File.Exists(path))
            {
                AutoLootSettings.Clamp();
                return;
            }

            try
            {
                XmlDocument doc = new XmlDocument();
                doc.Load(path);
                ApplyLocalOverrides(doc);

                ReadVacuum(doc.SelectSingleNode("/droneautomation/autoLoot"), AutoLootSettings);
                ReadSalvage(doc.SelectSingleNode("/droneautomation/autoSalvage"), SalvageSettings);
                ReadHarvest(doc.SelectSingleNode("/droneautomation/autoHarvest"), HarvestSettings);
                ReadRepair(doc.SelectSingleNode("/droneautomation/autoRepair"), RepairSettings);
                ReadPlant(doc.SelectSingleNode("/droneautomation/autoPlant"), PlantSettings);
                ReadDefense(doc.SelectSingleNode("/droneautomation/autoDefense"), DefenseSettings);
                ReadOverclock(doc.SelectSingleNode("/droneautomation/overclock"), OverclockSettings);
                ReadAntenna(doc.SelectSingleNode("/droneautomation/antenna"), AntennaSettings);
                ReadPatrol(doc.SelectSingleNode("/droneautomation/patrol"), PatrolSettings);

                XmlNode root = doc.SelectSingleNode("/droneautomation");
                if (root?.Attributes != null)
                {
                    ReadBool(root, "Debug", ref Debug);
                    ReadBool(root, "WorkWhileParked", ref WorkWhileParked);
                    ReadFloat(root, "MaxOwnerDistance", ref MaxOwnerDistance);
                    if (MaxOwnerDistance < 0f) MaxOwnerDistance = 0f;
                }
            }
            catch (Exception e)
            {
                Log.Warning("[DroneAutomation] Could not read droneautomation.xml, using defaults: " + e.Message);
            }

            AutoLootSettings.Clamp();
            SalvageSettings.Clamp();
            HarvestSettings.Clamp();
            RepairSettings.Clamp();
            PlantSettings.Clamp();
            DefenseSettings.Clamp();
            OverclockSettings.Clamp();
            AntennaSettings.Clamp();
            PatrolSettings.Clamp();
        }

        private static void ReadRepair(XmlNode _node, RepairSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.Radius);
            ReadFloat(_node, "VerticalRadius", ref _settings.VerticalRadius);
            ReadFloat(_node, "SecondsPerBlock", ref _settings.SecondsPerBlock);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
        }

        private static void ReadSalvage(XmlNode _node, SalvageSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.Radius);
            ReadFloat(_node, "VerticalRadius", ref _settings.VerticalRadius);
            ReadFloat(_node, "SecondsPerStep", ref _settings.SecondsPerStep);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
            ReadBool(_node, "SalvageWorkstations", ref _settings.SalvageWorkstations);
            ReadBool(_node, "SalvageInPOIs", ref _settings.SalvageInPOIs);
            ReadBool(_node, "SalvageSwitches", ref _settings.SalvageSwitches);
            ReadBool(_node, "SalvageVendingMachines", ref _settings.SalvageVendingMachines);
            ReadFloat(_node, "HeatMultiplier", ref _settings.HeatMultiplier);
            ReadBool(_node, "CountAsHoldingSalvageTool", ref _settings.CountAsHoldingSalvageTool);
            ReadString(_node, "SalvageToolTags", ref _settings.SalvageToolTags);
            ReadString(_node, "ChatPrefix", ref _settings.ChatPrefix);
            ReadString(_node, "NewTargetPolicy", ref _settings.NewTargetPolicy);
            ReadString(_node, "StartTargets", ref _settings.StartTargets);
            ReadBool(_node, "AnnounceNewTargets", ref _settings.AnnounceNewTargets);

            // <exclude block="..."/> children: blocks the drone must never wrench. Names take * as
            // a wildcard, and they are handed to SalvageRules, where they bind every player ahead
            // of whatever each has added in game with /das.
            _settings.ExcludedBlocks.Clear();
            SalvageRules.ConfigDeny.Clear();
            foreach (XmlNode child in _node.ChildNodes)
            {
                if (child.Name != "exclude") continue;
                string block = child.Attributes?["block"]?.Value;
                if (string.IsNullOrEmpty(block)) continue;
                _settings.ExcludedBlocks.Add(block);
                SalvageRules.ConfigDeny.Add(block);
            }
        }

        private static void ReadHarvest(XmlNode _node, HarvestSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.Radius);
            ReadFloat(_node, "VerticalRadius", ref _settings.VerticalRadius);
            ReadFloat(_node, "SecondsPerTarget", ref _settings.SecondsPerTarget);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
        }

        private static void ReadVacuum(XmlNode _node, VacuumSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.ContainerRadius);
            ReadFloat(_node, "EntityRadius", ref _settings.EntityRadius);
            ReadFloat(_node, "VerticalRadius", ref _settings.VerticalRadius);
            ReadFloat(_node, "SpeedMultiplier", ref _settings.SpeedMultiplier);
            ReadFloat(_node, "MinSecondsPerTarget", ref _settings.MinSecondsPerTarget);
            ReadFloat(_node, "ItemPickupSeconds", ref _settings.ItemPickupSeconds);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "SkipIfPlayerWithin", ref _settings.SkipIfPlayerWithin);
            ReadFloat(_node, "ThrownGraceSeconds", ref _settings.ThrownGraceSeconds);
            ReadBool(_node, "LogContainers", ref _settings.LogContainers);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
        }

        private static void ReadPlant(XmlNode _node, PlantSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.Radius);
            ReadFloat(_node, "VerticalRadius", ref _settings.VerticalRadius);
            ReadFloat(_node, "SecondsPerPlant", ref _settings.SecondsPerPlant);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
        }

        private static void ReadDefense(XmlNode _node, DefenseSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Range", ref _settings.Range);
            ReadFloat(_node, "SpreadDegrees", ref _settings.SpreadDegrees);
            ReadFloat(_node, "SecondsPerShot", ref _settings.SecondsPerShot);
            ReadFloat(_node, "MaxCatchupSeconds", ref _settings.MaxCatchupSeconds);
            ReadFloat(_node, "LowQualityReach", ref _settings.LowQualityReach);
            ReadFloat(_node, "LowQualityTimeMult", ref _settings.LowQualityTimeMult);
            ReadBool(_node, "RequireLineOfSight", ref _settings.RequireLineOfSight);
            ReadBool(_node, "RequireAmmo", ref _settings.RequireAmmo);
            ReadString(_node, "AmmoItems", ref _settings.AmmoItems);
            float magazine = _settings.MagazineSize;
            ReadFloat(_node, "MagazineSize", ref magazine);
            _settings.MagazineSize = UnityEngine.Mathf.RoundToInt(magazine);
            ReadFloat(_node, "ReloadSeconds", ref _settings.ReloadSeconds);
            ReadFloat(_node, "HeatMultiplier", ref _settings.HeatMultiplier);
        }

        private static void ReadOverclock(XmlNode _node, OverclockSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Q1TimeMult", ref _settings.Q1TimeMult);
            ReadFloat(_node, "Q6TimeMult", ref _settings.Q6TimeMult);
        }

        private static void ReadAntenna(XmlNode _node, AntennaSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Q1ReachMult", ref _settings.Q1ReachMult);
            ReadFloat(_node, "Q6ReachMult", ref _settings.Q6ReachMult);
        }

        private static void ReadPatrol(XmlNode _node, PatrolSettings _settings)
        {
            if (_node?.Attributes == null) return;

            ReadFloat(_node, "Radius", ref _settings.Radius);
            ReadFloat(_node, "MinRadius", ref _settings.MinRadius);
            ReadFloat(_node, "PauseSeconds", ref _settings.PauseSeconds);
            ReadFloat(_node, "SpeedMult", ref _settings.SpeedMult);
            ReadFloat(_node, "HoverHeight", ref _settings.HoverHeight);
            ReadBool(_node, "Hunt", ref _settings.Hunt);
            ReadFloat(_node, "ChaseRadius", ref _settings.ChaseRadius);
            ReadFloat(_node, "StandOff", ref _settings.StandOff);
            ReadFloat(_node, "ChaseSpeedMult", ref _settings.ChaseSpeedMult);
        }

        internal static void ReadFloat(XmlNode _node, string _attr, ref float _value)
        {
            string raw = _node.Attributes[_attr]?.Value;
            if (!string.IsNullOrEmpty(raw) && StringParsers.TryParseFloat(raw, out float parsed)) _value = parsed;
        }

        internal static void ReadString(XmlNode _node, string _attr, ref string _value)
        {
            string raw = _node.Attributes[_attr]?.Value;
            if (!string.IsNullOrEmpty(raw)) _value = raw;
        }

        internal static void ReadBool(XmlNode _node, string _attr, ref bool _value)
        {
            string raw = _node.Attributes[_attr]?.Value;
            if (string.IsNullOrEmpty(raw)) return;
            _value = raw == "1" || string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
