using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Response;
using Il2CppDRS.Game.Environment.Traversal;
using UnityEngine;

namespace ITDFriend
{
    /// Where a zombie walks next. The game writes it down for each one: which way, how far, and how long it stands there before it turns.
    static unsafe partial class Friend
    {
        struct Round { internal bool Known; internal int Way; internal float Far, Wait; internal bool Walks => Known && Far > 0f; }
        sealed class Ends { internal float RightOld = float.NaN, LeftOld = float.NaN;
            /// Of the last two turns on this side the one that is further out, or the one that is nearer.
            internal float End(bool right, bool far) { float a = right ? Right : Left, b = right ? RightOld : LeftOld; return float.IsNaN(b) ? a : float.IsNaN(a) ? b : right == far ? Mathf.Max(a, b) : Mathf.Min(a, b); }
            internal bool Lost; internal int Way; internal float Left = float.NaN, Right = float.NaN, TurnedAt = -99f, TurnedX, StoodAt = -99f, LastX, LastAt, Gone, Took; internal float At(float side) => side > 0f ? Right : Left; }

        static Round RoundOf(CharacterRoot r)
        {
            try
            {
                var o = MindOf(r)?.m_blackboard?.InternalBlackboard?.GetDataOrNull(Il2CppDRS.Game.AI.BlackboardHashes.PatrolParamsKey); if (o == null) return default;
                byte* p = (byte*)o.Pointer + 16; int way = *(int*)p; return new Round { Known = way is 0 or 1, Way = way == 1 ? 1 : -1, Far = *(float*)(p + 4), Wait = *(float*)(p + 8) }; // the wrapped value lies right after the head of the object
            }
            catch (Exception e) { FriendMod.Complain("Patrol: " + e.Message); return default; }
        }

        /// Some never walk up and down, and the game can still have an old round written down for them. What counts is what they do: same place and same side for a while. A walker can stand at its wall for more than 5 seconds.
        sealed class Still { internal float X, Side, Since; }
        static readonly Dictionary<IntPtr, Still> stills = new(); const float StandsAfter = 8f;
        static bool StandsStill(CharacterRoot r, float now) => !RoundOf(r).Walks || stills.TryGetValue(r.Pointer, out var s) && now - s.Since > StandsAfter;

        static readonly Dictionary<IntPtr, Ends> rounds = new(); static float roundsNext; static bool stepping;

        /// They walk until a wall or a shut door stops them, stand there for up to 2 seconds and walk back. Both ends are learnt by watching.
        static void WatchRounds(float now)
        {
            if (now < roundsNext) return; roundsNext = now + .15f;
            foreach (var (r, e) in Enemies())
            {
                float standsAt = r.CharacterTransform.position.x, looksTo = Facing(r); if (!stills.TryGetValue(r.Pointer, out var st)) stills[r.Pointer] = new Still { X = standsAt, Side = looksTo, Since = now };
                else if (Mathf.Abs(st.X - standsAt) > .15f || st.Side != looksTo) { st.X = standsAt; st.Side = looksTo; st.Since = now; }
                WatchLeg(r, e, now);
                if (!InView(r)) { if (rounds.TryGetValue(r.Pointer, out var gone)) gone.Lost = true; continue; }
                var w = RoundOf(r); if (!w.Walks) continue; if (!rounds.TryGetValue(r.Pointer, out var k)) { rounds[r.Pointer] = new Ends { Way = w.Way }; continue; }
                if (k.Lost) { k.Lost = false; k.Way = w.Way; continue; } // it may have turned meanwhile, nobody saw where
                var at = r.CharacterTransform.position; float x = at.x;
                // It has walked past the old end, or the door that ended its walk is open now: the end is not known any more.
                if (x > k.Right + .5f || Opened(k.Right, at)) k.Right = k.RightOld = float.NaN; if (x < k.Left - .5f || Opened(k.Left, at)) k.Left = k.LeftOld = float.NaN;
                if (!float.IsNaN(k.Right) && ShutBetween(at, new Vector3(k.Right, at.y, 0f)) != null) k.Right = k.RightOld = float.NaN; if (!float.IsNaN(k.Left) && ShutBetween(at, new Vector3(k.Left, at.y, 0f)) != null) k.Left = k.LeftOld = float.NaN; // a door is shut now that was open
                if (now - k.LastAt < .4f && Mathf.Abs(x - k.LastX) is > .02f and < 1f && AlertName(e).Contains("Unalert")) { if (k.Took > 20f) { k.Gone *= .5f; k.Took *= .5f; } k.Gone += Mathf.Abs(x - k.LastX); k.Took += now - k.LastAt; } k.LastAt = now;
                if (Mathf.Abs(x - k.LastX) > .02f) k.StoodAt = -99f; else if (k.StoodAt < 0f && Mathf.Abs(x - k.TurnedX) > .15f) k.StoodAt = now; k.LastX = x;
                if (w.Way == k.Way) continue; if (AlertName(e).Contains("Unalert")) { if (k.Way > 0) { k.RightOld = k.Right; k.Right = x; } else { k.LeftOld = k.Left; k.Left = x; } } k.Way = w.Way; k.TurnedAt = now; k.TurnedX = x;
            }
        }

        /// One leg of its walk: the way it goes now, and when it began. The game picks a new one when the time for it is over, often the same way again, also when a wall or a shut door has stopped it long before.
        sealed class Leg { internal int Way; internal float Far, Wait, Since; internal bool Whole; internal float X; }
        static readonly Dictionary<IntPtr, Leg> legs = new();
        static void WatchLeg(CharacterRoot r, ThreatAiEntity e, float now)
        {
            var w = RoundOf(r); if (!w.Walks || !AlertName(e).Contains("Unalert")) { legs.Remove(r.Pointer); return; }
            if (!legs.TryGetValue(r.Pointer, out var g)) { legs[r.Pointer] = new Leg { Way = w.Way, Far = w.Far, Wait = w.Wait, Since = now, X = r.CharacterTransform.position.x }; return; }
            if (g.Way == w.Way && g.Far == w.Far && g.Wait == w.Wait) return; float x = r.CharacterTransform.position.x;
            g.Way = w.Way; g.Far = w.Far; g.Wait = w.Wait; g.Since = now; g.Whole = true; g.X = x;
        }

        static bool Opened(float end, Vector3 on) => !float.IsNaN(end) && doorsHere.Any(d => d.It.m_model != null && d.Look.IsDoorOpen && LevelWith(on, d) && Mathf.Abs(d.At.x - end) < 1.6f);

        const float Creeps = 1.5f, Turning = 1.3f, SetsOff = 1f, Strolls = .9f, StandsAtEnd = .5f, DoorTakes = 3.6f, DoorPushed = .8f; // metres per second of the follower and of a zombie, seconds to turn round, seconds for a door

        static DoorBehind ShutBetween(Vector3 a, Vector3 b)
        {
            DoorBehind first = null; foreach (var d in doorsHere) if (d.It.m_model != null && !d.Look.IsDoorOpen && LevelWith(a, d) && LevelWith(b, d) && (d.At.x - a.x) * (d.At.x - b.x) < 0f && (first == null || Mathf.Abs(d.At.x - a.x) < Mathf.Abs(first.At.x - a.x))) first = d;
            return first;
        }

        // ---------- looking through a door ----------

        static float peekSince, peekAgain, enters, doorSince; static bool Peeking => StateName().Contains("DoorPeekingIdle");

        /// Only what it can see counts: nothing in between, or a door that it is looking through.
        static bool InView(CharacterRoot z)
        {
            Vector3 my = root.CharacterTransform.position, q = z.CharacterTransform.position; if (Mathf.Abs(q.x - my.x) > 15f || Mathf.Abs(q.y - my.y) > 1.5f) return false;
            var d = ShutBetween(my, q); if (d == null) return Clear(my + Vector3.up * 1.3f, q + Vector3.up * 1.3f); return d.Look.IsPeeking && Peeking && ShutBetween(Past(d, my), q) == null;
        }

        static Vector3 Past(DoorBehind d, Vector3 my) => new(d.At.x - SideOf(my, d) * .4f, my.y, my.z);

        /// Pushes against the door, crouched. That opens it a crack, and it stays like that as long as they push.
        static void LeanOn(DoorBehind d, Vector3 my) { if (walking) StopWalking(); Keys[Sneak] = 1; Keys[Sprint] = 0; *(float*)Keys = -SideOf(my, d); }

        /// Before anybody goes in: a look through the door, the way you do it. True when it has seen enough to decide, and as long as it goes on looking or has decided to go in.
        const bool onlyLook = false, closeLook = false;
        const float FarEnough = .72f;
        static bool LooksThrough(DoorBehind d, List<CharacterRoot> there, Vector3 my, float now)
        {
            if (now < enters) return true; Keys[Sneak] = 1; float side = SideOf(my, d), off = Mathf.Abs(my.x - d.At.x); bool looks = Peeking && d.Look.IsPeeking;
            // Once it looks it goes on looking, also when one comes up to the door and stands right behind it: a zombie doesn't see who holds the look, but it does see who lets go of the door.
            if (now < peekAgain) { why = "keeps still at the door"; StopWalking(); Keys[Sneak] = 1; return false; }
            if (looks)
            {
                // A zombie that walks right up against the door feels who leans on it from the other side (0.65 m). A hand's width back is out of its reach, and the door stays open a crack.
                if (off < FarEnough && !closeLook) root.Motor.SetPosition(new Vector3(Mathf.MoveTowards(my.x, d.At.x + side * FarEnough, .4f * Time.deltaTime), my.y, my.z), false);
                if (peekSince == 0f) peekSince = now; LeanOn(d, my); why = "looks through the door"; if (onlyLook) return false; if (peeked == d.It.Pointer && peekedFor == orderAt) return true; // it knows the room already
                if (now - peekSince < .6f) return false; peeked = d.It.Pointer; peekedFor = orderAt; FriendMod.Log.Msg($"Looks through the door at {At(d.At)}."); return true;
            }
            // Locked or blocked: pushing does not open it a crack. Don't stand there for ever.
            if (off > .9f || leanFor != d.It.Pointer || now - leanSeen > 1f) { leanFor = d.It.Pointer; leanSince = now; } leanSeen = now;
            if (now - leanSince > 4f)
            {
                bool locked = d.It.m_unlockModule is { } u && u.IsLocked(root); FriendMod.Log.Msg($"The door at {At(d.At)} does not open a crack{(locked ? ", it is locked" : "")}: stays out. {At(my)} {StateName()} looks={Peeking}/{d.Look.IsPeeking}"); leanFor = IntPtr.Zero;
                lowUntil = now + 15f; Speak(locked ? Talk.Locked : Talk.NoWay, 3f); Give(Order.Follow); return false;
            }
            peekSince = 0f; why = "goes to the door to look"; if (off > .9f && !Peeks()) WalkTo(null, new Vector3(d.At.x + side * .6f, my.y, 0f), .25f, .3f, false, true); else LeanOn(d, my); return false;
        }

        static float pushSince; static IntPtr pushFor;
        /// Straight from the look into the room, the way you do it: the button, and on with it. The game's own walker first goes back, stands there and then opens the door. False: it does not work here, the walker has to do it.
        static bool Pushes(DoorBehind d, Vector3 my, float now)
        {
            if (Mathf.Abs(my.x - d.At.x) > 1.2f) return false; if (pushFor != d.It.Pointer || now - pushSince > 6f) { pushFor = d.It.Pointer; pushSince = now; } if (now - pushSince > 2.5f) return false;
            LeanOn(d, my); Press(d.It, now); why = "opens the door"; return true;
        }

        static IntPtr peeked, leanFor; static float peekedFor = -1f, leanSince, leanSeen;

        static bool Peeks() => StateName().Contains("DoorPeeking");

        /// How long it looks away on a walk of that length, measured on the game's own zombies: it stands a second after it has turned, walks, stands 0.5 to 2 seconds and needs 1.3 seconds to turn back.
        static float Away(CharacterRoot r, float room) => SetsOff + room / PaceOf(r) + StandsAtEnd + Turning;

        /// How fast this one walks up and down, by what was seen of it. Until it was seen for two seconds: what most of them do.
        static float PaceOf(CharacterRoot r)
        {
            return r != null && rounds.TryGetValue(r.Pointer, out var k) && k.Took > 2f ? Mathf.Clamp(k.Gone / k.Took, .3f, 3f) : Strolls;
        }

        /// It was not seen turning there yet: how far the way in front of it is free, up to a wall, a shut door, a counter or a gap. The game has also drawn how far it goes this time, that comes off afterwards.
        static float EndAhead(CharacterRoot r, float x, float side)
        {
            if (!legs.TryGetValue(r.Pointer, out var g) || g.Far <= 0f || (g.Way > 0 ? 1f : -1f) != side) return float.NaN;
            float y = r.CharacterTransform.position.y, free = Mathf.Min(g.Whole ? Mathf.Max(0f, g.Far - Mathf.Abs(x - g.X)) : 2f, 12f); // how far of it is gone already is not known when nobody saw the start
            foreach (float h in new[] { .35f, 1f }) if (Physics.Raycast(new Vector3(x, y + h, 0f), new Vector3(side, 0f, 0f), out var hit, free + .5f, SeesThroughNot)) free = Mathf.Min(free, Mathf.Max(0f, hit.distance - .5f));
            for (float d = .5f; d <= free; d += .5f) if (!Physics.Raycast(new Vector3(x + side * d, y + .5f, 0f), Vector3.down, 1.1f, SeesThroughNot)) { free = d - .5f; break; }
            return x + side * free;
        }

        /// Seconds until it faces this way again, while it looks away. Below 0: not known yet.
        static float LooksAwayFor(CharacterRoot r, float x, float side, float now)
        {
if (!rounds.TryGetValue(r.Pointer, out var k)) return -1f; var w = RoundOf(r); if (w.Way != (side > 0f ? 1 : -1)) return Mathf.Max(0f, Turning - (now - k.TurnedAt)); // it has begun to turn
            bool begun = Mathf.Abs(x - k.TurnedX) > .15f; if (begun && k.StoodAt > k.TurnedAt) return Mathf.Max(0f, w.Wait - (now - k.StoodAt)) + Turning; // at the end of its walk: the game has already drawn how long it stands there
            float end = k.At(side); if (float.IsNaN(end)) end = EndAhead(r, x, side); if (float.IsNaN(end)) return -1f; float left = Mathf.Max(0f, (end - x) * side); if (legs.TryGetValue(r.Pointer, out var g) && g.Whole && g.Way == w.Way) left = Mathf.Min(left, Mathf.Max(0f, g.Far - Mathf.Abs(x - g.X))); // it does not always go as far as it can
            return (begun ? 0f : Mathf.Max(0f, Turning + SetsOff - (now - k.TurnedAt))) + left / PaceOf(r) + StandsAtEnd + Turning;
        }

        /// Quietly from behind to one that walks up and down: out of its sight until it has turned its back, and then only when there is time to get there.
        static void SneakBehindWalker(CharacterRoot who, Vector3 my, Vector3 p, float side, float behind, float sees, float noticed, float now)
        {
            var door = ShutBetween(my, p); rounds.TryGetValue(who.Pointer, out var k); float away = Mathf.Sign(my.x - p.x), here = k?.At(away) ?? float.NaN, there = k?.At(-away) ?? float.NaN; Keys[Sneak] = 1;
            float room = float.IsNaN(here) || float.IsNaN(there) ? 99f : Mathf.Abs(here - there);
            if (behind > 0f)
            {
                float left = LooksAwayFor(who, p.x, side, now), gap = Mathf.Max(0f, behind - StabReach + .1f), path = float.IsNaN(there) ? 0f : Mathf.Abs(there - p.x), slow = Mathf.Min(PaceOf(who) - .2f, Creeps - .3f), t = gap / (Creeps - slow); if (t * slow > path) t = (gap + path) / Creeps; if (door != null) t += DoorPushed; if (resting) t += ComesOut; if (!(resting && spot != null && spot.IsFrontPlaneCover) && KeyBetween(my, p)) t += .4f;
                // Through a door only when it is known how far this one walks and there is time to get to it: in a short hallway it is back at once.
                bool go = door != null ? left > Turning && t < left || left < 0f && (gap < .8f || now - orderAt > 25f) : (left < 0f ? behind < (stepping ? 8f : 4f) || now - orderAt > 25f : t < left + (stepping ? .6f : 0f) || now - orderAt > 60f && t < left + 1.5f);
                if (go && resting && !stepping && !Covered(StateName()) && t + 1f > left) go = false; // nearly in its hiding place: on the way past it there is no time for second thoughts
                if (go && resting && behind < OverSpace && left > 2f) go = false; // still right behind the counter: whoever climbs over now kicks it
                if (go && !stepping && gap > 1f) FriendMod.Log.Msg($"It walks away: goes in from {gap:0.0} m, needs {t:0.0} s of {left:0.0} s.");
                if (go && !stepping && gap > 1f) Speak(Talk.GoingIn, 10f); if (!go && !resting && door == null && left > 0f && gap < 2.5f && gap / 4f + .15f < left && !Hush(who)) { stepping = true; why = "dashes"; WalkTo(null, new Vector3(p.x - side * 1f, p.y, 0f), .15f, .3f, true, false); return; }
                
                if (door != null && now < enters) go = true; // the door is on its way
                if (go) { if (door != null && now >= enters) enters = now + 4.5f; stepping = true; if (resting) { resting = false; if (Covered(StateName()) && spot != null && spot.IsFrontPlaneCover) { StopWalking(); overBy = now + 2.5f; overAt = now; overTo = CoverSide(); overKey = KeyOver(my); return; } }
                    if (Covered(StateName()) && spot != null && !spot.IsFrontPlaneCover) { StopWalking(); LeaveCover(now); Keys[Sneak] = 1; quietUntil = now + 2f; why = "comes out of its corner"; return; }
                    why = "sneaks up"; quietUntil = now + 2f; if (door != null && Pushes(door, my, now)) return; WalkTo(null, new Vector3(p.x - side * 1.15f, p.y, 0f), .15f, .3f, false, true); return; }
            }
            else if (door == null && (behind > -3.5f && !Hush(who) && !(resting && Covered(StateName())) || noticed > 14f)) { Give(Order.Attack); target = who; return; } // too late: strike first
            stepping = false;
            // It walks up and down so far behind the door that it can't see anybody who comes in: go in, and wait for it nearer by.
            if (door != null && now - orderAt > 3f && Mathf.Abs(p.x - door.At.x) > sees + 2f && (float.IsNaN(here) ? Mathf.Abs(p.x - door.At.x) > sees + 5f : Mathf.Abs(here - door.At.x) > sees + 1.5f) || door != null && now < enters)
            {
                if (now >= enters) { enters = now + 4.5f; FriendMod.Log.Msg($"It walks {Mathf.Abs(p.x - door.At.x):0.0} m behind the door, too far to see it: goes in and waits there."); }
                why = "goes in"; if (Pushes(door, my, now)) return; WalkTo(null, new Vector3(door.At.x - away * 1f, my.y, 0f), .15f, .3f, false, true); return;
            }
            if (door != null && now - orderAt > 60f) { FriendMod.Log.Msg("It never walks away for long enough: too risky."); lowUntil = now + 15f; Speak(Talk.Risky, 3f); Give(Order.Follow); return; }
            if (door != null) { enters = 0f; LeanOn(door, my); why = "looks through the door"; Speak(Talk.Waiting, 25f); return; }
            // It comes back this way: behind the door that led in, and shut it. A door close by is better than any other hiding place.
            var way = behind <= 0f && !resting ? WayOut(my, p.x, away) : null; bool closeBy = way != null && (way.At.x - my.x) * away < 3.5f; if (closeBy && LeavesBy(way, my, away, who, p, now)) return;
            if (!closeBy && Rests(who, my, p, away, here, there, sees, behind, side, now)) return;
            if (behind <= 0f && !(!float.IsNaN(here) && Mathf.Abs(here - my.x) > sees + .3f) && Mathf.Abs(p.x - my.x) < sees + 3f && WayOut(my, p.x, away) is { Open: true } exit)
            {
                if (SideOf(my, exit) == away && CloseDoor(my, Boss?.CharacterTransform.position ?? my, true, now, true)) return;
                float back = exit.At.x + away * DoorSpace; if ((back - my.x) * away > .3f && FreeTo(my, away, who)) { backing = true; why = "gets out of sight"; WalkTo(null, new Vector3(back, my.y, 0f), .15f, .3f, false, true); return; }
            }
            // Wait where it will not see anybody when it comes back: behind the door, or further from the end of its walk than it can see. With a short walk a bit closer, else there is never enough time.
            float safe = sees + .7f, most = Creeps * Away(who, room) - room + StabReach - .3f; if (room < 90f && safe > most) safe = Mathf.Clamp(most, 5.4f, sees - .8f); // from "most" metres it just gets there in time
            float goal = (float.IsNaN(here) ? p.x : here) + away * safe, off = (goal - my.x) * away; // more than 0: further back
            bool walk = off > (backing ? .15f : .6f) || off < (backing ? -.15f : -1f);
            if (off < 0f && behind <= 0f && Mathf.Abs(my.x - p.x) < sees + 4f) walk = false; // it looks this way: never towards it
            if (off > 0f && behind > 0f && float.IsNaN(here) && LooksAwayFor(who, p.x, side, now) > 2.5f) walk = false; // it walks away by itself, and how far is not known yet: stay, the chance may come at once
            if (walk && off > 0f)
            {
                float back = FloorTo(my, (int)away, off + .5f) - .5f; if (back < off) { off = back; goal = my.x + away * off; } walk = off > .15f && FreeTo(my, away, who); // never back over an edge, or it jumps away from its own zombie
            }
            if (walk && off < 0f && !FloorAt(goal, my.y, .9f, out _)) // the best place is in the middle of a hole: only up to its edge
            {
                float on = FloorTo(my, -(int)away, .5f - off) - .5f; if (on < .15f) walk = false; else goal = my.x - away * Mathf.Min(on, -off);
            }
            backing = walk; if (!walk) { StopWalking(); Keys[Sneak] = 1; why = "waits until it turns round"; Speak(Talk.Waiting, 25f); return; }
            why = off > 0f ? "backs away" : "comes closer"; WalkTo(null, new Vector3(goal, my.y, 0f), .15f, .3f, false, true);
        }

        // ---------- waiting in a hiding place ----------

        const float ComesOut = .8f;  static bool resting; static Vector3 restAt;

        /// The game's own rule: inside a hiding spot (a cupboard and the like) nobody can be seen from any side. A counter, a table, a low wall or a window hides nobody by itself: a zombie sees every part of the body that nothing solid stands in front of.
        /// So that kind only counts when it is between us and the whole walk of the zombie, looked up with the same kind of ray as its eyes use.
        static bool Hides(ACoverVolume s, Vector3 at, float here, float there, float sees, float floor)
        {
            if (!s.IsFrontPlaneCover)
            {
                if (s.TryCast<HidingSpotVolume>() != null) return true;
                if (s.TryCast<CoverVolumeDoubleSided>() is { } two) return Blind(two.m_leftCoverPoint.position) && Blind(two.m_rightCoverPoint.position); // the game picks the side
                return Blind(at);
            }
            // Beside a window or in the corner of a wall: the game has a plate there that stops the look from one side only, and none on the other side.
            bool Blind(Vector3 c)
            {
                for (float k = 0f; k <= 1.01f; k += .25f)
                {
                    float x = Mathf.Lerp(here, there, k); if (Mathf.Abs(x - c.x) > sees + 1f) continue; var eye = new Vector3(x, floor + 1.6f, 0f);
                    foreach (var b in Squeezed) if (!Physics.Linecast(eye, new Vector3(c.x + b.x, floor + b.y, c.z + b.z), SeesThroughNot)) return false;
                }
                return true;
            }
            float lean = Mathf.Sign(s.transform.position.x - at.x);
            for (float k = 0f; k <= 1.01f; k += .25f)
            {
                float x = Mathf.Lerp(here, there, k); if (Mathf.Abs(x - at.x) > sees + 1f) continue; var eye = new Vector3(x, floor + 1.6f, 0f);
                foreach (var b in Crouched) if (!Physics.Linecast(eye, new Vector3(at.x + b.x * lean, floor + b.y, b.z), SeesThroughNot)) return false;
            }
            return true;
        }
        const float OverSpace = 2.6f; static float overBy, overAt, overTo, noCounters = -1f; static int overKey;
        /// Straight over the counter it hid behind, the way a player does it: hold towards it and press the key. The game's own walker only climbs when it comes walking, from right beside it it stood there for good.
        static bool GoesOver(Vector3 my, float now)
        {
            if (now >= overBy) return false; Keys[Front] = Keys[Back] = 0;
            string state = Moves(root); if (order != Order.Sneak || spot == null || (my.x - spot.transform.position.x) * overTo > .4f && !state.Contains("Vault")) { overBy = 0f; FriendMod.Log.Msg($"Over the counter in {now - overAt:0.0} s."); return false; }
            why = "climbs over"; walking = false; Keys[Sneak] = 1; holdAxis = overTo; if (!state.Contains("Vault") && (now - overAt) % .4f < .2f) { if (overKey == JumpKey) holdJump = true; else holdUp = true; }
            if (overBy - now < .1f) { overBy = 0f; noCounters = orderAt; FriendMod.Log.Msg($"Does not get over the counter: {state}"); } return true;
        }
        /// Crouched beside a window or a table that is on the way to the zombie: the game puts it in cover there by itself. Out of it and up to it again went on for ever, so over it, as long as a shut door is in front of the zombie or it is on its way in already.
        static bool OnItsWay(Vector3 my, float now)
        {
            if (order != Order.Sneak || target == null || Gone(target) || noCounters == orderAt) return false; var p = target.CharacterTransform.position; if (!stepping && ShutBetween(my, p) == null) return false;
            var c = spots.Where(s => s != null && s.isActiveAndEnabled && s.IsFrontPlaneCover && Apart(s.GetClosestPointOnWeb(), my) < .8f).OrderBy(s => Mathf.Abs(s.GetClosestPointOnWeb().x - my.x)).FirstOrDefault(); if (c == null) return false;
            var was = spot; spot = c; float to = CoverSide(); if ((p.x - my.x) * to <= 0f || !KeyBetween(my, new Vector3(my.x + to * 2f, my.y, 0f))) { spot = was; return false; }
            StopWalking(); overBy = now + 2.5f; overAt = now; overTo = to; overKey = KeyOver(my); return GoesOver(my, now);
        }
        static Vector3[] tables = Array.Empty<Vector3>(); static float tablesAt = -99f;
        static bool KeyBetween(Vector3 a, Vector3 b)
        {
            if (Time.time - tablesAt > 5f || Time.time < tablesAt) { tablesAt = Time.time; tables = Vaults().Where(v => v.gameObject.scene.IsValid()).Select(v => v.transform.position).ToArray(); }
            foreach (var v in tables) if (Mathf.Abs(v.y - a.y) < 1.2f && (v.x - a.x) * (v.x - b.x) < 0f) return true;
            return false;
        }
        static int KeyOver(Vector3 my) => Vaults().Where(v => v.gameObject.scene.IsValid() && Apart(v.transform.position, my) < 2.5f).OrderBy(v => Mathf.Abs(v.transform.position.x - my.x)).FirstOrDefault() is { } n && n.m_traverseUsingUpInput ? ClimbUp : JumpKey;

        /// Hip, head, both feet and back of somebody who leans on a counter, measured from where they sit; x is towards the counter.
        static readonly Vector3[] Crouched = { new(.13f, .42f, .24f), new(.23f, .83f, -.1f), new(-.07f, .19f, .35f), new(.37f, .11f, .05f), new(.16f, .74f, .04f) };
        /// The same for somebody who squats against a wall, facing left and facing right; z is from the place where the game puts them.
        static readonly Vector3[] Squeezed = { new(.02f, .47f, .03f), new(.15f, .78f, -.42f), new(-.17f, .21f, .35f), new(.2f, .09f, -.15f), new(.08f, .72f, -.26f), new(0f, .4f, .05f), new(.01f, .81f, -.33f), new(-.2f, .08f, -.22f), new(.16f, .18f, .18f), new(.03f, .71f, -.18f) };
        const int SeesThroughNot = 0x9001; // what stops the look of a zombie

        static Vector3 PlaceIn(ACoverVolume s, float away)
        {
            if (s.IsFrontPlaneCover) return s.GetClosestPointOnWeb();
            if (s.TryCast<CoverVolumeDoubleSided>() is { } two) { Vector3 l = two.m_leftCoverPoint.position, r = two.m_rightCoverPoint.position; return (l.x - r.x) * away > 0f ? l : r; }
            return s.TryCast<CoverVolume>()?.m_coverPoint?.position ?? s.GetClosestPointOnWeb();
        }

        /// Waits for it in a hiding place, if there is a good one nearer to its walk than the place where it can't see that far. True: on the way there, or in it.
        /// How far from the near end of its walk a hiding place may be: out of it, up to the zombie and the kill, all while it walks to the other end and turns round there.
        static float InTime(CharacterRoot r, float room) => Creeps * (Away(r, room) - ComesOut) - room + StabReach - .1f;
        static ACoverVolume outOf; static float outAt; // the corner it is on its way out of, to a better one

        static bool Rests(CharacterRoot who, Vector3 my, Vector3 p, float away, float here, float there, float sees, float behind, float side, float now)
        {
            if (noCounters == orderAt) { resting = false; return false; }
            // Not known yet how far it walks: then a place that hides from where it is now up to right beside it.
            bool unknown = float.IsNaN(here) || float.IsNaN(there);
            float reach = InTime(who, Mathf.Abs(here - there)); // further from its walk than this there is never enough time to get to it from behind
            if (resting && spot != null && spot.isActiveAndEnabled)
            {
                string state = StateName();
                if (outOf != null) { if (Covered(state) && now - outAt < 3f) { var next = spot; spot = outOf; LeaveCover(now); spot = next; Keys[Sneak] = 1; why = "moves up"; return true; } outOf = null; }
                if (spot.IsFrontPlaneCover || !Covered(state) || unknown || (restAt.x - here) * away <= reach || behind <= 0f) { HideThere(state, now); return true; }
                var was = (spot, restAt); if (!Best(LooksAwayFor(who, p.x, side, now) - ComesOut, (restAt.x - here) * away - .5f)) { HideThere(state, now); return true; }
                outOf = was.spot; outAt = now; FriendMod.Log.Msg($"Moves up from {At(was.restAt)} to a hiding place nearer to it: {At(restAt)}."); return true;
            }
            resting = false; if (!Best(behind > 0f ? LooksAwayFor(who, p.x, side, now) is var l && l < 0f && unknown ? 2.5f : l : -1f, 99f)) return false;
            resting = true; outOf = null; FriendMod.Log.Msg($"Waits in a hiding place: {spot.GetIl2CppType().Name} at {At(restAt)}, {(unknown ? "it is not known yet how far it walks" : FormattableString.Invariant($"{(restAt.x - here) * away:0.0} m from its walk"))}."); HideThere(StateName(), now); return true;

            bool Best(float left, float nearer)
            {
                ACoverVolume best = null; float least = nearer; Vector3 place = default;
                foreach (var s in spots)
                {
                    if (s == null || !s.isActiveAndEnabled) continue; var at = PlaceIn(s, away); if (Mathf.Abs(at.y - my.y) > 1.2f || ShutBetween(my, new Vector3(at.x, my.y, 0f)) != null) continue;
                    float from = here, to = there; if (unknown) { from = at.x - away * 1.5f; to = p.x; if ((at.x - to) * away < 1.8f) continue; }
                    float gap = (at.x - (unknown ? to : from)) * away, walk = Mathf.Abs(at.x - my.x); if (gap < 1.3f || !unknown && gap > sees - 1f || walk > (unknown ? 4f : 9f)) continue; // beside its walk, on our side
                    bool unseen = left > walk / Creeps + .8f || Mathf.Min(Mathf.Abs(at.x - p.x), Mathf.Abs(my.x - p.x)) - walk * .6f > sees + .3f; if (gap >= least) continue; bool hides = Hides(s, at, from, to, sees, my.y);
                    if (!unseen || !hides) continue;
                    best = s; least = gap; place = at;
                }
                if (best == null) return false; spot = best; restAt = place; return true;
            }
        }

        // ---------- several in the same room ----------

        const float KillTakes = 3.5f, RiskyAfter = 30f;

        /// Everybody else who is awake in the same room, and who sleeps on the way there: nobody gets past it without waking it, so it comes first.
        static List<CharacterRoot> Others(CharacterRoot who, Vector3 p) => Enemies().Where(x => x.Item1.Pointer != who.Pointer && !Gone(x.Item1) && x.Item1.CharacterTransform.position is var q && (!AlertName(x.Item2).Contains("Dormant") || Mathf.Abs(q.z) < .8f && (q.x - root.CharacterTransform.position.x) * (q.x - p.x) < 0f) && Mathf.Abs(q.y - p.y) < 1f && Mathf.Abs(q.x - p.x) < 13f && ShutBetween(p, q) == null && Clear(p + Vector3.up * 1.3f, q + Vector3.up * 1.3f)).Select(x => x.Item1).ToList();

        /// Where a zombie will be and which way it will look, a few seconds ahead.
        sealed class Ahead
        {
            internal float X, Side, Left, Right, Rest, Sees; internal bool Stands;
            internal bool Looks(float x) => (x - X) * Side is var d && d > -.3f && d < Sees + .3f;
            internal void Step(float dt)
            {
                if (Stands) return; if (Rest > 0f) { Rest -= dt; if (Rest <= 0f) Side = -Side; return; }
                X += Side * .8f * dt; float end = Side > 0f ? Right : Left; if ((end - X) * Side <= 0f) { X = end; Rest = .5f + Turning; }
            }
        }

        static Ahead Foresee(CharacterRoot r, float from, float now)
        {
            float x = r.CharacterTransform.position.x, side = Facing(r); var a = new Ahead { X = x, Side = side, Sees = Senses(r).Far, Stands = true }; if (AlertName(MindOf(r)).Contains("Dormant")) { a.Sees = -9f; return a; }
            var w = RoundOf(r); if (StandsStill(r, now)) return a; a.Stands = false; rounds.TryGetValue(r.Pointer, out var k); a.Left = k?.End(false, x > from) ?? float.NaN; a.Right = k?.End(true, x < from) ?? float.NaN; // the worse of its last two turns
            if (float.IsNaN(a.Left)) a.Left = x - .5f; if (float.IsNaN(a.Right)) a.Right = x + .5f; a.Left = Mathf.Min(a.Left, x); a.Right = Mathf.Max(a.Right, x); // not known yet: it may turn at any moment
            bool other = w.Way != (side > 0f ? 1 : -1);
            if (other && (k == null || now - k.TurnedAt > Turning + .5f)) { a.Stands = true; return a; } // its round says the other way, but nobody saw it begin to turn: it may stand like this for long
            if (other) a.Rest = Mathf.Max(.05f, Turning - (now - (k?.TurnedAt ?? now))); return a;
        }

        static CharacterRoot ordered; // the one the order was for, while another one in the row comes first

        /// In, the kill and back to the hiding place: is there time for all of it before one of them looks this way? Plays it through.
        static bool TimeForIt(CharacterRoot who, List<CharacterRoot> others, float x, float home, float opens, bool back, float now)
        {
            const float dt = .1f; var t = Foresee(who, x, now); var all = others.Select(o => Foresee(o, x, now)).ToList(); float from = Mathf.Sign(x - t.X), kill = -1f, seen = 0f;
            for (float at = 0f; at < 30f; at += dt)
            {
                bool shut = opens > 0f; if (kill < 0f) { if (!shut && t.Looks(x) || all.Any(a => (a.X - x) * (a.X - t.X) < 0f)) return false; // seen, or another one stands in between
                    if ((x - t.X) * from <= StabReach) kill = KillTakes; else if (opens > 0f) opens -= dt; else x -= from * Creeps * dt; t.Step(dt); }
                else if (kill > 0f) { kill = Mathf.Max(0f, kill - dt); if (kill == 0f && !back) return true; }
                else { x += from * Creeps * dt; if ((x - home) * from >= 0f) return true; }
                foreach (var a in all) { a.Step(dt); if (!shut && a.Looks(x)) seen += Mathf.Abs(x - a.X) > 6f ? dt * .3f : dt; } if (seen > .35f) return false;
            }
            return false;
        }

        /// The door is open in less than a second. So nobody who is awake may look at it, or be turning round, in the moment it is pushed.
        static bool DoorWatched(CharacterRoot who, List<CharacterRoot> others, float x) => others.Append(who).Any(z => !AlertName(MindOf(z)).Contains("Dormant") && (x - z.CharacterTransform.position.x) * Facing(z) is var d && d > 0f && (z.Pointer == who.Pointer || d < Senses(z).Far + .5f)); // the others only as far as they can see

        static bool chained; static float cameFrom; // straight on from one quiet kill to the next

        /// Those that are left in the room after a quiet kill, the nearest first. Not the one you are about to get yourself.
        static List<CharacterRoot> StillThere(Vector3 p) => Enemies().Select(x => x.Item1).Where(z => !Gone(z) && z.CharacterTransform.position is var q && Mathf.Abs(q.z) < .8f && Mathf.Abs(q.y - p.y) < 1f && Mathf.Abs(q.x - p.x) < 13f && ShutBetween(p, q) == null && Clear(p + Vector3.up * 1.3f, q + Vector3.up * 1.3f) && !(Boss is { } you && Apart(z, you) < 3f && Apart(z, you) < Mathf.Abs(q.x - p.x))).OrderBy(z => Mathf.Abs(z.CharacterTransform.position.x - p.x)).ToList();

        /// One is dead. When the others are still calm and there is time to get behind the next one, straight on to it, and so on after every kill. Else back out of sight first, and the rest from there.
        static bool GoesOn(Vector3 my, float hidden, float now)
        {
            var room = StillThere(my); if (room.Count == 0) return false; float home = float.IsNaN(hidden) ? my.x : hidden; if (room.Any(Stirred)) return false;
            foreach (var z in room)
            {
                var others = room.Where(o => o.Pointer != z.Pointer).ToList(); if (!TimeForIt(z, others, my.x, home, 0f, others.Count > 0, now)) continue;
                var w = ordered; Give(Order.Sneak); target = z; if (w != null && w.Pointer != z.Pointer) ordered = w; chained = true; cameFrom = home; Speak(Talk.GoingIn, 6f);
                FriendMod.Log.Msg($"The next one is still calm, {Mathf.Abs(z.CharacterTransform.position.x - my.x):0.0} m away: straight on to it. {others.Count} more in the room."); return true;
            }
            if (Gone(ordered)) ordered = room[0]; return false;
        }

        /// Two or more in the room: out of sight until all of them look away long enough, then in and at once back out of sight.
        static void SneakAmong(CharacterRoot who, List<CharacterRoot> others, Vector3 my, Vector3 p, float side, float behind, float now)
        {
            if (float.IsNaN(lieLow)) lieLow = my.x; Keys[Sneak] = 1; bool sleeps = AlertName(MindOf(who)).Contains("Dormant"); float from = Mathf.Sign(my.x - p.x), gap = Mathf.Abs(my.x - p.x);
            float opens = ShutBetween(my, p) == null ? 0f : DoorPushed; bool watched = opens > 0f && DoorWatched(who, others, my.x);
            if (!goingIn && !watched && !TimeForIt(who, others, my.x, my.x, opens, true, now))
                foreach (var z in others.Where(z => !Stirred(z)).OrderBy(z => Mathf.Abs(z.CharacterTransform.position.x - my.x)).ToArray()) // the next one in the row first
                    if (TimeForIt(z, others.Where(o => o.Pointer != z.Pointer).Append(who).ToList(), my.x, my.x, opens, true, now)) { ordered = ordered == null ? who : ordered; target = z; goingIn = true; if (opens > 0f) enters = now + 4.5f; lieLow = my.x; Speak(Talk.GoingIn, 10f); FriendMod.Log.Msg("Another one is easier to get: that one first."); return; }
            if (goingIn && gap < 2.6f && (behind > 0f || sleeps) || !watched && TimeForIt(who, others, my.x, goingIn ? lieLow : my.x, opens, !goingIn, now))
            {
                if (!goingIn) { goingIn = true; lieLow = my.x; if (opens > 0f) enters = now + 4.5f; Speak(Talk.GoingIn, 10f); FriendMod.Log.Msg($"All {others.Count + 1} look away: goes in from {gap:0.0} m. {string.Join(" ", others.Append(who).Select(z => $"{z.CharacterTransform.position.x:0.0}{(AlertName(MindOf(z)).Contains("Dormant") ? "z" : Facing(z) > 0f ? ">" : "<")}"))}"); }
                why = "goes in"; quietUntil = now + 2f; if (ShutBetween(my, p) is { } before && Pushes(before, my, now)) return; WalkTo(null, new Vector3(p.x + (sleeps ? from : -side) * 1.15f, p.y, 0f), .15f, .3f, false, true); return;
            }
            if (goingIn) { goingIn = false; enters = 0f; if (!LeapNow) told.Clear(); FriendMod.Log.Msg("One of them turns: back out of sight."); }
            if (now - orderAt > RiskyAfter && !others.Append(who).Any(z => Stirred(z) || !AlertName(MindOf(z)).Contains("Dormant") && !StandsStill(z, now))) { FriendMod.Log.Msg("None of them moves and one looks this way: no quiet kill here."); lowUntil = now + 15f; Speak(ShutBetween(my, p) != null ? Talk.Watched : Talk.Risky, 5f); Give(Order.Follow); return; }
            if (!saidRisky && now - orderAt > RiskyAfter) { saidRisky = true; Speak(Talk.Risky); } else if (!saidRisky) Speak(Talk.Waiting, 25f);
            LieLow(who, others, my, now);
        }

        /// A door they opened that leads out of the room: the best place to hide is behind it, shut.
        static DoorBehind WayOut(Vector3 my, float from, float away) => !Set.CloseDoors.Value ? null : doorsHere.Where(d => d.It.m_model != null && (d.Open ? d.Ours : d.Through && !(d.It.m_unlockModule is { } u && u.IsLocked(root))) && LevelWith(my, d) && (d.At.x - from) * away > 0f && (my.x - d.At.x) * away < 3f && (d.At.x - my.x) * away < 9f).OrderBy(d => Mathf.Abs(d.At.x - from)).FirstOrDefault();

        /// The door they came in by is shut: open it, crouched, and out. Not when the zombie would be right there by then. False: the door is open, or it is outside already, or there is no time for it.
        static bool LeavesBy(DoorBehind d, Vector3 my, float away, CharacterRoot who, Vector3 p, float now)
        {
            if (d.Open || SideOf(my, d) == away) return false; float off = Mathf.Abs(my.x - d.At.x), t = off / Creeps + DoorPushed + 1.8f / Creeps;
            if (leavesBy != d.It.Pointer && Mathf.Abs(p.x - d.At.x) - (Facing(who) == Mathf.Sign(my.x - p.x) ? PaceOf(who) * t : 0f) < 3f) return false;
            if (leavesBy != d.It.Pointer) { leavesBy = d.It.Pointer; FriendMod.Log.Msg($"Goes out through the door at {At(d.At)}, {off:0.0} m, the zombie is {Mathf.Abs(p.x - d.At.x):0.0} m away from it."); }
            why = "goes out through the door"; if (off < 1.1f && Pushes(d, my, now)) return true; if (off < 1.1f) return false; WalkTo(null, new Vector3(d.At.x - away * .7f, my.y, 0f), .25f, .3f, false, true); return true;
        }
        static IntPtr leavesBy;

        /// Awake, near enough to see it, and turned to this place.
        static bool LooksAt(CharacterRoot z, float x) => !Gone(z) && !AlertName(MindOf(z)).Contains("Dormant") && (x - z.CharacterTransform.position.x) * Facing(z) is var d && d > -.2f && d < Senses(z).Far + 1f;

        /// Stays where none of them can see it, crouched.
        static void LieLow(CharacterRoot who, List<CharacterRoot> others, Vector3 my, float now)
        {
            Keys[Sneak] = 1; var all = others.Append(who).ToList(); CharacterRoot near = null; float least = 99f; foreach (var o in all) if (Stirred(o) && Apart(my, o.CharacterTransform.position) is var d && d < least) { least = d; near = o; }
            if (near != null && least < 3f && ShutBetween(my, near.CharacterTransform.position) == null && (my.x - near.CharacterTransform.position.x) * Facing(near) > 0f) { Speak(Talk.Seen); Give(Order.Attack); target = near; return; } // it has come right up to us
            if (near != null && now - stirredAt > 60f) { Speak(Talk.Risky); Give(Order.Follow); return; }
            var p = who.CharacterTransform.position; float away = Mathf.Sign(my.x - p.x), goal = my.x; var door = ShutBetween(my, p);
            if (door != null && (near == null || Peeking && all.Any(z => LooksAt(z, door.At.x)))) { LeanOn(door, my); why = "looks through the door"; return; } if (door != null) { peekAgain = now + 3f; goal = door.At.x + away * .95f; }
            else if (WayOut(my, p.x, away) is { } exit && (exit.Open || LeavesBy(exit, my, away, who, p, now))) { if (!exit.Open) return; if (SideOf(my, exit) == away && CloseDoor(my, Boss?.CharacterTransform.position ?? my, true, now, true)) return; goal = exit.At.x + away * DoorSpace; }
            else foreach (var o in all)
            {
                var a = Foresee(o, my.x, now); if ((my.x - a.X) * away <= 0f || a.Sees < 0f || a.Stands && a.Side != away && near == null) continue; float end = a.Stands ? a.X : away > 0f ? a.Right : a.Left, safe = end + away * (a.Sees + .7f); if ((safe - goal) * away > 0f) goal = safe;
            }
            float off = (goal - my.x) * away; bool walk = Mathf.Abs(off) > (backing ? .15f : .6f) && FreeTo(my, Mathf.Sign(goal - my.x), who); backing = walk; if (!walk) { StopWalking(); Keys[Sneak] = 1; why = near != null ? "waits until it is calm" : "waits until all look away"; return; }
            why = "gets out of sight"; WalkTo(null, new Vector3(goal, my.y, 0f), .15f, .3f, false, true);
        }

        // ---------- the game's own finishing moves ----------

        /// The kinds of finishing move this thing starts: on the ground, from behind, or a staggered one.
        static List<string> Finishes(Interactable it)
        {
            var o = new List<string>(); if (it?.m_states == null) return o;
            foreach (var st in it.m_states) foreach (var m in st?.m_modeBehaviourSets ?? new(0)) foreach (var r in m?.m_responses ?? new(0)) if (r?.TryCast<InitiateExecuteResponseBehaviour>() is { } x && x.m_data?.m_executionType is { } t) o.Add(t.name);
            return o;
        }

        /// Would the game show the button for it to this person now?
        static bool Offered(Interactable it, CharacterRoot by)
        {
            if (it?.m_activeState == null || it.m_unlockModule is { } u && u.IsLocked(by)) return false;
            var c = new Il2CppDRS.Utils.ContextData.ContextData(); it.PopulateContextData(c, by, new(0)); return it.m_activeState.CanInteract(c);
        }

    }
}
