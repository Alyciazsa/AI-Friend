using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppDRS.Game.Actions.Survivor;
using Il2CppDRS.Game.Survivor;
using FlowManager = Il2CppPikPok.TreeFlowManager.FlowManager;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;
using UnityEngine;
using HarmonyLib;
using Il2CppDRS.Game.GamePhase;
using Il2CppDRS.Model.Relationship;
using Il2CppDRS.Presentation.UI.Survivor;

namespace ITDFriend
{
    /// Two who went on a trip together and both came home get along better, in the game's own numbers (-15 to 15; its own events give 0.5 to 3).
    static unsafe partial class Friend
    {
        const float TripBond = 1f;
        static (Survivor Boss, Survivor Follower) wentOut; static readonly Queue<string> closer = new(); static float nextCloser; static Guid tripCause;

        static void BothHome()
        {
            var (a, b) = wentOut; wentOut = default; if (a == null || b == null || !(a.m_model.m_health.Value > 0f) || !(b.m_model.m_health.Value > 0f)) return;
            try
            {
                var h = game.m_survivorManager.m_relationshipHandler; if (!h.m_relationshipModel.TryGetRelationshipForSurvivors(a.m_guid, b.m_guid, out var pair) || pair == null) return;
                float was = pair.Affinity; var cause = Guid.NewGuid(); tripCause = cause; // the game lets the same cause count only once in ten days and nights
                h.DRS_Game_Survivor_IRelationshipHandler_AlterAffinity(a.m_guid, b.m_guid, TripBond, *(SerializableGuid*)&cause);
                FriendMod.Log.Msg($"{NameOf(a)} and {NameOf(b)} both came home: {was:0.##} > {pair.Affinity:0.##}"); if (pair.Affinity > was) closer.Enqueue($"{NameOf(a)} and {NameOf(b)} get along better now.");
            }
            catch (Exception e) { FriendMod.Complain("Friendship: " + e); }
        }

        static void PatchBond(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(GamePhaseCycleSummary), nameof(GamePhaseCycleSummary.PresentCycleSummary)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(DayLogPrefix))));
            h.Patch(AccessTools.Method(typeof(SurvivorRelationshipEventUI), nameof(SurvivorRelationshipEventUI.Populate)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(DayLogRowPrefix))), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(DayLogRowPostfix))));
        }

        /// The game's Day Log only lists changes with a reason it knows. The trip gets its own row there, with the game's own roundel.
        static void DayLogPrefix(GamePhaseCycleSummary __instance)
        {
            if (tripCause == default) return;
            try
            {
                var rows = __instance.m_affinityChangeModelsToShow; var all = game?.m_survivorManager?.m_relationshipHandler?.m_relationshipModel?.m_affinityChangeHistory; if (rows == null || all == null) return;
                for (int i = all.Count - 1; i >= 0; i--) if (all[i] is { } c && G(c.m_causeGuid) == tripCause)
                {
                    foreach (var r in rows) if (r?.Pointer == c.Pointer) return; if (!(c.m_affinityAfter > c.m_affinityBefore)) return;
                    rows.Add(c); closer.Clear(); FriendMod.Log.Msg("The trip together is in the Day Log."); return;
                }
            }
            catch (Exception e) { FriendMod.Complain("Day Log: " + e); }
        }

        static void DayLogRowPrefix(SurvivorRelationshipEventUI __instance) { if (__instance.m_eventDescriptionText is { enabled: false } words) words.enabled = true; } // the game uses its rows again
        static void DayLogRowPostfix(SurvivorRelationshipEventUI __instance, AffinityChangeModel __0)
        {
            if (tripCause == default || __0 == null || G(__0.m_causeGuid) != tripCause) return;
            try
            {
                var words = __instance.m_eventDescriptionText; if (words == null) return; words.enabled = false; words.gameObject.SetActive(true); // it would put its own words back
                foreach (var t in words.GetComponentsInChildren<Il2CppPikPok.UI.ASmartText>(true)) t.text = ITDShared.Tongue.T("Came home safely from a trip together.");
            }
            catch (Exception e) { FriendMod.Complain("Day Log row: " + e); }
        }

        /// Told at home, one after the other.
        static void TellCloser()
        {
            if (closer.Count == 0 || !AtHome || Popup.Busy || Time.unscaledTime < nextCloser || FlowManager.Instance?.ActiveState?.name != "ShelterHud") return;
            nextCloser = Time.unscaledTime + 5f; Say(closer.Dequeue());
        }

    }
}
