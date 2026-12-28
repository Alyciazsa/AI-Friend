using System;
using System.Linq;
using System.Text;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using HarmonyLib;
using FlowManager = Il2CppPikPok.TreeFlowManager.FlowManager;
using Il2CppDRS.Game.ShelterStations;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Survivor;
using Il2CppInterop.Runtime;
using UnityEngine;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// <summary>One of your own survivors as a follower: asked at home, on the trip next to you.</summary>
    static unsafe partial class Friend
    {
        const float AskNear = 1.8f;
        static float askSince; static bool askDone, addPlace;

        static string NameOf(Survivor s) => ITDShared.Tools.NameOf(s);
        static bool AtHome => game?.m_gameCycleManager?.m_currentCycle?.m_currentPhase is { } p && NameOf(p) == "GamePhaseShelterTask";
        static bool OnTrip => game?.m_gameCycleManager?.m_currentCycle?.m_currentPhase is { } p && NameOf(p) == "GamePhaseScavenge";

        // ---------- the job ----------

        static MapStation Table()
        {
            var all = game.m_interactableManager.m_allInteractables;
            for (int i = 0; i < all.Count; i++) if (all[i]?.m_stationModule?.TryCast<Il2CppDRS.Game.Environment.Interactable.Module.ShelterStationProviderModule.ShelterStationProviderModule>()?.m_shelterStation?.TryCast<MapStation>() is { } m) return m;
            return null;
        }

        static Il2CppSystem.Collections.Generic.List<SerializableGuid> Senders => game?.m_scavengingSurvivorsManager?.m_model?.m_scavengingSurvivorIds;
        static bool Sent(SerializableGuid who) { var all = Senders; for (int i = 0; all != null && i < all.Count; i++) if (Same(all[i], who)) return true; return false; }

        /// Where somebody works: the number of the station.
        static bool WorksAt(Survivor s, out SerializableGuid where)
        {
            where = default; var job = s.m_model.m_operationId; if (job.IsEmpty() || !game.m_operationsManager.m_operationsDict.TryGetValue(job, out var o)) return false;
            if (o?.TryCast<Il2CppDRS.Game.Character.Operating.InteractableOperation>()?.m_interactableOperationModel is not { } m) return false;
            where = m.m_interactableId; return true;
        }

        /// The follower is whoever works at the map table without having a trip of their own. That is in the saved game, so it is still true after going back to the last checkpoint.
        static Survivor Follower()
        {
            var people = game?.m_survivorManager?.m_idToCharacter; if (people == null) return null;
            SerializableGuid table = default; bool known = false;
            if (AtHome && Table() is { } t) { table = t.m_assignmentModule.Cast<Il2CppDRS.Game.Environment.Interactable.Module.AssignmentModule.InteractableAssignmentModule>().m_parent.Guid; known = true; }
            else foreach (var s in people) if (Sent(s.Value.m_guid) && WorksAt(s.Value, out table)) { known = true; break; }
            if (!known) return null;
            foreach (var s in people) if (!Sent(s.Value.m_guid) && WorksAt(s.Value, out var at) && Same(at, table) && s.Value.m_model.m_health.Value > 0f) return s.Value;
            return null;
        }

        /// The table has one more place while somebody is asked or is already there.
        static void PlacesPostfix(MapStation __instance, Il2CppSystem.Collections.Generic.List<byte> __0)
        {
            try
            {
                int want = __0.Count + (addPlace ? 1 : 0); var used = __instance.m_interactableMultiAssignmentModel?.m_operationsSlots;
                for (int i = 0; used != null && i < used.Count; i++) if (!used[i].IsEmpty()) want = Math.Max(want, i + 1);
                while (__0.Count < want) __0.Add(1);
            }
            catch (Exception e) { FriendMod.Complain("Places at the map table: " + e); }
        }

        static int CountPlaces(MapStation t)
        {
            var places = new Il2CppSystem.Collections.Generic.List<byte>(); t.FillInSlotWithCapacity(places); t.m_assignmentModule.InitSlots(places.Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<byte>>()); return places.Count;
        }

        static void TakeAlong(Survivor s)
        {
            if (!AtHome || Table() is not { } table || !game.m_playableCharacterManager.m_survivorIdToCharacterRoots.TryGetValue(s.m_guid, out var body)) return;
            if (Follower() is { } old) LeaveHome(old);
            game.m_shelterStationManager.TryUnassignAndRefundCharacter(s);
            GoesToTable(s, body); addPlace = true; try { table.m_assignmentModule.AssignCharacter(body, CountPlaces(table) - 1, 0); } finally { addPlace = false; }
            FriendMod.Log.Msg($"{NameOf(s)} is the follower now: {Follower()?.m_guid.Equals(s.m_guid)}");
        }

        static void LeaveHome(Survivor s) { game.m_shelterStationManager.TryUnassignAndRefundCharacter(s); if (Table() is { } t) CountPlaces(t); FriendMod.Log.Msg(NameOf(s) + " stays at home."); }

        // ---------- asking ----------

        /// The nearest survivor next to you, else null.
        static Survivor Nearest()
        {
            if (Me == null) return null; Survivor best = null; float far = AskNear; var here = Me.CharacterTransform.position;
            foreach (var p in game.m_playableCharacterManager.m_survivorIdToCharacterRoots)
            {
                if (p.Value == null || p.Value.m_isDisposed || p.Value.Pointer == Me.Pointer) continue;
                float d = Apart(p.Value.CharacterTransform.position, here); if (d >= far) continue;
                if (game.m_survivorManager.GetSurvivorById(p.Key) is { } s) { best = s; far = d; }
            }
            return best;
        }

        static CharacterRoot BodyAtHome(Survivor s)
        {
            if (s != null) foreach (var p in game.m_playableCharacterManager.m_survivorIdToCharacterRoots) if (Same(p.Key, s.m_guid) && p.Value != null && !p.Value.m_isDisposed) return p.Value;
            return null;
        }

        static void HoldToAsk(bool down)
        {
            if (!down) { askSince = 0f; askDone = false; return; }
            if (askDone || Popup.Busy || !AtHome || FlowManager.Instance?.ActiveState?.name != "ShelterHud") return;
            if (askSince == 0f) askSince = Time.realtimeSinceStartup;
            if (BodyAtHome(Nearest()) is { } near) KeySign(near, Set.TradeKey, (Time.realtimeSinceStartup - askSince) / TradeHold);
            if (Time.realtimeSinceStartup - askSince < TradeHold) return;
            askDone = true; AskNearest();
        }

        static string AskNearest()
        {
            if (Nearest() is not { } s) return "nobody is near"; var name = NameOf(s);
            if (Guest) { Say("The host picks the follower."); return "guest"; }
            if (online != null && cPuppet() is { m_isDisposed: false } p && BodyAtHome(s)?.Pointer == p.Pointer) { Say($"The other player plays {name}."); return "player 2"; }
            if (Sent(s.m_guid)) { Say(name + " goes on their own trip."); return "own trip"; }
            var now = Follower();
            if (now != null && Same(now.m_guid, s.m_guid))
                Popup.Ask("Follower", $"{name} is your follower.\nShould {name} stay at home instead?", "Stay home", "Come with me", () => LeaveHome(s));
            else
                Popup.Ask("Follower", $"Do you want {name} to be your follower on this scavenging trip?" + (now != null ? $"\n{NameOf(now)} stays at home then." : !s.m_model.m_operationId.IsEmpty() ? $"\n{name} stops the current job." : ""), "Yes", "No", () => TakeAlong(s));
            return "asked " + name;
        }

        static void PatchFollower(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Il2CppDRS.Game.Character.CharacterRoot), nameof(Il2CppDRS.Game.Character.CharacterRoot.SetTagDescription)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(TagPrefix))));
            h.Patch(AccessTools.Method(typeof(MapStation), nameof(MapStation.FillInSlotWithCapacity)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(PlacesPostfix))) { priority = Priority.Last });
        }

    }
}
