using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Response;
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
            internal bool Lost; internal int Way; internal float Left = float.NaN, Right = float.NaN, TurnedAt = -99f; internal float At(float side) => side > 0f ? Right : Left; }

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
                if (!InView(r)) { if (rounds.TryGetValue(r.Pointer, out var gone)) gone.Lost = true; continue; }
                var w = RoundOf(r); if (!w.Walks) continue; if (!rounds.TryGetValue(r.Pointer, out var k)) { rounds[r.Pointer] = new Ends { Way = w.Way }; continue; }
                if (k.Lost) { k.Lost = false; k.Way = w.Way; continue; } // it may have turned meanwhile, nobody saw where
                var at = r.CharacterTransform.position; float x = at.x;
                // It has walked past the old end, or the door that ended its walk is open now: the end is not known any more.
                if (x > k.Right + .5f || Opened(k.Right, at)) k.Right = k.RightOld = float.NaN; if (x < k.Left - .5f || Opened(k.Left, at)) k.Left = k.LeftOld = float.NaN;
                if (!float.IsNaN(k.Right) && ShutBetween(at, new Vector3(k.Right, at.y, 0f)) != null) k.Right = k.RightOld = float.NaN; if (!float.IsNaN(k.Left) && ShutBetween(at, new Vector3(k.Left, at.y, 0f)) != null) k.Left = k.LeftOld = float.NaN; // a door is shut now that was open
                if (w.Way == k.Way) continue; if (AlertName(e).Contains("Unalert")) { if (k.Way > 0) { k.RightOld = k.Right; k.Right = x; } else { k.LeftOld = k.Left; k.Left = x; } } k.Way = w.Way; k.TurnedAt = now;
            }
        }

        static bool Opened(float end, Vector3 on) => !float.IsNaN(end) && doorsHere.Any(d => d.It.m_model != null && d.Look.IsDoorOpen && LevelWith(on, d) && Mathf.Abs(d.At.x - end) < 1.6f);

        const float Creeps = 1.5f, Shuffles = .7f, Turning = 1.2f, DoorTakes = 3.6f; // metres per second of the follower and of a zombie, seconds to turn round, seconds for a door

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
        static bool LooksThrough(DoorBehind d, List<CharacterRoot> there, Vector3 my, float now)
        {
            if (now < enters) return true; Keys[Sneak] = 1; float side = SideOf(my, d), off = Mathf.Abs(my.x - d.At.x); bool looks = Peeking && d.Look.IsPeeking;
            // One that comes up to the door and really notices the gap: let go of it for a moment, so that it falls shut. No step back: who is right behind the door when it turns round has the shortest way.
            if (looks && there.Any(z => InView(z) && !AlertName(MindOf(z)).Contains("Dormant") && Mathf.Abs(z.CharacterTransform.position.x - d.At.x) < 3f && Facing(z) == side && Senses(z).Noticed > Notices)) { if (now >= peekAgain) FriendMod.Log.Msg("Lets go of the door, it has nearly been noticed."); peekAgain = now + 1f; }
            if (now < peekAgain) { why = "keeps still at the door"; StopWalking(); Keys[Sneak] = 1; return false; }
            if (looks)
            {
                if (peekSince == 0f) peekSince = now; LeanOn(d, my); why = "looks through the door"; if (peeked == d.It.Pointer && peekedFor == orderAt) return true; // it knows the room already
                if (now - peekSince < .6f) return false; peeked = d.It.Pointer; peekedFor = orderAt; FriendMod.Log.Msg($"Looks through the door at {At(d.At)}."); return true;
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

        const float Notices = 8f; static IntPtr peeked; static float peekedFor = -1f;

        static bool Peeks() => StateName().Contains("DoorPeeking");

        /// Seconds until it faces this way again, while it looks away. Below 0: not known yet.
        static float LooksAwayFor(CharacterRoot r, float x, float side, float now)
        {
            if (!rounds.TryGetValue(r.Pointer, out var k)) return -1f; if (RoundOf(r).Way != (side > 0f ? 1 : -1)) return Mathf.Max(0f, Turning - (now - k.TurnedAt)); // it has begun to turn
            float end = k.At(side); if (float.IsNaN(end)) return -1f; float left = Mathf.Max(0f, (end - x) * side); return left / .85f + (left > .4f ? .5f : 0f) + Turning;
        }

        /// Quietly from behind to one that walks up and down: out of its sight until it has turned its back, and then only when there is time to get there.
        static void SneakBehindWalker(CharacterRoot who, Vector3 my, Vector3 p, float side, float behind, float sees, float noticed, float now)
        {
            var door = ShutBetween(my, p); rounds.TryGetValue(who.Pointer, out var k); float away = Mathf.Sign(my.x - p.x), here = k?.At(away) ?? float.NaN, there = k?.At(-away) ?? float.NaN; Keys[Sneak] = 1;
            float room = float.IsNaN(here) || float.IsNaN(there) ? 99f : Mathf.Abs(here - there);
            if (behind > 0f)
            {
                float left = LooksAwayFor(who, p.x, side, now), gap = Mathf.Max(0f, behind - StabReach + .1f), path = float.IsNaN(there) ? 0f : Mathf.Abs(there - p.x), t = gap / (Creeps - Shuffles); if (t * Shuffles > path) t = (gap + path) / Creeps; if (door != null) t += DoorTakes;
                bool turned = door != null && k != null && left > Turning && now - k.TurnedAt < 1f; // it has just turned its back: now is the most time there will ever be
                bool go = turned || (left < 0f ? behind < (stepping ? 8f : 4f) || now - orderAt > 25f : t < left + (stepping ? .6f : 0f) || now - orderAt > 60f);
                if (go && !stepping && gap > 1f) Speak(Talk.GoingIn, 10f); if (!go && door == null && left > 0f && gap < 2.5f && gap / 4f + .15f < left && !Hush(who)) { stepping = true; why = "dashes"; WalkTo(null, new Vector3(p.x - side * 1f, p.y, 0f), .15f, .3f, true, false); return; }
                
                if (door != null && now < enters) go = true; // the door is on its way
                if (go) { if (door != null && now >= enters) enters = now + 4.5f; stepping = true; why = "sneaks up"; quietUntil = now + 2f; if (door != null && Pushes(door, my, now)) return; WalkTo(null, new Vector3(p.x - side * 1.15f, p.y, 0f), .15f, .3f, false, true); return; }
            }
            else if (door == null && behind > -3.5f && !Hush(who) || noticed > 14f) { Give(Order.Attack); target = who; return; } // too late: strike first
            stepping = false; if (door != null) { enters = 0f; LeanOn(door, my); why = "looks through the door"; Speak(Talk.Waiting, 25f); return; }
            // It comes back this way: behind the door that led in, and shut it.
            if (behind <= 0f && WayOut(my, p.x, away) is { } exit)
            {
                if (SideOf(my, exit) == away && CloseDoor(my, Boss?.CharacterTransform.position ?? my, true, now, true)) return;
                float back = exit.At.x + away * DoorSpace; if ((back - my.x) * away > .3f && FreeTo(my, away, who)) { backing = true; why = "gets out of sight"; WalkTo(null, new Vector3(back, my.y, 0f), .15f, .3f, false, true); return; }
            }
            // Wait where it will not see anybody when it comes back: behind the door, or further from the end of its walk than it can see. With a short walk a bit closer, else there is never enough time.
            float safe = sees + .7f; if (room < 90f && (safe - StabReach + room) / Creeps > room / .85f + .5f + Turning) safe = Mathf.Max(5f, sees - .8f);
            float goal = (float.IsNaN(here) ? p.x : here) + away * safe, off = (goal - my.x) * away; // more than 0: further back
            bool walk = off > (backing ? .15f : .6f) || off < (backing ? -.15f : -1f);
            if (off < 0f && behind <= 0f && Mathf.Abs(my.x - p.x) < sees + 4f) walk = false; // it looks this way: never towards it
            if (walk && off > 0f)
            {
                walk = FreeTo(my, away, who);
            }
            backing = walk; if (!walk) { StopWalking(); Keys[Sneak] = 1; why = "waits until it turns round"; Speak(Talk.Waiting, 25f); return; }
            why = off > 0f ? "backs away" : "comes closer"; WalkTo(null, new Vector3(goal, my.y, 0f), .15f, .3f, false, true);
        }

        // ---------- several in the same room ----------

        const float KillTakes = 3.5f, RiskyAfter = 30f;

        /// Everybody else who is awake in the same room, and who sleeps on the way there: nobody gets past it without waking it, so it comes first.
        static List<CharacterRoot> Others(CharacterRoot who, Vector3 p) => Enemies().Where(x => x.Item1.Pointer != who.Pointer && !Gone(x.Item1) && x.Item1.CharacterTransform.position is var q && (!AlertName(x.Item2).Contains("Dormant") || (q.x - root.CharacterTransform.position.x) * (q.x - p.x) < 0f) && Mathf.Abs(q.y - p.y) < 1f && Mathf.Abs(q.x - p.x) < 13f && ShutBetween(p, q) == null && Clear(p + Vector3.up * 1.3f, q + Vector3.up * 1.3f)).Select(x => x.Item1).ToList();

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
            if (w.Way != (side > 0f ? 1 : -1)) a.Rest = Mathf.Max(.05f, Turning - (now - (k?.TurnedAt ?? now))); return a;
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

        static bool chained; static float cameFrom; // straight on from one quiet kill to the next

        /// Those that are left in the room after a quiet kill, the nearest first. Not the one you are about to get yourself.
        static List<CharacterRoot> StillThere(Vector3 p) => Enemies().Select(x => x.Item1).Where(z => !Gone(z) && z.CharacterTransform.position is var q && Mathf.Abs(q.y - p.y) < 1f && Mathf.Abs(q.x - p.x) < 13f && ShutBetween(p, q) == null && Clear(p + Vector3.up * 1.3f, q + Vector3.up * 1.3f) && !(Boss is { } you && Apart(z, you) < 3f && Apart(z, you) < Mathf.Abs(q.x - p.x))).OrderBy(z => Mathf.Abs(z.CharacterTransform.position.x - p.x)).ToList();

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
            float opens = ShutBetween(my, p) == null ? 0f : DoorTakes;
            if (!goingIn && !TimeForIt(who, others, my.x, my.x, opens, true, now))
                foreach (var z in others.Where(z => !Stirred(z)).OrderBy(z => Mathf.Abs(z.CharacterTransform.position.x - my.x)).ToArray()) // the next one in the row first
                    if (TimeForIt(z, others.Where(o => o.Pointer != z.Pointer).Append(who).ToList(), my.x, my.x, opens, true, now)) { ordered = ordered == null ? who : ordered; target = z; goingIn = true; if (opens > 0f) enters = now + 4.5f; lieLow = my.x; Speak(Talk.GoingIn, 10f); FriendMod.Log.Msg("Another one is easier to get: that one first."); return; }
            if (goingIn && gap < 2.6f && (behind > 0f || sleeps) || TimeForIt(who, others, my.x, goingIn ? lieLow : my.x, opens, !goingIn, now))
            {
                if (!goingIn) { goingIn = true; lieLow = my.x; if (opens > 0f) enters = now + 4.5f; Speak(Talk.GoingIn, 10f); FriendMod.Log.Msg($"All {others.Count + 1} look away: goes in from {gap:0.0} m."); }
                why = "goes in"; quietUntil = now + 2f; if (ShutBetween(my, p) is { } before && Pushes(before, my, now)) return; WalkTo(null, new Vector3(p.x + (sleeps ? from : -side) * 1.15f, p.y, 0f), .15f, .3f, false, true); return;
            }
            if (goingIn) { goingIn = false; enters = 0f; FriendMod.Log.Msg("One of them turns: back out of sight."); }
            if (now - orderAt > RiskyAfter && !others.Append(who).Any(z => Stirred(z) || !AlertName(MindOf(z)).Contains("Dormant") && !StandsStill(z, now))) { FriendMod.Log.Msg("None of them moves and one looks this way: no quiet kill here."); Speak(ShutBetween(my, p) != null ? Talk.Watched : Talk.Risky, 5f); Give(Order.Follow); return; }
            if (!saidRisky && now - orderAt > RiskyAfter) { saidRisky = true; Speak(Talk.Risky); } else if (!saidRisky) Speak(Talk.Waiting, 25f);
            LieLow(who, others, my, now);
        }

        /// A door they opened that leads out of the room: the best place to hide is behind it, shut.
        static DoorBehind WayOut(Vector3 my, float from, float away) => !Set.CloseDoors.Value ? null : doorsHere.Where(d => d.Open && d.Ours && LevelWith(my, d) && (d.At.x - from) * away > 0f && (my.x - d.At.x) * away < 3f && (d.At.x - my.x) * away < 9f).OrderBy(d => Mathf.Abs(d.At.x - from)).FirstOrDefault();

        /// Stays where none of them can see it, crouched.
        static void LieLow(CharacterRoot who, List<CharacterRoot> others, Vector3 my, float now)
        {
            Keys[Sneak] = 1; var all = others.Append(who).ToList(); CharacterRoot near = null; float least = 99f; foreach (var o in all) if (Stirred(o) && Apart(my, o.CharacterTransform.position) is var d && d < least) { least = d; near = o; }
            if (near != null && least < 3f && ShutBetween(my, near.CharacterTransform.position) == null && (my.x - near.CharacterTransform.position.x) * Facing(near) > 0f) { Speak(Talk.Seen); Give(Order.Attack); target = near; return; } // it has come right up to us
            if (near != null && now - stirredAt > 60f) { Speak(Talk.Risky); Give(Order.Follow); return; }
            var p = who.CharacterTransform.position; float away = Mathf.Sign(my.x - p.x), goal = my.x; var door = ShutBetween(my, p);
            if (door != null && near == null) { LeanOn(door, my); why = "looks through the door"; return; } if (door != null) { peekAgain = now + 3f; goal = door.At.x + away * .95f; }
            else if (WayOut(my, p.x, away) is { } exit) { if (SideOf(my, exit) == away && CloseDoor(my, Boss?.CharacterTransform.position ?? my, true, now, true)) return; goal = exit.At.x + away * DoorSpace; }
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
