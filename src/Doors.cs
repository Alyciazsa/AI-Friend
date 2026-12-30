using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Mode;
using Il2CppDRS.Game.Environment.Interactable.Module.PeekingModule;
using Il2CppDRS.Game.Environment.Interactable.Response;
using UnityEngine;

namespace ITDFriend
{
    /// Closing doors behind you. Only doors that one of you opened, and only when everybody is through. Doors that were open before stay as they are.
    static unsafe partial class Friend
    {
        sealed class DoorBehind { public Interactable It; public IInteractablePeekingModule Look; public Vector3 At; public bool Open, Ours, Through; public float BossSide, MySide, ClosingSince, HoldSince, LeaveAlone; }

        static readonly List<DoorBehind> doorsHere = new(); static int doorCount = -1; static float doorsNext;
        const float DoorFar = 6f, DoorHigh = 1.5f, OthersNear = 12f, DoorSpace = .9f;

        static void ForgetDoors() { doorsHere.Clear(); doorCount = -1; }

        static bool LevelWith(Vector3 p, DoorBehind d) => p.y > d.At.y - DoorHigh && p.y < d.At.y + DoorHigh;
        static float SideOf(Vector3 p, DoorBehind d) => p.x < d.At.x ? -1f : 1f;

        /// All the time, also in a fight: who opened a door, and has anybody gone through since. It is closed when everybody is on the same side then.
        static void WatchDoors(Vector3 my, Vector3 boss)
        {
            var all = game?.m_interactableManager?.m_allInteractables; if (all == null) { ForgetDoors(); return; }
            if (all.Count != doorCount)
            {
                doorCount = all.Count; var known = doorsHere.ToDictionary(d => d.It.Pointer); doorsHere.Clear();
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] is not { m_modules: not null } it || it.m_interactableObject == null) continue; if (known.TryGetValue(it.Pointer, out var old)) { doorsHere.Add(old); continue; }
                    foreach (var m in it.m_modules) if (m.Value?.TryCast<InteractablePeekingModule>() is { } p) { var look = p.Cast<IInteractablePeekingModule>(); doorsHere.Add(new DoorBehind { It = it, Look = look, At = it.m_interactableObject.transform.position, Open = look.IsDoorOpen }); break; }
                }
            }
            foreach (var d in doorsHere)
            {
                if (d.It.m_model == null) continue; bool open = d.Look.IsDoorOpen;
                if (open && !d.Open)
                {
                    bool Close(CharacterRoot r) => r != null && !r.m_isDisposed && r.CharacterTransform.position is var p && LevelWith(p, d) && Mathf.Abs(p.x - d.At.x) < 2.2f;
                    d.Ours = Close(root) || Close(Me) || Close(Other); d.Through = false; d.BossSide = SideOf(boss, d); d.MySide = SideOf(my, d); d.ClosingSince = d.HoldSince = d.LeaveAlone = 0f;
                }
                d.Open = open; if (!open) { d.Ours = false; continue; } if (!d.Ours) continue;
                if (LevelWith(boss, d) && SideOf(boss, d) != d.BossSide || LevelWith(my, d) && SideOf(my, d) != d.MySide) d.Through = true;
            }
        }

        /// Goes to the door they all came through and closes it. Also between two quiet kills, to be out of sight behind it. False: there is none to close now.
        static bool CloseDoor(Vector3 my, Vector3 boss, bool sneaking, float now, bool hides = false)
        {
            if (!Set.CloseDoors.Value) return false;
            foreach (var d in doorsHere)
            {
                if (!d.Open || !d.Ours || !d.Through && !hides || now < d.LeaveAlone || !LevelWith(my, d) || Mathf.Abs(my.x - d.At.x) > DoorFar) { d.ClosingSince = d.HoldSince = 0f; continue; }
                float side = SideOf(my, d); if (Waits(boss, false) || Other is { } o && Waits(o.CharacterTransform.position, true) || Me is { } m && Waits(m.CharacterTransform.position, true)) { d.ClosingSince = d.HoldSince = 0f; continue; }
                bool Waits(Vector3 p, bool only) => LevelWith(p, d) && (Mathf.Abs(p.x - d.At.x) < DoorSpace || SideOf(p, d) != side && (!only || Mathf.Abs(p.x - d.At.x) < OthersNear));
                if (Enemies().Any(e => e.Item1.CharacterTransform.position is var p && LevelWith(p, d) && Mathf.Abs(p.x - d.At.x) < 1.2f)) continue; // somebody stands in it
                // Seen in play (30 December): both were in, a calm one came towards them, and the follower shut the door behind them. After that there was no way out of its sight any more.
                if (!hides && Enemies().Any(e => e.Item1.CharacterTransform.position is var p && LevelWith(p, d) && SideOf(p, d) == side && Mathf.Abs(p.z) < .8f && Mathf.Abs(p.x - d.At.x) < 16f && !AlertName(e.Item2).Contains("Dormant") && ShutBetween(my, p) == null)) { d.ClosingSince = d.HoldSince = 0f; continue; }
                var state = d.It.m_activeState; var use = state?.m_modeBehaviourSets?.ToArray().FirstOrDefault(s => s?.m_responses != null && s.m_responses.ToArray().Any(r => r?.TryCast<ChangeStateResponse>() != null)); if (use == null) continue;
                if (d.ClosingSince == 0f) d.ClosingSince = now; if (now - d.ClosingSince > 5f) { d.LeaveAlone = now + 30f; continue; }
                why = "closes the door"; float off = Mathf.Abs(my.x - (d.At.x + side * DoorSpace));
                if (Mathf.Abs(my.x - d.At.x) < .6f || off > .55f) { d.HoldSince = 0f; WalkTo(null, new Vector3(d.At.x + side * DoorSpace, my.y, my.z), .3f, .5f, !sneaking && off > RunFrom, sneaking); return true; }
                StopWalking(); Keys[Sneak] = (byte)(sneaking ? 1 : 0); if (d.HoldSince == 0f) d.HoldSince = now;
                var done = Press(d.It, now); if (done == Pressed.Holding) return true;
                FriendMod.Log.Msg($"{(done == Pressed.No ? "The use button does nothing at the door" : "Closes the door")} at {At(d.At)}{(done == Pressed.No ? ": " + StateName() : "")}."); d.LeaveAlone = now + 3f; return true;
            }
            return false;
        }

    }
}
