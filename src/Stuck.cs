using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDRS.AI.Public;
using Il2CppDRS.Game.AI.Pathfinding;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Database.Pathfinding;
using Il2CppDRS.Pathfinding.Web;
using Il2CppDRS.Database.Character.Wrappers;
using UnityEngine;

namespace ITDFriend
{
    /// Stairs, ladders, ledges, windows and doors are "special places" for the game's path system: it presses the keys there itself and only gives back control when it is over.
    /// Seen in play (28 December): it never got over, the follower stood at the foot of the stairs until a finishing move broke it off. So whoever stands still in such a place is taken out of it.
    static unsafe partial class Friend
    {
        const float HangsAfter = 3f;
        static Vector3 hangsAt; static float hangsSince; static int hangsTries;

        static string PlaceText(IPathfindingTraversalHandler t)
        {
            var h = t.TryCast<PathfindingTraversalHandler>(); var v = t.SpecialTraversalVolume?.TryCast<Component>();
            return $"{(v == null ? "no place" : v.name + " " + ITDShared.Tools.Kind(v) + " " + At(v.transform.position))}, path {t.CurrentState}{(h == null ? "" : $" waits={h.m_awaitSpecialTraversalVolumeUse} stopping={h.m_isStoppingTraversal} tree={(h.m_activeBtRunner == null ? "none" : "runs")}")}, {StateName()} keys={Held()} axis={*(float*)Keys:0.0} at {At(root.CharacterTransform.position)}";
        }

        static float climbUntil, climbAt, climbTo; static int climbKey;
        static float stepX, stepUntil, walkTried = -9f, laneX, laneUntil, laneSide = 1f; const float laneFor = 3.8f; static Vector3[] lanes = Array.Empty<Vector3>();

        /// Every decision. Wants to go somewhere and does not move for some seconds: out of it, and find the way again from here. True: this decides.
        /// Measured on Fire Station No.8: stairs are 1.5 to 2 m further back than the floor. Whoever is back there and has run a little past the first step finds no key to press: the walker looks at the place in front, is already level with it and stands still for good.
        static bool WatchPlace(Vector3 here, float now, string state)
        {
            if (now < laneUntil && !fighting && hers == null)
            {
                if (Mathf.Abs(here.z) < .3f) { laneUntil = 0f; Keys[Front] = 0; hangsTries = 0; } // back in front, the usual way works again
                else if (state.Contains("StairsExit")) { StopWalking(); Keys[Front] = 0; why = "gets off the stairs"; return true; }
                else
                {
                    // the spot where the way out is taken is a hand wide and not where the net has its point: to the point, then a step to each side of it, the key again and again
                    float past = laneFor - (laneUntil - now), off = laneX + (past < 1.4f ? 0f : past < 2.6f ? laneSide * .5f : laneSide * -.4f) - here.x; StopWalking(); Keys[Sneak] = (byte)(now - sneakSeen < 1f ? 1 : 0);
                    if (Mathf.Abs(off) > .08f) holdAxis = Mathf.Sign(off) * (Mathf.Abs(off) < 1f ? .4f : .8f); Keys[Back] = 0; Keys[Front] = (byte)(Mathf.Abs(laneX - here.x) < 1f && Keys[Front] == 0 ? 1 : 0); why = "gets off the stairs"; return true;
                }
            }
            else if (laneUntil > 0f) { laneUntil = 0f; Keys[Front] = 0; }
            if (now < climbUntil)
            {
                bool over = state.Contains("Vault");
                if (over || fighting || hers != null || !state.Contains("Grounded")) { climbUntil = 0f; if (over) { hangsTries = 0; FriendMod.Log.Msg($"Climbs over after {now - climbAt:0.0} s."); } }
                else { StopWalking(); Keys[Sprint] = Keys[Front] = Keys[Back] = 0; holdAxis = climbTo; if ((now - climbAt) % .4f < .2f) { if (climbKey == JumpKey) holdJump = true; else holdUp = true; } why = "climbs over"; return true; }
            }
            if (now < stepUntil)
            {
                if (fighting || hers != null || !state.Contains("Grounded") || Mathf.Abs(stepX - here.x) < .12f) stepUntil = 0f;
                else { StopWalking(); holdAxis = Mathf.Sign(stepX - here.x) * .4f; Keys[Sprint] = 0; why = "steps to the ladder"; return true; }
            }
            var t = ai?.m_pathfindingSystem?.TraversalHandler; var h = t?.TryCast<PathfindingTraversalHandler>();
            if (h == null || fighting || hers != null || LeapNow || !walking || now - walkTried > .5f || state.Contains("Interacting")) { hangsSince = 0f; return false; }
            if (hangsSince == 0f || (here - hangsAt).sqrMagnitude > .01f) { if ((here - hangsAt).sqrMagnitude > 1f) hangsTries = 0; hangsAt = here; hangsSince = now; return false; }
            // Seen in the game's own steps: at a window or a table its walker turns, presses the key a single time and then waits for the climb. That press gets lost at times, and it waited for good. So: towards it and press again, like a player.
            if (now - hangsSince > .6f && now > climbUntil + 1.5f && h.m_awaitSpecialTraversalVolumeUse && t.CurrentState == PathfindingTraversalState.SpecialTraversal && state.Contains("Grounded")
                && t.SpecialTraversalVolume?.TryCast<Component>() is { } w && ITDShared.Tools.Kind(w).StartsWith("VaultSpecial") && Mathf.Abs(w.transform.position.x - here.x) is > .1f and < 1.6f)
            {
                climbTo = Mathf.Sign(w.transform.position.x - here.x); climbKey = KeyOver(here); climbAt = now; climbUntil = now + 2f; FriendMod.Log.Msg($"Waits {Mathf.Abs(w.transform.position.x - here.x):0.0} m beside a window or a table: climbs over by itself."); return true;
            }
            // Measured on two maps: at the top of a ladder it sometimes stops a step beside it, too far to reach it, and stays for 12 seconds. So: that step.
            if (hangsTries < 2 && now - hangsSince > .7f && now > stepUntil + 2f && state.Contains("Grounded") && Mathf.Abs(here.z) < .3f && ladders != null)
                foreach (var l in ladders)
                {
                    if (l == null || !Climbable(l) || l.m_upConnection is not { m_fromNode: { } a, m_toNode: { } b }) continue; var up = a.m_position.y > b.m_position.y ? a.m_position : b.m_position;
                    if (Mathf.Abs(up.y - here.y) > .6f || Mathf.Abs(up.x - here.x) is > 1.8f or < .12f) continue;
                    stepX = up.x; stepUntil = now + 1.5f; hangsTries++; h.m_awaitSpecialTraversalVolumeUse = false; FriendMod.Log.Msg($"Stands {Mathf.Abs(up.x - here.x):0.0} m beside the ladder: one step to it."); return true;
                }
            if (now - hangsSince < (hangsTries == 0 && Mathf.Abs(here.z) > .5f ? 1f : HangsAfter)) return false;
            if (Peeks() && doorsHere.Where(d => d.It.m_model != null && !d.Look.IsDoorOpen && LevelWith(here, d) && Mathf.Abs(d.At.x - here.x) < 1.3f).OrderBy(d => Mathf.Abs(d.At.x - here.x)).FirstOrDefault() is { } held && Pushes(held, here, now)) return true; // still leans on the door it wants to go through
            FriendMod.Log.Msg($"Stuck, goes on by itself ({++hangsTries}): {PlaceText(t)}"); hangsSince = now;
            FreeWalker(t, h, hangsTries);
            if (Mathf.Abs(here.z) > .5f && hangsTries < 4)
            {
                var near = new List<float>(); foreach (var l in lanes) if (Mathf.Abs(l.y - here.y) < 1f && Mathf.Abs(l.x - here.x) < 4f) near.Add(l.x);
                near.Sort((a, b) => Mathf.Abs(a - here.x).CompareTo(Mathf.Abs(b - here.x))); if (near.Count > 0) { laneX = near[Mathf.Min(hangsTries - 1, near.Count - 1)]; laneUntil = now + laneFor; laneSide = here.x < laneX ? -1f : 1f; hangsSince = now + laneFor; }
            }
            return false;
        }
        static float backFor = -1f;
        static void FreeWalker(IPathfindingTraversalHandler t, PathfindingTraversalHandler h, int step)
        {
            Keys[Front] = Keys[Back] = Keys[Sprint] = Keys[JumpKey] = Keys[ClimbUp] = 0; StopWalking();
            if (step >= 1) { h.m_awaitSpecialTraversalVolumeUse = false; h.StopSpecialTraversal(); }
            if (step >= 2 || t.CurrentState == PathfindingTraversalState.SpecialTraversal) h.OnTraversalFinish();
            var you = Boss; if (step < 4 || you == null) return;
            // nothing helped: next to you, as after a fall out of the map
            string yours = Moves(you); if (!yours.Contains("Grounded") || Moves(root).Contains("Climbing")) return;
            hangsTries = 0; root.Motor.BaseVelocity = Vector3.zero; root.Motor.SetPosition(you.CharacterTransform.position + new Vector3(0f, .05f, 0f), true); FriendMod.Log.Msg("Could not get out of it, now next to you.");
            // The same order a second time: there is no way to that one. Say so, instead of trying for ever.
            if (order is Order.Attack or Order.Sneak) { if (backFor == orderAt) { FriendMod.Log.Msg("No way to it: gives the order back."); Speak(Talk.NoWay, 3f); Give(Order.Follow); target = null; } else backFor = orderAt; }
        }


        // ---------- standing up while you sneak ----------

        const float StandNear = 14f, StandDeep = 4f; // further away than this nobody hears a step or sees that far
        static float stayedLow;

        /// Seen in play (28 December): the follower could not go on for a second while sneaking, stood up to climb over whatever it was, and everybody heard it.
        /// So with somebody around who has not noticed us yet it stays down and waits.
        static bool MayStand(Vector3 here)
        {
            foreach (var (r, p) in Resting(here, null, StandNear))
            {
                if (MindOf(r) is { } mind && !Notices(r, mind, p, here, false)) continue; // it neither hears steps from here nor looks this way
                if (ShutBetween(here, p) != null && Mathf.Abs(p.x - here.x) > 3f) continue; // behind a shut door it may climb over things: it waited in front of a sofa for good
                if (Time.time - stayedLow > 10f) { stayedLow = Time.time; FriendMod.Log.Msg($"Can't go on at {At(here)}, stays down: somebody is {Mathf.Abs(p.x - here.x):0} m away."); }
                return false;
            }
            return true;
        }

        const float RunHeard = 14f; static float hushAt; static bool hushWas; static IntPtr hushFor;

        /// Those who have noticed nobody yet or sleep, near enough to hear steps. Also the ones that lie outside, behind the playable part of the map: they wake up and come in.
        static IEnumerable<(CharacterRoot, Vector3)> Resting(Vector3 here, CharacterRoot but, float reach)
        {
            foreach (var (r, e) in Enemies(true))
            {
                if (but != null && r.Pointer == but.Pointer || Awake(e)) continue;
                var p = r.CharacterTransform.position; float across = p.x - here.x, deep = p.z - here.z; if (across * across + deep * deep <= reach * reach && Mathf.Abs(p.y - here.y) <= StandDeep) yield return (r, p);
            }
        }

        /// Somebody other than that one would hear it run: stay down, no last steps at a run.
        static bool Hush(CharacterRoot but = null)
        {
            var who = but?.Pointer ?? IntPtr.Zero; if (Time.time < hushAt && hushFor == who) return hushWas; hushAt = Time.time + .15f; hushFor = who; var here = root.CharacterTransform.position;
            return hushWas = Resting(here, but, RunHeard).Any(x => MindOf(x.Item1) is not { } mind || Notices(x.Item1, mind, x.Item2, here, true));
        }

        // ---------- ways that end in a bad fall ----------

        const float DropLooked = 2f, HangsLower = 1.19f; // links that go down less are nothing to think about; whoever hangs out of a window has the feet that far below the floor (measured)
        static bool dropToo;
        static PathfindingConnection[] deepLinks = Array.Empty<PathfindingConnection>(); static APathfindingTraversalFlags[] deepWas; static TraversalFlagsAsset nobody;

        /// The game's net leads out of a window and lets go, 6 m and more on some maps, whoever does it lies on the ground after it. What a fall costs is what the game's own table says. The follower finds its way as if the links that hurt were not there; everybody else keeps them.
        /// Seen in play (30 December): you dropped from a window like that yourself and there was no other way after you. Then it does the same, if it can take it.
        static void FindDeep()
        {
            var l = new List<PathfindingConnection>(); var back = new List<Vector3>();
            foreach (var x in All<PathfindingWebInstance>())
                if (x.gameObject.scene.IsValid() && x.m_webAsset is { } w)
                    foreach (var c in w.m_connections) if (c?.m_traversableBy?.TryCast<TraversalFlagsAsset>() is { } g && (int)g.m_flags == 64 && c.m_fromNode != null && Mathf.Abs(c.m_fromNode.m_position.z) > .5f) back.Add(c.m_fromNode.m_position);
            foreach (var x in All<PathfindingWebInstance>())
                if (x.gameObject.scene.IsValid() && x.m_webAsset is { } w)
                    foreach (var c in w.m_connections) if (c != null && c.m_fromNode != null && c.m_toNode != null && c.m_hasSpecialTraversalVolumes && c.m_fromNode.m_position.y - c.m_toNode.m_position.y > DropLooked
                        && c.m_traversableBy?.TryCast<TraversalFlagsAsset>() is { } f && (int)f.m_flags != -1 && ((int)f.m_flags & 28) != 0) l.Add(c);
            lanes = back.ToArray(); laneUntil = 0f; deepLinks = l.ToArray(); deepWas = new APathfindingTraversalFlags[l.Count];
            if (nobody == null) { nobody = ScriptableObject.CreateInstance<TraversalFlagsAsset>(); nobody.m_flags = 0; nobody.hideFlags = HideFlags.HideAndDontSave; }
        }
        static void CloseDeep(bool on)
        {
            for (int i = 0; i < deepLinks.Length; i++)
            {
                var c = deepLinks[i]; if (c == null) continue;
                if (on && MayFall(c.m_fromNode.m_position.y - c.m_toNode.m_position.y - HangsLower, dropToo)) { deepWas[i] = null; continue; }
                if (on) { deepWas[i] = c.m_traversableFlagsRuntime; c.m_traversableFlagsRuntime = nobody; } else if (deepWas[i] != null) c.m_traversableFlagsRuntime = deepWas[i];
            }
        }

        /// Health that a fall of so many metres costs, by the table the game uses for its own people.
        static float FallCosts(float metres)
        {
            if (metres <= 0f) return 0f; var set = root?.m_baseAttributes?.TryCast<HumanAttributes>()?.m_landingData?.m_landingDamageAsset?.m_quantz;
            return set == null ? metres > 4f ? 999f : 0f : set.GetQuantzForValue(metres)?.m_damage?.MeanDamage ?? 0f;
        }
        /// A fall that costs nothing always. One that hurts only after you, and only when a third of its health is left after it.
        static bool MayFall(float metres, bool afterYou)
        {
            float costs = FallCosts(metres); if (costs <= 0f) return true; if (!afterYou || status == null) return false; var life = status.m_model.m_health; return life.Value - costs >= life.MaxValue / 3f;
        }

        // ---------- hanging on an edge ----------

        const float HangMost = 8f, FallSeen = 40f;
        static float edgeSince; static bool edgeUp, edgeDown;
        static bool HangsOn(string state) => state.Contains("LedgeHang") || state.Contains("LedgeClimbing") || state.Contains("WindowHang");

        /// Seen in play (28 December): you let yourself down over an edge and climb up again, the follower did the first and not the second, hung there until the breath was gone and fell.
        /// So while you hang, the follower above waits. And whoever hangs pulls up when you are up there, when it is too deep to let go, or after some seconds. True: this decides.
        /// Seen in play (30 December): at a low ledge the feet hang just over the ground, so whoever had dropped already and stood below counted as "up there", and the follower climbed up again.
        static bool WatchEdge(Vector3 my, Vector3 you, CharacterRoot me, string state, float now)
        {
            if (HangsOn(state))
            {
                if (edgeSince == 0f) { edgeSince = now; edgeUp = edgeDown = false; }
                bool window = state.Contains("WindowHang"); if (now - edgeSince < .8f || window && !edgeUp && !state.Contains("WindowHangIdle") && now - edgeSince < 5f) return false; // on the way out of a window the body is still over the room, not over the place where it would come down
                if (!edgeUp)
                {
                    float fall = 999f; foreach (float side in new[] { 0f, -.6f, .6f }) if (Physics.Raycast(new Vector3(my.x + side, my.y + .1f, 0f), Vector3.down, out var ground, FallSeen, SeesThroughNot, QueryTriggerInteraction.Ignore) && (side == 0f || window && side * Facing(root) < 0f)) fall = Mathf.Min(fall, ground.distance - .1f); bool deep = !MayFall(fall, order == Order.Follow && you.y < my.y - 1f), above = you.y > my.y + .7f && you.y < my.y + 4f && Mathf.Abs(you.x - my.x) < 4f && !HangsOn(Moves(me));
                    if (!above && !deep && now - edgeSince < HangMost)
                    {
                        if (!window || order != Order.Follow || you.y > my.y + .7f || ai.m_pathfindingSystem.TraversalHandler.CurrentState == PathfindingTraversalState.SpecialTraversal && now - edgeSince < 2f) return false;
                        if (!edgeDown) FriendMod.Log.Msg($"Hangs at {At(my)}, lets go after you: {fall:0.0} m, costs {FallCosts(fall):0} health."); edgeDown = true; StopWalking(); Keys[Front] = Keys[Back] = Keys[JumpKey] = Keys[ClimbUp] = 0; holdJump = (now - edgeSince) % .4f < .2f; why = "lets go"; return true;
                    }
                    edgeUp = true; FriendMod.Log.Msg($"Hangs at {At(my)}, pulls up: {(above ? "you are up there" : deep ? $"{fall:0.0} m deep, costs {FallCosts(fall):0} health" : "long enough")}.");
                }
                StopWalking(); Keys[Front] = Keys[Back] = Keys[Sneak] = Keys[JumpKey] = 0; holdUp = true; why = "pulls up"; return true;
            }
            edgeSince = 0f; edgeUp = false;
            if (order != Order.Follow || fighting || !HangsOn(Moves(me)) || my.y < you.y - .3f || Mathf.Abs(my.x - you.x) > 3.5f || my.y - you.y > 3f || LeapNow) return false;
            if (ai.m_pathfindingSystem.TraversalHandler.CurrentState == PathfindingTraversalState.SpecialTraversal) return false;
            StopWalking(); why = "waits at the edge"; return true;
        }
    }
}
