using System;
using HarmonyLib;
using Il2CppDRS.AI.Public;
using Il2CppDRS.Game.AI;
using Il2CppDRS.Game.AI.AnchorPointSystem;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.AI.Pathfinding;
using Il2CppDRS.Database.AI.Navigation;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Operating;
using Il2CppDRS.Game.Character.States.ConcreteStates;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Pathfinding;
using Il2CppDRS.Pathfinding.Algorithm;
using UnityEngine;

namespace ITDFriend
{
    /// At home: the game puts everybody straight at the place of their work. A new follower goes to the map table on foot instead.
    static unsafe partial class Friend
    {
        const float GoesMost = 45f, GoesRun = 2.5f;
        static Survivor goes; static CharacterRoot goesBody; static ShelterSurvivorAiEntity goesAi; static Vector3 goesTo, goesLast; static float goesSince, goesMoved; static bool goesRuns;

        static void PatchWalk(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(SurvivorOperatingProvider), nameof(SurvivorOperatingProvider.DRS_Game_Character_Operating_IOperatingProvider_IsOperatingAtPosition)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(AtWorkPrefix))));
            h.Patch(AccessTools.Method(typeof(OperatingState), nameof(OperatingState.RefreshPosition)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(PlacePrefix))));
        }
        /// Somebody who leaves other work for this would be put at the table in the same moment.
        static bool PlacePrefix(OperatingState __instance) => goesBody == null || __instance.m_stateMachine?.Root is not { } r || r.Pointer != goesBody.Pointer;

        /// Not at work yet as long as they are on the way.
        static bool AtWorkPrefix(CharacterRoot __0, ref bool __result) { if (goesBody == null || __0 == null || __0.Pointer != goesBody.Pointer) return true; __result = false; return false; }

        /// Has to be called before they get the job.
        static void GoesToTable(Survivor s, CharacterRoot body)
        {
            ArrivedAtTable(null); if (body == null || Me != null && body.Pointer == Me.Pointer || cPuppet?.Invoke()?.Pointer == body.Pointer) return; // people who are played walk by themselves
            if (!game.m_nonPlayableCharacterManager.m_aiManager.m_characterRootToAiEntity.TryGetValue(body, out var e) || e?.TryCast<ShelterSurvivorAiEntity>() is not { m_pathfindingSystem: not null } a) { FriendMod.Log.Msg(NameOf(s) + " can't walk here."); return; }
            goes = s; goesBody = body; goesAi = a; goesTo = default; goesLast = body.CharacterTransform.position; goesSince = goesMoved = Time.time; goesRuns = false; NeedPath();
            a.m_hfsmRunner?.Stop(); a.m_pathfindingSystem.TraversalHandler?.StopTraversing(); // leaves the window or the wall they lean on
            var parts = a.m_systemsList?.TryCast<Il2CppSystem.Collections.Generic.List<IAiSystem>>(); for (int i = 0; parts != null && i < parts.Count; i++) if (parts[i]?.TryCast<AnchorPointSystem>() is { } rest) rest.Cast<IAnchorPointSystem>().ClearReservedAnchorPoint();
        }

        static void ArrivedAtTable(string how)
        {
            if (goesBody == null) return; if (how != null) FriendMod.Log.Msg($"{NameOf(goes)} {how} after {Time.time - goesSince:0.0} s.");
            try { if (!goesBody.m_isDisposed) { goesAi.m_pathfindingSystem.TraversalHandler?.StopTraversing(); var k = (byte*)goesAi.m_inputsRef.Pointer + 0x10; k[Sprint] = 0; *(float*)k = 0f; goesAi.m_hfsmRunner?.Start(); } } catch (Exception e) { FriendMod.Complain("At the table: " + e); }
            goes = null; goesBody = null; goesAi = null;
        }

        /// In place of the game's own idea of what to do.
        static void StepToTable()
        {
            var now = Time.time; var here = goesBody.CharacterTransform.position;
            if (goes.m_model.m_operationId.IsEmpty()) { if (now - goesSince > .5f) ArrivedAtTable("stays at home"); return; }
            if (goesTo == default)
            {
                if (now - goesSince > .3f && Follower() is var f && (f == null || !Same(f.m_guid, goes.m_guid))) { ArrivedAtTable("is not the follower"); return; }
                if (!game.m_operationsManager.m_operationsDict.TryGetValue(goes.m_model.m_operationId, out var o) || o?.TryCast<InteractableOperation>() is not { } job) return;
                var spot = job.Cast<ISurvivorOperation>().GetOperatingPosition(goesBody); if (spot == null) { ArrivedAtTable("has no place at the table"); return; } goesTo = spot.position; goesTo.z = 0f;
            }
            float side = Mathf.Abs(here.x - goesTo.x), up = Mathf.Abs(here.y - goesTo.y); if (side < .35f && up < .8f) { ArrivedAtTable("is at the table"); return; }
            if ((here - goesLast).sqrMagnitude > .04f) { goesLast = here; goesMoved = now; } else if (now - goesMoved > 6f) { ArrivedAtTable("got stuck at " + At(here)); return; }
            var s = goesAi.m_pathfindingSystem; var t = s.TraversalHandler; var found = s.GetPathWithId(pathId, out var path, goesTo, .3f, default); goesRuns = up > .8f || side > GoesRun;
            if (found != ShortestPathResult.PathFound || path == null) { if (now - goesSince > 3f && now - goesMoved > 3f) ArrivedAtTable("found no way"); return; }
            t.UpdateCurrentPathfindingTraversalParams(new PathfindingTraversalParams(goesTo, 1f, new IReadOnlyPathfindingPath(path.Pointer), pathParameters)); if (!t.TraversingPath) t.TryStartTraversing();
        }

        /// Every frame, after the thinking.
        static void HoldTableWalk()
        {
            if (goesBody == null) return;
            if (!AtHome || goesBody.m_isDisposed || Me != null && Me.Pointer == goesBody.Pointer || Time.time - goesSince > GoesMost) { ArrivedAtTable("stopped walking"); return; }
            ((byte*)goesAi.m_inputsRef.Pointer + 0x10)[Sprint] = (byte)(goesRuns ? 1 : 0);
        }
    }
}
