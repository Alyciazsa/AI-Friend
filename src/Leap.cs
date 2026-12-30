using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Pathfinding;
using Il2CppDRS.Pathfinding.Algorithm;
using Il2CppDRS.Game.AI.Pathfinding;
using Il2CppDRS.Game.Environment.Traversal;
using UnityEngine;

namespace ITDFriend
{
    /// Jumping over a gap after you. The game's own paths know only some of the gaps, and while you are in the air no path leads to you:
    /// the follower turned round at the edge and climbed down instead. So every long jump of yours is remembered, and they do the same one.
    /// From standing at the edge as you do it, or with a run-up when you had one: then the jump goes further.
    static unsafe partial class Friend
    {
        sealed class Leap { public Vector3 From; public int Way; public float At, TriedSince, BackSince; public bool Landed, Flying, Ran, Quiet; public float Room = -1f, SeenAt; public Vector3 To; public int Again; }
        static readonly List<Leap> leaps = new(), told = new(); // yours, and the one on the way to a place you sent them to
        static float crouchBy, bossX, holdAxis, runsSince; static bool bossJumps, holdUp, holdJump, holdStill, upHeld, jumpHeld; static IntPtr leapBoss;
        const int ClimbUp = 0xB, JumpKey = 0xD;
        const float LeapForgotten = 25f, RunUp = 2.4f, DeepestLeap = 4.6f;

        static bool Flies(string moves) => moves.Contains("Jump") || moves.Contains("Airborne") || moves.Contains("Landing");
        static void ForgetLeaps() { leaps.Clear(); told.Clear(); bossJumps = false; holdAxis = 0f; holdUp = holdJump = false; }

        /// Every frame: where do you jump, and where do you land?
        static void WatchLeaps()
        {
            var boss = Boss; if (boss == null) { ForgetLeaps(); return; }
            var p = boss.CharacterTransform.position; if (leapBoss != boss.Pointer) { ForgetLeaps(); leapBoss = boss.Pointer; bossX = p.x; return; }
            var m = Moves(boss); float step = p.x - bossX; bossX = p.x;
            if (!m.Contains("Speeding")) runsSince = 0f; else if (runsSince == 0f) runsSince = Time.time;
            if (m.Contains("JumpLaunch"))
            {
                ReadWays(); if (!bossJumps && Mathf.Abs(step) > .001f && Mathf.Abs(step) < 1.5f) { bossJumps = true; if (leaps.Count > 3) leaps.RemoveAt(0); leaps.Add(new Leap { From = p, Way = step > 0f ? 1 : -1, At = Time.time, Ran = Time.time - runsSince > .9f }); }
                return;
            }
            if (!bossJumps || m.Contains("Jump") || m.Contains("Airborne")) return;
            bossJumps = false; if (leaps.Count == 0) return; var l = leaps[^1]; l.Landed = true; l.To = p;
            if (l.From.y - p.y > DeepestLeap || (p.x - l.From.x) * l.Way < .5f) leaps.Remove(l); else LearnGap(l); /* you fell: nobody has to do that after you */
        }

        // ---------- sent to a place across a gap ----------

        static bool leapWalks, stepsBack; static float stepSince; static int toldTries; static float planAt; static Gap toldGap;
        static void LeapWalk(Vector3 to, float near, float again, bool run, bool sneak = false) { leapWalks = true; try { WalkTo(null, to, near, again, run, sneak); } finally { leapWalks = false; } }
        static bool LeapNow => leaps.Count > 0 && leaps[0].Flying || told.Count > 0 && told[0].Flying;

        /// Only a jump leads there: an attack across it is heard, and the zombie stands ready on the other side.
        static bool AcrossGap(Vector3 my, Vector3 to) { Way(my, to, true, out var g); return g != null; }

        static float edgeTold;
        /// In a fight or on the way somewhere, with the edge of a gap right in front and no jump begun: stay up here. (After you they may drop down, you did it too.)
        static bool AtBrink(float axis)
        {
            if (axis == 0f || !fighting && order == Order.Follow || leaps.Count > 0 || told.Count > 0 || points == null || ai.m_pathfindingSystem.TraversalHandler.CurrentState == PathfindingTraversalState.SpecialTraversal) return false;
            var my = root.CharacterTransform.position; int way = axis > 0f ? 1 : -1; if (!Moves(root).Contains("Grounded") || FloorTo(my, way, .6f) > .25f) return false;
            if (!gaps.Any(g => g.Way == way && Mathf.Abs(g.From.x - my.x) < 1f && Mathf.Abs(g.From.y - my.y) < .8f)) return false; // only a gap they could jump, no ledge they climb down
            if (Time.time > edgeTold) FriendMod.Log.Msg($"Stays up at the edge at {At(my)}."); edgeTold = Time.time + 3f; return true;
        }

        /// Is there a jump on the best way to that place? Then they go for the jump first, and look again from the other side.
        static bool PlanLeap(Vector3 my, Vector3 goal, bool found, bool you)
        {
            if (toldTries > 7 || told.Count > 0 || Time.time < planAt || Mathf.Abs(goal.x - my.x) < 1.2f && Mathf.Abs(goal.y - my.y) < 1.2f) return false; planAt = Time.time + .5f;
            float with = Way(my, goal, true, out var g); if (g == null) return false; if (!Solid(g.To)) { g.BadUntil = Time.time + 20f; return false; }
            if (you && Keys[Sneak] != 0 && !g.InNet) return false; // crouched after you: only where the game's own way crosses a gap, they would walk into it
            if (you && found && !g.InNet && Way(my, goal, false, out _) < with * 1.5f + 4f) return false; // after you they only jump by themselves when it saves a long way round
            toldTries++; toldGap = g; told.Add(new Leap { From = g.Place == null ? g.From : g.From + new Vector3(Later * g.Way, 0f, 0f), Way = g.Way, At = Time.time, Landed = true, To = g.To }); FriendMod.Log.Msg($"The way to {At(goal)} goes over the gap at {At(g.From)}."); return true;
        }

        /// Fell through a hole in the map: there is no way back from there, so they are put next to you.
        static bool FellOut(Vector3 my, Vector3 you, CharacterRoot me)
        {
            if (points == null || my.y > lowest - 8f || you.y < lowest - 2f || Flies(Moves(me))) return false; leaps.Clear(); told.Clear(); StopWalking(); root.Motor.BaseVelocity = Vector3.zero; root.Motor.SetPosition(you + new Vector3(0f, .05f, 0f), true); FriendMod.Log.Msg("Fell out of the map, back next to you."); return true;
        }

        /// The jumps that are still between you and the follower. True: this decides what they do now.
        static bool LeapAfter(List<Leap> leaps, Vector3 my, Vector3 you, string state, float now)
        {
            while (leaps.Count > 0)
            {
                var l = leaps[0]; float before = (l.From.x - my.x) * l.Way; bool level = Mathf.Abs(my.y - l.From.y) < .8f;
                if (l.Flying)
                {
                    bool hangs = state.Contains("LedgeClimbing") || state.Contains("LedgeHang");
                    if (!hangs && !Flies(state) && level && before > -.6f && Mathf.Abs(l.To.x - l.From.x) > 1.5f && l.Again < 2) // stopped at the edge, once more
                    { l.Again++; l.Flying = false; l.TriedSince = 0f; l.BackSince = 0f; FriendMod.Log.Msg($"Stopped before the gap at {At(l.From)}, tries again."); continue; }
                    if (!hangs && !Flies(state) || now - l.TriedSince > 9f) { FriendMod.Log.Msg($"Jumped {(leaps == told ? "there" : "after you")} from {At(l.From)} to {At(my)}."); if (leaps == told && toldGap != null && Apart(my, l.To) > 3f && Mathf.Abs(my.y - l.To.y) > 1f && ++toldGap.Missed > 1) toldGap.BadUntil = now + 60f; /* missed it twice */ if (l.Quiet) crouchBy = now + 1.5f; leaps.RemoveAt(0); noWaySince = 0f; walking = false; continue; }
                    why = leaps == told ? "jumps there" : "jumps after you"; Keys[Sneak] = 0; if (hangs) { Keys[Sprint] = 0; holdUp = true; } else if (l.Quiet && state.Contains("Landing")) { Keys[Sprint] = 0; holdAxis = *(float*)Keys = 0f; holdStill = true; why = "lands quietly"; } /* let go, or it stands up running and is heard */ else { Keys[Sprint] = 1; holdAxis = l.Way; }
                    return true;
                }
                if (l.TriedSince == 0f && (now - l.At > LeapForgotten || level && before < -.6f && !Flies(state) || l.Landed && leaps.Count == 1 && ((you.x - l.From.x) * l.Way < 0f || before < 0f && Apart(my, l.To) < 2f))) { leaps.RemoveAt(0); continue; } // over it already, or you came back
                bool special = ai.m_pathfindingSystem.TraversalHandler.CurrentState == PathfindingTraversalState.SpecialTraversal;
                if (l.TriedSince > 0f)
                {
                    if (state.Contains("Jump") || state.Contains("Airborne")) { l.Flying = true; l.TriedSince = now; continue; }
                    if (now - l.TriedSince > 2.5f) { FriendMod.Log.Msg($"No jump from {At(l.From)}, goes round."); if (leaps == told && toldGap != null) toldGap.BadUntil = now + 60f; leaps.Clear(); return false; }
                    why = "runs up to the gap"; Keys[Sneak] = 0; Keys[Sprint] = 1; holdAxis = l.Way; holdJump = before < .9f; return true; // the computer's people need the jump key at the edge, you do not
                }
                bool softly = order == Order.Sneak || order != Order.Attack && Time.time - sneakSeen < 1f;
                if (!stepsBack) stepSince = now; // too close to the edge or already out on it, right after a landing for instance: a jump from there falls short
                if (l.Landed && level && !special && now - stepSince < 2f && before < (stepsBack ? .5f : .36f) && before > -.6f && !state.Contains("Landing") && !(state.Contains("Speeding") && *(float*)Keys * l.Way > 0f))
                { StopWalking(); Keys[Sneak] = (byte)(softly ? 1 : 0); holdAxis = -l.Way; stepsBack = true; l.At = now; why = "steps back from the edge"; return true; }
                stepsBack = false;
                if (l.Landed && level && !special && softly) // quietly, as you do it: crouched up to the edge, wait until nobody looks this way, then the direction and the run key from there
                {
                    if (before > .7f || !state.Contains("Sneaking")) { why = "sneaks to the edge"; Keys[Sneak] = 1; if (before > .7f) LeapWalk(new Vector3(l.From.x - l.Way * .52f, l.From.y, 0f), .1f, .2f, false, true); else StopWalking(); l.At = now; if (noWaySince > 0f && now - noWaySince > 1.5f) { if (leaps == told && toldGap != null) toldGap.BadUntil = now + 60f; leaps.Clear(); return false; } return true; }
                    StopWalking(); Keys[Sneak] = 1; l.At = now;
                    if (Enemies().Any(z => Mathf.Abs(z.Item1.CharacterTransform.position.y - my.y) < 1.5f && (LooksAt(z.Item1, my.x) || LooksAt(z.Item1, l.To.x)))) { why = "waits at the edge"; return true; }
                    FriendMod.Log.Msg($"Jumps quietly from the edge at {At(my)}."); l.TriedSince = now; l.Quiet = true; continue;
                }
                bool runs = state.Contains("Speeding") && Mathf.Sign(*(float*)Keys) == l.Way && *(float*)Keys != 0f;
                if (l.Room < 0f && l.Landed) { l.SeenAt = now; for (l.Room = 0f; l.Room < RunUp && FloorAt(l.From.x - l.Way * (l.Room + .5f), l.From.y, .4f, out var h) && Mathf.Abs(h - l.From.y) < .4f; l.Room += .2f) { } if (l.Room < 1.6f) l.Ran = false; } // a step or a wall behind the edge: no room for a run-up
                if (l.Landed && now - l.SeenAt > 7f) l.Ran = false; float room = l.Room < 0f ? RunUp : Mathf.Clamp(l.Room, .6f, RunUp);
                bool safe = l.Landed; // first see that you arrive
                if (level && before < 3.2f && Boss is { } b && Moves(b) is { } does && (does.Contains("LedgePullup") || does.Contains("LedgeHang") || does.Contains("LedgeClimb"))) { StopWalking(); why = "waits until the ledge is free"; return true; } // only one can hold on to it: they would fall past you
                if (safe && level && !special && before < 3.2f && (!l.Ran || before > room || runs && before > .3f || l.BackSince > 0f && now - l.BackSince > 2.5f))
                {
                    StopWalking(); l.TriedSince = now; continue;
                }
                if (level && l.Ran && before < room) { if (l.BackSince == 0f) l.BackSince = now; why = "takes a run-up"; LeapWalk(new Vector3(l.From.x - l.Way * (room + .5f), l.From.y, 0f), .15f, .3f, false); return true; }
                why = "runs to the gap"; LeapWalk(new Vector3(l.From.x - l.Way * room, l.From.y, 0f), .1f, .2f, true);
                if (noWaySince > 0f && now - noWaySince > 1.5f) { if (leaps == told && toldGap != null) toldGap.BadUntil = now + 60f; leaps.Clear(); return false; }
                return true;
            }
            return false;
        }

    }
}
