using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Systems.LedgeSystem;
using Il2CppDRS.Database.Character.CharacterAttributeData.Jumping;
using Il2CppDRS.Database.Character.Wrappers;
using Il2CppDRS.Game.Environment.Traversal;
using Il2CppDRS.Pathfinding;
using Il2CppDRS.Game.Pathfinding.SpecialTraversal;
using Il2CppDRS.Database.Pathfinding;
using Il2CppDRS.Static;
using Il2CppDRS.Pathfinding.Web;
using UnityEngine;

namespace ITDFriend
{
    /// The ways through a map as you can go them: the game's own net (floor, stairs, ladders, ledges, windows, doors) and every gap you can jump over.
    /// The net of the game leaves out most of the gaps. Where you land when you jump is worked out from the flight, and corrected when the follower sees you do it.
    static unsafe partial class Friend
    {
        sealed class Gap { public Vector3 From, To; public int Way; public JumpVolume Place; public float BadUntil; public bool InNet; public int Missed; }
        static List<Gap> gaps = new(); static Vector3[] points; static List<(int, float)>[] links; static (int, int)[] flat; static float gapsAt, lowest; static string netJumps = "";
        const float JumpCosts = 1.5f;

        static PathfindingWebInstance[] websKept; static JumpVolume[] jumpsKept; static VaultVolume[] vaultsKept;
        static VaultVolume[] Vaults() { if (vaultsKept == null || vaultsKept.Any(v => v == null)) vaultsKept = All<VaultVolume>(); return vaultsKept; }
        static void ForgetWays() { gaps = new(); points = null; ladders = null; websKept = null; jumpsKept = null; vaultsKept = null; }

        static LadderSpecialPathfindingTraversalVolume[] ladders; static float laddersNext;
        /// Some ladders are pulled down first. Until then their ends are switched off in the game's net, and pulling this kind down does not switch them on again.
        /// You climb it, and everybody else walks round to the next way up. So: a ladder that is there to climb has its ends on.
        static void OpenLadders(float now)
        {
            if (now < laddersNext) return; laddersNext = now + 1f; ladders ??= All<LadderSpecialPathfindingTraversalVolume>().Where(x => x != null && x.gameObject.scene.IsValid()).ToArray();
            foreach (var l in ladders)
            {
                if (l == null || !Climbable(l)) continue; int n = 0; foreach (var e in Ends_(l)) if (e.m_disabledRuntime) { e.m_disabledRuntime = false; n++; }
                if (n > 0) { points = null; FriendMod.Log.Msg($"The ladder at {At(l.transform.position)} is down: {n} ends of it can be used now."); }
            }
        }
        static bool Climbable(LadderSpecialPathfindingTraversalVolume l) => l.isActiveAndEnabled && l.m_volume is { } v && v.isActiveAndEnabled;
        static IEnumerable<PathfindingNode> Ends_(LadderSpecialPathfindingTraversalVolume l)
        {
            foreach (var c in new[] { l.m_upConnection, l.m_topEntryConnection, l.m_topExitConnection, l.m_bottomEntryConnection, l.m_bottomExitConnection }) { if (c?.m_fromNode is { } a) yield return a; if (c?.m_toNode is { } b) yield return b; }
        }
        /// Is there really something to stand on? Some floors of the net are not there yet, or not any more.
        static bool Solid(Vector3 p) => Physics.Raycast(new Vector3(p.x, p.y + .9f, 0f), Vector3.down, out var hit, 1.7f, ~0, QueryTriggerInteraction.Ignore) && hit.collider != null;

        // ---------- the body jumps like yours ----------

        static IntPtr jumpsOf;
        static string JumpText(CharacterRoot r)
        {
            var a = r?.m_baseAttributes?.TryCast<HumanAttributes>(); if (a == null) return "no human"; var o = new StringBuilder(a.name + ":");
            if (a.m_jumpingData is { } j) foreach (var v in new[] { 0f, 2f, 5.2f }) { var x = new IJumpingDataProvider(j.Pointer).GetJumpSettingsBySpeed(v); o.Append($" at {v}: up {x?.m_heightImpulse} forward {x?.m_forwardImpulse} launch {x?.m_launchDuration} s {x?.m_launchMotionDistance} m;"); }
            if (a.m_ledgeGrabData is { } g) o.Append($" key={a.m_jumpingData?.m_requireJumpInputDown} hang {g.m_ledgeHangDistance.x}/{g.m_ledgeHangDistance.y} pull {g.m_ledgePullupDistance.x}/{g.m_ledgePullupDistance.y}"); o.Append($" landing {a.m_landingData?.name} {a.m_landingData?.m_landingDamageAsset?.name}"); return o.ToString();
        }
        /// The game's strangers jump shorter and miss the ledge a survivor reaches. A copy of their settings, with the jump of a survivor.
        static void JumpLikeYou()
        {
            if (jumpsOf == root.Pointer) return; var you = Me ?? cPuppet?.Invoke(); var from = you?.m_baseAttributes?.TryCast<HumanAttributes>(); var old = root.m_baseAttributes?.TryCast<HumanAttributes>(); if (from == null || old == null) return;
            jumpsOf = root.Pointer; if (from.Pointer == old.Pointer) return;
            var mine = UnityEngine.Object.Instantiate(old).Cast<HumanAttributes>(); mine.name = old.name; mine.hideFlags = HideFlags.HideAndDontSave; mine.m_jumpingData = from.m_jumpingData; mine.m_ledgeGrabData = from.m_ledgeGrabData; mine.m_landingData = from.m_landingData; root.m_baseAttributes = mine;
            T Of<T>(CharacterRoot r) where T : Il2CppSystem.Object { var all = r.m_systemsList; for (int i = 0; all != null && i < all.Count; i++) if (all[i]?.TryCast<T>() is { } x) return x; return null; }
            if (Of<CharacterLedgeSystem>(root) is { } l && Of<CharacterLedgeSystem>(you) is { } yl) l.m_data = yl.m_data;
            DodgeLikeYou(you);
            FriendMod.Log.Msg("Jumps like a survivor.");
        }

        // ---------- the map ----------

        static void ReadWays()
        {
            if (points != null && points.Length > 0 && Time.time - gapsAt < 20f) return; var known = gaps; var at = new Dictionary<IntPtr, int>(); var p = new List<Vector3>(); var l = new List<List<(int, float)>>(); var f = new List<(int, int)>(); var over = new List<(int, int, float, int)>(); int can = root.m_traversalFlags;
            int Of(PathfindingNode n) { if (!at.TryGetValue(n.Pointer, out var i)) { at[n.Pointer] = i = p.Count; p.Add(n.m_position); l.Add(new()); } return i; }
            bool Off(PathfindingNode n) => n.m_disabledRuntime;
            if (websKept == null || websKept.Length == 0 || websKept.Any(x => x == null)) { websKept = All<PathfindingWebInstance>(); jumpsKept = null; }
            if (jumpsKept == null || jumpsKept.Any(v => v == null)) jumpsKept = All<JumpVolume>(); // they are looked up once per map: such a look takes a whole picture of the game
            foreach (var x in websKept)
            {
                if (!x.gameObject.scene.IsValid() || x.m_webAsset is not { } w) continue;
                foreach (var c in w.m_connections)
                {
                    if (c == null || c.m_fromNode == null || c.m_toNode == null) continue; int flags = (int)(c.m_traversableBy?.TryCast<TraversalFlagsAsset>()?.m_flags ?? 0); int a = Of(c.m_fromNode), b = Of(c.m_toNode); if ((flags & can) == 0 || Off(c.m_fromNode) || Off(c.m_toNode)) continue;
                    bool pass = true; for (int i = 0; pass && c.m_obstacles != null && i < c.m_obstacles.Count; i++) pass = !c.m_obstacles[i].ObstacleEnabled || ((c.m_obstacles[i].ObstacleTypeId?.TypeFlag ?? 0) & ~Passes) == 0; if (!pass) continue;
                    if ((flags & 1) == 0 && Mathf.Abs(p[a].x - p[b].x) > 1.5f) { over.Add((a, b, Mathf.Max(c.m_length, .1f), flags)); continue; } l[a].Add((b, Mathf.Max(c.m_length, .1f)));
                    if ((flags & 1) != 0 && Mathf.Abs(p[a].z) < .5f && Mathf.Abs(p[b].z) < .5f && Mathf.Abs(p[a].x - p[b].x) > .05f && Mathf.Abs(p[a].y - p[b].y) < 1.3f) f.Add((a, b));
                }
            }
            points = p.ToArray(); links = l.ToArray(); flat = f.ToArray(); gaps = new(); gapsAt = Time.time;
            foreach (var v in jumpsKept) if (v.gameObject.scene.IsValid() && v.m_launchPoint != null) { var g = new Gap { Place = v, From = v.m_launchPoint.position, Way = v.Direction.ToString().Contains("Right") ? 1 : -1 }; if (known?.FirstOrDefault(k => k.Place != null && k.Place.Pointer == v.Pointer) is { } k) gaps.Add(k); else if (Lands(g)) gaps.Add(g); }
            var seen = new StringBuilder(); // the net's own links over a gap: they only count as a jump
            foreach (var (a, b, d, flags) in over)
            {
                var g = gaps.FirstOrDefault(g => Mathf.Abs(p[a].x - g.From.x) < 1.6f && Mathf.Abs(p[a].y - g.From.y) < .8f && (p[b].x - p[a].x) * g.Way > 0f);
                if (g != null) { g.InNet = true; seen.Append($"{At(p[a])}>{At(p[b])}={flags} "); } else links[a].Add((b, d));
            }
            netJumps = seen.ToString(); lowest = p.Count == 0 ? -999f : p.Min(x => x.y);
            if (known != null) gaps.AddRange(known.Where(k => k.Place == null));
        }

        /// How far the floor goes on in this direction, without a hole or a high step.
        static float FloorTo(Vector3 my, int way, float most)
        {
            float d = 0f, y = my.y; while (d < most) { if (!FloorAt(my.x + way * (d + .2f), y, .4f, out float h) || Mathf.Abs(h - y) > .4f) return d; y = h; d += .2f; }
            return most;
        }
        /// The height of the floor at x, on the piece that is nearest below (or a little above) y.
        static bool FloorAt(float x, float y, float above, out float floor)
        {
            floor = -999f; foreach (var (a, b) in flat) { Vector3 p = points[a], q = points[b]; if (x < Mathf.Min(p.x, q.x) - .05f || x > Mathf.Max(p.x, q.x) + .05f) continue; float h = Mathf.Lerp(p.y, q.y, Mathf.InverseLerp(p.x, q.x, x)); if (h <= y + above && h > floor) floor = h; }
            return floor > -900f;
        }

        const float Later = .2f; // the jump begins this far behind the game's mark

        /// Follows the flight: 2 m level, then down in a curve. An edge in front of the hands is caught.
        static bool Lands(Gap g)
        {
            float Height(float x) { x = Mathf.Max(0f, x - 2f - Later); return g.From.y + .1f - .47f * x * x; }
            for (float x = 1f; x < 6.6f; x += .1f)
            {
                float at = g.From.x + x * g.Way, y = Height(x); if (g.From.y - y > DeepestLeap) return false;
                if (FloorAt(at, Height(x - .1f), .05f, out var h) && h >= y && (x > 1.8f || Mathf.Abs(h - g.From.y) > .3f)) { g.To = new Vector3(at + .4f * g.Way, h, 0f); return true; } // lands on it
                if (x > 1.8f && FloorAt(at + .6f * g.Way, y, 1.2f, out h) && h > y + .05f && !FloorAt(at, h, .1f, out var same) | same < h - .3f) { g.To = new Vector3(at + 1f * g.Way, h, 0f); return true; } // catches the edge
            }
            return false;
        }

        /// You jumped here: now they know for sure where one ends.
        static void LearnGap(Leap l)
        {
            ReadWays(); var g = gaps.FirstOrDefault(x => x.Way == l.Way && Mathf.Abs(x.From.x - l.From.x) < 1.2f && Mathf.Abs(x.From.y - l.From.y) < .8f);
            if (g == null) { gaps.Add(g = new Gap { From = l.From, Way = l.Way }); FriendMod.Log.Msg($"Learnt a jump from {At(l.From)} to {At(l.To)}."); } float in_ = l.To.x + .5f * l.Way; g.To = FloorAt(in_, l.To.y, 1.3f, out var h) && h > l.To.y - .6f ? new Vector3(in_, h, 0f) : l.To; g.BadUntil = 0f; // half a step in from the edge
        }

        /// The shortest way from one place to another. first: the first gap on it, null when none is needed. Endless: no way.
        static float Way(Vector3 from, Vector3 to, bool jump, out Gap first)
        {
            ReadWays(); first = null; var use = jump ? gaps.Where(g => Time.time > g.BadUntil && (g.Place == null || g.Place.isActiveAndEnabled)).ToList() : new List<Gap>();
            int n = points.Length, all = n + 2 + use.Count * 2; var more = new Dictionary<int, List<(int, float)>>(); void Link(int a, int b, float d) { if (!more.TryGetValue(a, out var l)) more[a] = l = new(); l.Add((b, d)); }
            var place = new Vector3[all - n]; place[0] = from; place[1] = to; for (int i = 0; i < use.Count; i++) { place[2 + i * 2] = use[i].From; place[3 + i * 2] = use[i].To; Link(n + 2 + i * 2, n + 3 + i * 2, Mathf.Abs(use[i].To.x - use[i].From.x) + (use[i].InNet ? 0f : JumpCosts)); }
            // each place joins the pieces of floor it stands on
            var on = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < place.Length; i++)
            {
                float best = 99f; (int, int) near = default; bool any = false;
                foreach (var e in flat)
                {
                    Vector3 p = points[e.Item1], q = points[e.Item2]; float x = Mathf.Clamp(place[i].x, Mathf.Min(p.x, q.x), Mathf.Max(p.x, q.x)), h = Mathf.Lerp(p.y, q.y, Mathf.InverseLerp(p.x, q.x, x)), off = Mathf.Abs(place[i].x - x), high = Mathf.Abs(place[i].y - h); if (high > .9f) continue;
                    if (off < .15f) { any = true; if (!on.TryGetValue(e, out var l)) on[e] = l = new(); l.Add(i); } else if (off + high < best) { best = off + high; near = e; }
                }
                if (!any && best < 1.6f) { if (!on.TryGetValue(near, out var l)) on[near] = l = new(); l.Add(i); }
            }
            foreach (var ((a, b), l) in on)
                foreach (var i in l)
                {
                    Link(a, n + i, Mathf.Abs(points[a].x - place[i].x)); Link(n + i, b, Mathf.Abs(points[b].x - place[i].x));
                    foreach (var j in l) if (i != j && (place[j].x - place[i].x) * (points[b].x - points[a].x) >= 0f) Link(n + i, n + j, Mathf.Abs(place[j].x - place[i].x));
                }
            var dist = new float[all]; var prev = new int[all]; Array.Fill(dist, float.PositiveInfinity); Array.Fill(prev, -1); dist[n] = 0f; var open = new PriorityQueue<int, float>(); open.Enqueue(n, 0f);
            while (open.TryDequeue(out var i, out var d))
            {
                if (d > dist[i]) continue; if (i == n + 1) break;
                void Go(int j, float c) { if (d + c < dist[j] - .001f) { dist[j] = d + c; prev[j] = i; open.Enqueue(j, d + c); } }
                if (i < n) foreach (var (j, c) in links[i]) Go(j, c); if (more.TryGetValue(i, out var m)) foreach (var (j, c) in m) Go(j, c);
            }
            if (!float.IsInfinity(dist[n + 1])) for (int i = n + 1; prev[i] >= 0; i = prev[i]) if (i >= n + 3 && (i - n) % 2 == 1 && prev[i] == i - 1) first = use[(i - n - 3) / 2];
            return dist[n + 1];
        }

    }
}
