using System;
using System.Linq;
using HarmonyLib;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Corpse;
using Il2CppDRS.Utils;
using Il2CppPikPok.TreeFlowManager;
using UnityEngine;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// The follower's death is a survivor's death: gone for good, the body stays on the map with the bag. Then you decide: go on, or back to the start of the phase.
    static unsafe partial class Friend
    {
        static float askDeathAt; static string deadName; static Il2CppDRS.Game.Survivor.Survivor dead;

        static void PatchDeath(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(CorpseManager), nameof(CorpseManager.AddCorpseForNPC)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(NpcCorpsePrefix))));
            h.Patch(AccessTools.Method(typeof(Il2CppDRS.Model.Location.NpcSpawning.NpcSpawnLayoutModel), "ProcessAfterScavenge"), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(LeavingPrefix))));
        }

        /// You leave the map (the first thing the game does then is to tidy up the list of the people there). A follower who still lies there is left behind: dead, with the bag.
        static void LeavingPrefix()
        {
            if (Coop) return; if (hers is not { } f) { if (Here && status.m_model.m_health.Value > 0f && who != null && wentOut.Follower != null && Same(who.m_guid, wentOut.Follower.m_guid)) BothHome(); return; }
            try
            {
                FriendMod.Log.Msg($"{NameOf(f.Who)} was left behind."); hers = null; var body = f.Body; Dies(f); askDeathAt = 0f; carried = null; unpacked = true;
                game.m_corpseManager.AddCorpseForSurvivor(body, f.Who.m_model.Guid);
            }
            catch (Exception e) { FriendMod.Complain("Left behind: " + e); }
        }

        /// The game leaves the body of an NPC behind. For the follower it has to be the survivor's.
        static bool NpcCorpsePrefix(CorpseManager __instance, CharacterRoot __0)
        {
            if (dead == null || __0 == null || root == null || __0.Pointer != root.Pointer) return true;
            try { FriendMod.Log.Msg("Bag before: " + (__0.m_inventory == null ? "none" : Items(__0.m_inventory)) + " same bag " + (Bag != null && __0.m_inventory?.Pointer == Bag.Pointer)); __instance.AddCorpseForSurvivor(__0, dead.m_model.Guid); FriendMod.Log.Msg($"The body of {deadName} stays here with the bag."); return false; }
            catch (Exception e) { FriendMod.Complain("The body: " + e); return true; }
        }

        static void FollowerDied(Il2CppDRS.Game.Survivor.Survivor s) { dead = s; deadName = NameOf(s); askDeathAt = Time.time + 3f; }

        static void UpdateDeath()
        {
            if (dead == null) return;
            if (!OnTrip) { dead = null; askDeathAt = 0f; return; }
            if (Coop && askDeathAt != 0f && Time.time >= askDeathAt) { askDeathAt = 0f; string n = deadName; if (Host) cDied?.Invoke(n); else Send(Mail.Died, w => w.Write(n)); return; } // the host decides, as for the players
            if (askDeathAt == 0f || Time.time < askDeathAt || Popup.Busy || Me == null) return;
            askDeathAt = 0f; bool can = game.m_gameCycleManager?.m_currentCycle?.m_currentPhase?.TryCast<Il2CppDRS.Game.GamePhase.GamePhaseScavenge>()?.RestartPhasePermitted() ?? false;
            Popup.Ask(deadName + " died", can ? $"{deadName} is dead.\nGo on without {deadName}, or restart this phase?" : $"{deadName} is dead.", "Continue", can ? "Restart" : "Continue", null, can ? Restart : null, true);
        }


        /// Back to the start of the phase, the way the game's own Dead screen does it.
        static void Restart()
        {
            var flow = FlowManager.Instance; FriendMod.Log.Msg("Back to the start of the phase."); dead = null;
            flow.Cast<IRestartFlowHandler>().SetRestartFlow(game.Cast<IGameSaveManager>().SaveSlotInfo); flow.Restart();
        }
    }
}
