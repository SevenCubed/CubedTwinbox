using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MelonLoader;
using Menace.SDK;
using FactionType = Menace.SDK.FactionType;
using Mission = Il2CppMenace.Strategy.Mission;
using Menace.ModpackLoader;
using UnityEngine;
using Il2CppMenace.Strategy;
using Il2CppMenace.Tactical;
using Il2CppBindingFlags = Il2CppSystem.Reflection.BindingFlags;

namespace CubedTwinbox
{
    public class CubedPlugin : IModpackPlugin
    {
        private static MelonLogger.Instance _log;
	    private HarmonyLib.Harmony _harmony;
		private static readonly System.Random _rng = new System.Random();
	    private bool _patchesApplied;
        private static bool _debug = true;

        public void OnInitialize(MelonLogger.Instance logger, HarmonyLib.Harmony harmony)
        {
            _log = logger;
            _harmony = harmony;
        }

     	public void OnSceneLoaded(int buildIndex, string sceneName) {		     	
	     	// Apply patches once, after the game assembly is available
	        if (!_patchesApplied)
	        {
	            ApplyPatches();
	            _patchesApplied = true;
                _log.Msg("Cubed patches applied!");
	        }
		}
        public void OnGUI() { }

        public void OnUpdate() { }
		
        private void ApplyPatches()
        {
            // Postfix patch by type name and method name.
            // GamePatch resolves the type in Assembly-CSharp and applies the
            // Harmony patch. Returns false on failure instead of throwing.
            bool ok = GamePatch.Postfix(
                _harmony,
                "Army",                           // target type name
                "CreateArmy",                                 // target method name
                typeof(CubedPlugin).GetMethod(
                    nameof(CubedReplaceUnitsPost),
                    BindingFlags.Static | BindingFlags.NonPublic)
            );

            if (ok)
                _log.Msg("Patched Post-CreateArmy");
            else
                _log.Warning("Failed to Post-patch");
            
            // Prefix patch -- can use GameType instead of a string
            ok = GamePatch.Prefix(
                    _harmony,
                    "Army",
                    "CreateArmy",
                    typeof(CubedPlugin).GetMethod(
                        nameof(CubedAddToArmyListPre),
                        BindingFlags.Static | BindingFlags.NonPublic)
                );
        
            if (ok)
                _log.Msg("Patched Pre-CreateArmy");
            else
                _log.Warning("Failed to Pre-patch");
            
        }
        // Pre-Create Army stuff
        private static readonly string[] _armyListOptions = {
            "army.cubed_mercenary_list_green",
            "army.cubed_mercenary_list_mirage",
            "army.cubed_mercenary_list_antiqua",
        };

        private static bool CubedAddToArmyListPre(ref int _budget, ref ArmyTemplate _template)
        {
            int faction = (int)_template.FactionType;
            var mission = GetMission();
            // This conditional could be expanded on for different faction types and different sublists.
            // Mission var does nothing yet, but can be used to alter lists based on mission parameters like weather/light/biome.
            // As the methods only add and are non-destructive, it shouldn't behard to combine these.
            if (faction == (int)FactionType.RogueArmy) {
                string chosenArmy = _armyListOptions[_rng.Next(_armyListOptions.Length)];
                _log.Msg($"FactionType is {_template.FactionType}. Template chosen is {chosenArmy}! ");
                GameObj armyTemplate = GameQuery.FindByName("ArmyTemplate", chosenArmy);

                if (!armyTemplate.IsNull) {
                    var mercUnits = armyTemplate.As<ArmyTemplate>().PossibleUnits;
                
                    foreach (var entry in mercUnits)
                    {
                        _log.Msg($"Adding merc unit: {entry.Template.name}");
                        _template.PossibleUnits.Add(entry);
                    }
                }
                else {
                    _log.Msg($"Something went wrong when trying to add {chosenArmy} units.");
                }
            }
            else {
                _log.Msg($"Army is {_template.FactionType}, no mercenaries will be added.");
            }
            return true;
        }

        // Post Create Army stuff
        private static readonly string _unitToReplaceString = "enemy.rogue_army_sniper_team_jaeger";

        private static readonly string[] _walkerTemplates = {
        "enemy.cubed_mercenary_walker_rainmaker",
        "enemy.cubed_mercenary_walker_assault",
        "enemy.cubed_mercenary_walker_pyro",
        "enemy.cubed_mercenary_walker_scourer",
        "enemy.cubed_mercenary_walker_devastator"
        };

        private static void CubedReplaceUnitsPost(Army __result, ArmyTemplate _template)
        {
            var mission = GetMission();
            // This is where we can add conditionals for post-creation changing/adding of units based on mission parameters.
            int faction = (int)_template.FactionType;
            if (faction == (int)FactionType.RogueArmy)
            {
                _log.Msg("Rogue Army detected, checking for walkers to replace!");
                // Could make this an array as well, so we can replace multiple units at once. This'll require a substantial rewrite, though.
                // Alternatively, the template array could be hoisted inside the loop, so you can loop over the unitReplace array.
                // Shittier performance but I doubt it's a big difference.
                var unitToReplace = GameQuery.FindByName("EntityTemplate", _unitToReplaceString).As<EntityTemplate>();

                if (unitToReplace == null)
                {
                    _log.Warning("Could not resolve the template to replace, returning early.");
                    return;
                }

                var entries = __result.m_Entries;
                var entriesToAdd = new List<ArmyEntry>();
                ArmyEntry entryToRemove = null;

                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry.EntityTemplate != unitToReplace) continue;

                    entries[i].m_Amount = 25; // This is just for debugging, to ensure enough units are populated to replace
                    int count = entry.m_Amount;

                    for (int j = 0; j < count; j++)
                    {
                        string randomString = _walkerTemplates[_rng.Next(_walkerTemplates.Length)];
                        var randomTemplate = GameQuery.FindByName("EntityTemplate", randomString).As<EntityTemplate>();
                        
                        if(randomTemplate == null) {
                            _log.Warning("Could not resolve the custom template, continuing the replacement loop.");
                            continue;
                        }

                        ArmyEntry newEntry = new ArmyEntry(entry.Pointer);
                        newEntry.EntityTemplate = randomTemplate;
                        newEntry.m_Amount = 1;
                        entriesToAdd.Add(newEntry);
                    }
                    entryToRemove = entry;
                }

                foreach (var entry in entriesToAdd)
                    entries.Add(entry);

                if (entryToRemove != null)
                    entries.Remove(entryToRemove);
            }
        }

        //Helpers
            
        /* Returns the active Mission object, or null if unavailable.
        Useful properties:
        m_Biome.BiomeType
        m_Weather.name
        m_Difficulty.DifficultyType
        m_LightConditions
        m_ReinforcementsEnabled  bool
        m_Template.name */
        private static Mission GetMission()
        {
            var missionPreview = UnityEngine.Object.FindObjectOfType<MissionPreview>();
            if (missionPreview == null)
            {
                _log.Warning("No MissionPreview found.");
                return null;
            }
            var mission = missionPreview.m_CurrentlyGeneratedMission
                    ?? missionPreview.m_ReadyMission
                    ?? missionPreview.m_ScheduledMission;

            if (mission == null)
            {
                _log.Warning("No mission found.");
                return null;
            }
            if (_debug){
                _log.Msg($"Biome Type: {mission.m_Biome.BiomeType}");
                _log.Msg($"Weather: {mission.m_Weather.name}");
                _log.Msg($"Difficulty: {mission.m_Difficulty.DifficultyType}");
                _log.Msg($"Light Conditions: {mission.m_LightConditions}");
                _log.Msg($"Reinforcements Enabled: {mission.m_ReinforcementsEnabled}");
                _log.Msg($"Mission Template name: {mission.m_Template.name}");
            }
            return mission;
        }
	}
	
}