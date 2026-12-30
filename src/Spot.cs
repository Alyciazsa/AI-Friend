using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Mode;
using Il2CppDRS.Game.Environment.Interactable.Module.PeekingModule;
using Il2CppDRS.Game.Environment.Interactable.Module.UnlockModule;
using Il2CppDRS.Game.Environment.Interactable.Response;
using UnityEngine;

namespace ITDFriend
{
    /// Things that open a way: a locked door, a roller door, a hatch, a vent, a ladder that comes down. Nothing here knows a map: what a thing is and what it needs is read from the thing itself, at the moment they stand there.
    /// They walk to its circle, hold the button, and look again: first the lock, which uses up the tool, then the thing behind it.
    static unsafe partial class Friend
    {
        static Interactable spotIt; static Bounds spotArea; static IntPtr spotState; static float spotSince, spotWaySince, spotRest; static int spotPresses; static Vector3 spotLast;

        static readonly string[] Story = { "SM_", "Airlift", "Spillzone", "TheNetwork", "HoD", "Dottie", "Recruit" };
        static bool IsStory(Interactable it) => it.m_data?.name is { } n && Story.Any(s => n.StartsWith(s, StringComparison.OrdinalIgnoreCase));
        static string TypeName(Il2CppSystem.Object o) => o?.GetIl2CppType()?.Name ?? "";
        static bool HasLock(Interactable it) => it.m_unlockModule is { } u && u.IsLocked(root) && u.TryCast<IUnlockWithItemModule>() != null;

        /// What holding the button does now. Null: in this state there is nothing to hold.
        static InteractableState.ModeBehaviourSet HoldUseOf(Interactable it)
        {
            if (it.m_activeState?.m_modeBehaviourSets is { } sets) foreach (var set in sets) if (set?.m_mode?.TryCast<HoldInteractionMode>() != null && set.m_responses is { Length: > 0 }) return set;
            return null;
        }

        static bool OpensWay(Interactable it)
        {
            if (it?.m_model == null || it.m_interactableObject == null || it.m_modules == null || IsStory(it) || HoldUseOf(it) is not { } use) return false;
            if (HasLock(it)) return true; if (it.m_unlockModule is { } u && u.IsLocked(root)) return false;
            foreach (var m in it.m_modules) if (m.Value?.TryCast<InteractablePeekingModule>() != null) return false; // a door that isn't locked: they walk through it, that opens it
            foreach (var st in it.m_states) if (st?.m_onStateEnterResponses != null) foreach (var r in st.m_onStateEnterResponses) if (TypeName(r?.TryCast<Il2CppSystem.Object>()).Contains("PathfindingObstacle")) return true;
            foreach (var r in use.m_responses) if (r?.TryCast<UnityEventResponse>()?.m_eventWrapper?.m_event is { } e && WaysIn(e, 0)) return true;
            return false;
        }
        static bool WaysIn(UnityEngine.Events.UnityEventBase e, int deep)
        {
            for (int n = 0; e != null && n < e.GetPersistentEventCount(); n++)
            {
                var c = e.m_PersistentCalls.GetListener(n); if (c.methodName == "SetNodeDisabled") return true; var t = c.target; if (t == null) continue;
                if (TypeName(t).Contains("PathfindingProvider") || new[] { "Vault", "Ladder", "Ledge", "Traversal", "PathfindingProvider" }.Any(w => t.name.Contains(w))) return true;
                if (deep < 2 && t.TryCast<Il2CppDRS.Game.Environment.PersistentEventTrigger>() is { } p && WaysIn(p.m_onInitialTrigger, deep + 1)) return true;
            }
            return false;
        }

        /// Where its circle comes up. The left and the right side of a door together.
        static bool CircleOf(Interactable it, out Bounds area)
        {
            area = default; bool any = false;
            foreach (var x in CirclesOf(it)) if (x.isActiveAndEnabled && x.m_isEnabled && x.GetComponent(Il2CppType.Of<Collider>())?.TryCast<Collider>() is { enabled: true } c) { if (any) area.Encapsulate(c.bounds); else area = c.bounds; any = true; }
            return any;
        }

        static Interactable SpotAt(Vector3 at, out Bounds area)
        {
            area = default; Interactable best = null; float least = 99f; var all = game?.m_interactableManager?.m_allInteractables;
            for (int i = 0; root != null && all != null && i < all.Count; i++)
            {
                var it = all[i]; if (it?.m_interactableObject == null) continue; var p = it.m_interactableObject.transform.position; float d = Mathf.Abs(p.x - at.x); if (d >= least || d > 1.6f || Mathf.Abs(p.y - at.y) > 4f) continue;
                if (!OpensWay(it) || !CircleOf(it, out var a)) continue; if (at.x < Mathf.Min(a.min.x, p.x - .4f) || at.x > Mathf.Max(a.max.x, p.x + .4f) || at.y < Mathf.Min(a.min.y, p.y) - .4f || at.y > Mathf.Max(a.max.y, p.y) + 1.2f) continue;
                least = d; best = it; area = a;
            }
            return best;
        }

        static void OpenSpot(Interactable it, Bounds area)
        {
            Stop(); toSearch.Clear(); spotIt = it; spotArea = area; spotState = it.m_activeState?.Pointer ?? IntPtr.Zero; spotSince = spotWaySince = Time.time; spotRest = 0f; spotPresses = 0; Give(Order.Open);
            FriendMod.Log.Msg($"To open: {it.m_interactableObject.name} at {At(it.m_interactableObject.transform.position)}{(HasLock(it) ? ", " + LockedWord(it) : "")}");
        }

        static void SpotDone(string word)
        {
            Stop(); if (spotIt?.m_interactableObject != null) { var at = spotIt.m_interactableObject.transform.position; FriendMod.Log.Msg($"Opening at {At(at)}: {word ?? "done"}"); if (!string.IsNullOrEmpty(word)) SayBoth(word, at + Vector3.up * 1.6f); }
            spotIt = null; Give(Order.Follow);
        }

        static void OpenThere(Vector3 my, bool sneaking, float now)
        {
            var it = spotIt; if (it?.m_model == null || it.m_interactableObject == null) { SpotDone(null); return; }
            bool locked = HasLock(it), crouch = sneaking || now - sneakSeen < 1f; if (locked && !it.m_unlockModule.CanUnlock(root)) { Speak(Talk.Locked, 3f); SpotDone(LockedWord(it)); return; }
            if (pressing == null && !locked && ((it.m_activeState?.Pointer ?? IntPtr.Zero) != spotState || HoldUseOf(it) == null)) { SpotDone(null); return; } // it is open
            var p = it.m_interactableObject.transform.position; float side = my.x < p.x ? -1f : 1f, x = Mathf.Clamp(my.x, spotArea.min.x + .15f, Mathf.Max(spotArea.min.x + .15f, spotArea.max.x - .15f));
            if (Blocks(it) && Mathf.Abs(x - p.x) < DoorSpace) x = p.x + side * Mathf.Min(DoorSpace, Mathf.Max(.3f, (side < 0 ? p.x - spotArea.min.x : spotArea.max.x - p.x) - .15f)); // not in the doorway itself
            if (!Floor(new Vector3(x, Mathf.Min(spotArea.center.y, spotArea.min.y + 1f), 0f), out var goal)) goal = new Vector3(x, p.y, 0f);
            if (pressing == null && (Mathf.Abs(my.x - goal.x) > .4f || Mathf.Abs(my.y - goal.y) > 1f))
            {
                if (Apart(my, spotLast) > .3f) { spotLast = my; spotWaySince = now; } if (now - spotWaySince > StandMost || now - spotSince > WayMost) { SpotDone("Can't get there"); return; }
                why = "goes to open it"; WalkTo(null, goal, .2f, .35f, Apart(my, goal) > RunFrom && !crouch, crouch); return;
            }
            StopWalking(); Keys[Sneak] = (byte)(crouch ? 1 : 0); why = locked ? "opens the lock" : "opens it"; if (now < spotRest) return;
            switch (Press(it, now))
            {
                case Pressed.Unlocked: case Pressed.Used when locked: FriendMod.Log.Msg($"Opened the lock at {At(p)}."); spotRest = now + .8f; spotPresses = 0; return;
                case Pressed.Used: SpotDone(null); return;
                case Pressed.No: if (++spotPresses > 2) SpotDone("Can't get there"); else { LetGo(); spotRest = now + .3f; } return;
            }
        }
        static bool Blocks(Interactable it) { foreach (var st in it.m_states) if (st?.m_onStateEnterResponses != null) foreach (var r in st.m_onStateEnterResponses) if (TypeName(r?.TryCast<Il2CppSystem.Object>()).Contains("PathfindingObstacle")) return true; return false; }
    }
}
