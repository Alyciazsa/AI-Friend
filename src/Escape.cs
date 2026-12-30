using Il2CppDRS.Database.Character.Equipment.Weaponry;
// AI Friend: Escape.cs. Dodge and shove, with the same buttons as you.
using System;
using System.Linq;
using System.Text;
using Il2CppDRS.Database.Damage;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.States.ConcreteStates;
using Il2CppDRS.Game.Character.States.ConcreteStates.Dodge;
using Il2CppDRS.Game.Character.Systems.Dodge;
using Il2CppDRS.Game.Character.Systems.ShoveSystem;
using UnityEngine;

namespace ITDFriend
{
    static unsafe partial class Friend
    {
        const int DodgeKey = 0x11;
        static int outWay; static float outUntil, dodgedAt = -9f, dodgeFrom, tryUntil; static bool outRuns, backStep;

        /// The dodge of the computer's people is short and pushes nobody. The follower gets the one of a survivor you play.
        static void DodgeLikeYou(CharacterRoot you)
        {
            CharacterDodgeSystem from = null, to = null; CharacterDodgeDamagingSystem push = null;
            foreach (var x in you.m_systemsList) from ??= x?.TryCast<CharacterDodgeSystem>();
            foreach (var x in root.m_systemsList) { to ??= x?.TryCast<CharacterDodgeSystem>(); push ??= x?.TryCast<CharacterDodgeDamagingSystem>(); }
            if (from?.m_data is not { } data || to == null) return;
            to.m_data = data; if (push != null) { push.m_data = data; push.InternalInitialize(); }
            foreach (var kv in root.m_stateMachine.m_states) if (kv.Value?.TryCast<DodgeState>() is { } d) { d.m_dodgeData = data; FriendMod.Log.Msg("Dodges like a survivor."); }
        }

        /// Presses the dodge button like you: away from a zombie that is about to hit, and with zombies on both sides through the side with fewer of them, where it pushes the first one back.
        static bool GetsOut(Vector3 my, Vector3 you, string state, float now)
        {
            if (now < fleeUntil)
            {
                if ((my.x - fleeTo.x) * fleeSide > -.35f && state.Contains("Grounded") || order == Order.Follow && Mathf.Abs(my.y - fleeTo.y) > 2f) { fleeUntil = 0f; StopWalking(); FriendMod.Log.Msg($"Is over it, at {At(my)}."); }
                else { Keys[DodgeKey] = 0; why = "climbs over to get away"; WalkTo(null, fleeTo, .2f, .3f, true, false); if (noWaySince > 0f && now - noWaySince > .6f) fleeUntil = 0f; return true; }
            }
            Keys[DodgeKey] = 0; if (!state.Contains("Grounded") || state.Contains("HitReaction") || brickAt != null && outUntil < now) { if (outUntil < now) return false; }
            int left = 0, right = 0, close = 0; float hitIn = 9f, bigFar = 2.2f; CharacterRoot big = null; float nearL = 9f, nearR = 9f, lastL = 0f, lastR = 0f; CharacterRoot hits = null;
            // A zombie that has you in its hands is not after the follower: no resting and no running from that one, it stands with its back turned.
            bool OnYou(Vector3 p) => Mathf.Abs(p.y - you.y) < 1f && Mathf.Abs(p.x - you.x) is < 1.5f and var a && a < Mathf.Abs(p.x - my.x) && Mathf.Abs(p.x - my.x) > 1.3f;
            // Whoever runs past you with zombies behind it leaves them to you.
            bool YouThere(int to, float within) => Mathf.Abs(my.y - you.y) < 1.5f && (you.x - my.x) * to is > .2f and var a && a < within;
            float chase = 9f;
            foreach (var (r, e) in Enemies())
            {
                var p = r.CharacterTransform.position; float d = p.x - my.x, far = Mathf.Abs(d); if (Mathf.Abs(p.y - my.y) > 1f || Mathf.Abs(p.z - my.z) > 1f || far > 3.5f || !Awake(e) || LiesDown(r)) continue;
                if (d < 0f) { left++; nearL = Mathf.Min(nearL, far); } else { right++; nearR = Mathf.Min(nearR, far); }
                if (!OnYou(p)) chase = Mathf.Min(chase, far);
                if (far < 2f) close++; if (d < 0f) lastL = Mathf.Max(lastL, far); else lastR = Mathf.Max(lastR, far);
                if (far < bigFar && Shrugs(r)) { bigFar = far; big = r; }
                if (far < 1.9f && Facing(r) * d < 0f && HitIn(r, now) is var t && t < hitIn) { hitIn = t; hits = r; }
            }
            bool Past(int to) => (to < 0 ? lastL : lastR) < 2.4f && RoomTo(my, to) >= 3f; // all of them close together, and free floor behind them
            bool breath = (status?.m_model.m_stamina.Value ?? 0f) >= (status?.m_data.m_staminaData.m_dodgeStaminaCost ?? 50f);
            if (now < outUntil)
            {
                StopWalking(); if (outRuns || !backStep) holdAxis = outWay; else holdStill = true; Keys[Sneak] = 0; Keys[Sprint] = (byte)(outRuns ? 1 : 0); why = outRuns ? "gets out between them" : "dodges";
                if (state.EndsWith("Dodge")) { tryUntil = 0f; return true; }
                // The game takes no dodge out of a swing. A step breaks the end of a swing off, like for you, and then the button works.
                if (now < tryUntil) { if (state.Contains("Melee")) { holdStill = false; holdAxis = outRuns ? outWay : Facing(root) < 0f ? -.1f : .1f; } else Keys[DodgeKey] = 1; return true; }
                if (tryUntil > 0f) { tryUntil = 0f; dodgedAt = now - .9f; if (!outRuns) { outUntil = 0f; FriendMod.Log.Msg($"The dodge did not come, {state}."); return false; } }
                float ahead = outWay < 0 ? nearL : nearR; if (outRuns && !state.Contains("MeleeWindUp") && !state.Contains("MeleeDamaging") && ahead < 1.3f && breath && now - dodgedAt > .8f) Dodge(now, my);
                bool chased = outGang && chase < 3.4f; // out of a gang: a few metres on, so that they come one after the other and the breath is back
                if (outRuns && (outWay < 0 ? left : right) == 0 && now - dodgedAt > .5f && !chased || !outRuns && now - dodgedAt > .45f || RoomTo(my, outWay) < .4f) { outUntil = 0f; holdAxis = 0f; return false; }
                return true;
            }
            // One in heavy armour or three and more in front, and too tired to dodge: a few steps back, out of its reach, and face it until the breath is back. No running off, however hurt they are, and with a wall behind them they fight.
            bool swings = state.Contains("MeleeWindUp") || state.Contains("MeleeDamaging"); float stamina = status?.m_model.m_stamina.Value ?? 0f;
            CharacterRoot near = null; float off = 9f; bool many = left + right >= 3; float strike = Enemies().Count(z => Shrugs(z.Item1) && Awake(z.Item2) && Apart(z.Item1.CharacterTransform.position, my) < 3.5f) > 1 ? .45f : 1.4f; /* after a dodge the zombie is open: strike, then step back. With a second big one there it would only be hit by that */ foreach (var (r, e) in Enemies()) if ((Shrugs(r) || (many || catches) && !LiesDown(r)) && Awake(e) && r.CharacterTransform.position is var q && Mathf.Abs(q.y - my.y) < 1.5f && Mathf.Abs(q.x - my.x) < off && !OnYou(q)) { off = Mathf.Abs(q.x - my.x); near = r; }
            bool tired = near != null && (off < 3.5f || catches) && stamina < (catches ? 75f : 50f);
            if (tired && !catches && now - dodgedAt > strike) FriendMod.Log.Msg($"Steps back at {At(my)}, breath {stamina:0}, {off:0.0} m away.");
            if (!tired) { if (catches) { FriendMod.Log.Msg($"Goes on at {At(my)}, breath {stamina:0}, {off:0.0} m away."); bigWaits = now; } catches = false; } else if (now - dodgedAt > strike) catches = true;
            if (catches && !swings && now >= corneredUntil)
            {
                int way = near.CharacterTransform.position.x > my.x ? -1 : 1; bool yours = YouThere(way, 1.3f), free = (way < 0 ? left : right) == 0 && RoomTo(my, way) >= .8f && !yours; // back to your side, not past you
                if (off < 2.6f) stepsOff = true; else if (off > 3.8f) stepsOff = false;
                if (stepsOff && free) { StopWalking(); holdAxis = way; Keys[Sneak] = 0; Keys[Sprint] = (byte)(off < 2f && stamina > 5f ? 1 : 0); why = "steps back"; return true; }
                if (off > 2.2f) { StopWalking(); Keys[Sneak] = 0; if (Facing(root) * way > 0f) holdAxis = -way * .1f; else holdStill = true; why = "catches its breath"; return true; }
                if (!yours && OverIt(my, way, now)) return true;
                corneredUntil = now + 4f; stepsOff = false; FriendMod.Log.Msg(yours ? $"You are right behind it at {At(my)}: fights." : $"No room behind at {At(my)}: fights.");
            }
            // A swing carries them more than a metre forward. With the edge of a gap right behind the zombie that ends in the hole: a few steps back first, it follows.
            if (left + right > 0 && !swings && (hits == null || hitIn > DodgeEarly) && now >= drawAgain)
            {
                int to = nearL < nearR ? -1 : 1; bool brink = gaps.Any(g => g.Way == to && Mathf.Abs(g.From.y - my.y) < .8f && (g.From.x - my.x) * to is > -.4f and < 1.7f);
                if (brink && (to < 0 ? right : left) == 0 && RoomTo(my, -to) >= 1f)
                {
                    if (drawSince == 0f) { drawSince = now; FriendMod.Log.Msg($"Draws it away from the edge at {At(my)}."); }
                    if (now - drawSince < 3f) { StopWalking(); holdAxis = -to; Keys[Sneak] = 0; why = "draws it away from the edge"; return true; }
                    drawAgain = now + 4f;
                }
                drawSince = 0f;
            }
            if (big == null && StrikesFirst(my, state, now, hits != null && hitIn <= DodgeEarly)) return true;
            if (now - dodgedAt < 1.2f || !breath || state.Contains("MeleeDamaging") || state.Contains("MeleeWindUp")) return false; // a swing that has begun can't be broken off, not by you either
            if (left > 0 && right > 0 && Mathf.Min(nearL, nearR) < 2.4f && Mathf.Max(nearL, nearR) < 3.5f)
            {
                int crowdL = left, crowdR = right; foreach (var (z, e) in Enemies()) if (z.CharacterTransform.position is var q && Mathf.Abs(q.y - my.y) < 1.5f && Mathf.Abs(q.x - my.x) is < 8f && (Mathf.Abs(q.x - my.x) > 3.5f || !Awake(e)) && AlertName(e) is var n && !n.Contains("Dormant") && !LiesDown(z)) { if (q.x < my.x) crowdL++; else crowdR++; } // the ones coming up behind count too, and those that have not noticed anything yet
                if (YouThere(-1, 5f)) crowdL += 2; if (YouThere(1, 5f)) crowdR += 2;
                int way = crowdL < crowdR ? -1 : crowdR < crowdL ? 1 : you.x < my.x ? -1 : 1; if (RoomTo(my, way) < 2.5f) way = -way; if (RoomTo(my, way) < 2.5f) return false;
                outWay = way; outRuns = true; outGang = crowdL + crowdR >= 4; outUntil = now + (outGang ? 4f : 2.5f); FriendMod.Log.Msg($"Zombies on both sides, {crowdL} left and {crowdR} right: gets out to the {(way < 0 ? "left" : "right")}."); return true;
            }
            // Just hit, and two or more stand right in front: the next arm is on its way. Trading blows with all of them costs more than it gives, so out of their reach first.
            if (close >= 2 && now - hitAt < .9f && !state.Contains("Melee") && (left == 0 || right == 0))
            {
                int way = left > 0 ? 1 : -1;
                if (RoomTo(my, way) >= 2f) { outWay = way; outRuns = false; outUntil = now + .6f; backStep = Facing(root) * way < 0f; StopWalking(); holdStill = backStep; FriendMod.Log.Msg($"Hit, and {close} stand close: away from them."); Dodge(now, my); return true; }
            }
            if (HitIn(root, now) < 9f) mySwing = Swing(root);
            // One in heavy armour does not reel from a swing and hits right through it. So: let it hit, dodge that, and strike while it is not ready again.
            if (big != null)
            {
                if (big.Pointer != bigOne) { bigOne = big.Pointer; bigWaits = now; bigHit = -9f; }
                if (Moves(big).Contains("MeleeDamaging")) { bigHit = now; bigWaits = now; }
                if (now - bigWaits > 3f) { bigHit = now; bigWaits = now; } // it does not come: strike first
                if (hits == null && now - bigHit > .9f && !state.Contains("Melee")) { StopWalking(); holdStill = true; Keys[Sneak] = 0; why = "waits for its hit"; return true; }
            }
            // it lifts its arm and would hit before a swing of the follower lands: no swing now, watch the arm and dodge
            if (hits != null && hitIn > DodgeEarly && !state.Contains("Melee") && hitIn < mySwing + .1f && (RoomTo(my, hits.CharacterTransform.position.x > my.x ? -1 : 1) >= 2f || Past(hits.CharacterTransform.position.x > my.x ? 1 : -1))) { StopWalking(); holdStill = true; Keys[Sneak] = 0; why = "watches its arm"; return true; }
            if (hits != null && hitIn <= DodgeEarly && HitIn(root, now) > hitIn) // its own hit lands first: the zombie reels from it
            {
                int way = hits.CharacterTransform.position.x > my.x ? -1 : 1; if ((way < 0 ? left : right) > 0) return false;
                if (RoomTo(my, way) < 2f) // the wall is behind them: through under its arm to the empty side, that hit can't hurt them during the dodge
                {
                    if (!Past(-way)) return OverIt(my, way, now); outWay = -way; outRuns = true; outGang = left + right >= 4; backStep = false; outUntil = now + (outGang ? 3.5f : 2f); corneredUntil = 0f; stepsOff = false;
                    FriendMod.Log.Msg($"A wall behind at {At(my)}: dodges past {close} to the {(outWay < 0 ? "left" : "right")}, hit in {hitIn:0.00} s."); Dodge(now, my); return true;
                }
                outWay = way; outRuns = false; outUntil = now + .6f; backStep = Facing(root) * way < 0f; StopWalking(); holdStill = backStep; // the button alone steps back from what it faces; with a direction it would turn round first
                FriendMod.Log.Msg($"A hit lands in {hitIn:0.00} of {Swing(hits):0.00} s, own swing {mySwing:0.00} s, {close} close, {state}."); Dodge(now, my); return true;
            }
            return false;
        }
        /// The game's brain walks up until it touches the zombie, whatever is in its hand. A player with a halberd swings while the zombie is still on its way.
        /// So: strike when the zombie will be in reach of this weapon at the moment the blow lands. From close by the brain fights on.
        static bool StrikesFirst(Vector3 my, string state, float now, bool dodge)
        {
            if (now < strikeUntil)
            {
                StopWalking(); Keys[Sneak] = 0; bool swing = state.Contains("MeleeWindUp") || state.Contains("MeleeDamaging"); strikeSeen |= swing; Keys[MeleeKey] = (byte)(!strikeSeen && now - strikeAt < .12f ? 1 : 0); why = "strikes from afar";
                if (strikeSeen && !swing || !strikeSeen && now - strikeAt > .3f) { strikeUntil = 0f; Keys[MeleeKey] = 0; return false; }
                return true;
            }
            CharacterRoot at = null; float best = 4f;
            foreach (var (r, e) in Enemies()) { var q = r.CharacterTransform.position; float d = (q.x - my.x) * Facing(root); if (d > 0f && d < best && Mathf.Abs(q.y - my.y) < .8f && Mathf.Abs(q.z - my.z) < .8f && Awake(e) && !LiesDown(r)) { best = d; at = r; } }
            float x = at?.CharacterTransform.position.x ?? 0f; if (at == null || at.Pointer != nearsWho || now - nearsAt > .3f) nears = 0f; else if (now > nearsAt) nears = Mathf.Lerp(nears, (nearsX - x) * Facing(root) / (now - nearsAt), .3f); // only its own speed: they stand still for the swing
            nearsWho = at?.Pointer ?? IntPtr.Zero; nearsAt = now; nearsX = x;
            if (at == null || dodge || !fighting || !state.Contains("Standing") && !state.Contains("Speeding") || now - strikeAt < .5f || best < .95f || Shrugs(at) || ShutBetween(my, at.CharacterTransform.position) != null) return false;
            var (far, lands) = InHandReach(); if (far == 0f || best - Mathf.Clamp(nears, 0f, 5f) * lands > far + .25f) return false;
            strikeAt = now; strikeUntil = now + 1.2f; strikeSeen = false; StopWalking(); Keys[MeleeKey] = 1; why = "strikes from afar";
            return true;
        }
        static float strikeAt, strikeUntil, nears, nearsAt, nearsX; static bool strikeSeen; static IntPtr nearsWho;

        /// How far the first swing of the weapon in its hand reaches, and after how long it lands.
        static (float Far, float Lands) InHandReach()
        {
            WeaponDefinition held = null; foreach (var s in Stacks(Bag)) if (Weapon(s) is { } w && InHand(w)) { held = WeaponNamed(w.m_equipmentId); break; }
            if (held == null) return (0f, 0f); if (held.Pointer != reachOf) { reachOf = held.Pointer; reachIs = FirstSwing(held); } return reachIs;
        }
        static IntPtr reachOf; static (float, float) reachIs;
        static float drawSince, drawAgain; static bool outGang, catches, stepsOff; static float mySwing = .4f, bigHit, bigWaits, corneredUntil; static IntPtr bigOne;
        /// In heavy armour: many times the health of the others.
        static bool Shrugs(CharacterRoot r) => (r.m_model?.m_health?.MaxValue ?? 0f) >= 300f;
        static float Swing(CharacterRoot r) => r.m_stateMachine?.m_activeLeafState?.TryCast<EmptyTimedState>()?.m_duration ?? .4f;
        const float DodgeEarly = .3f; // the dodge protects from its start on, for 0.6 seconds: pressed when the arm goes up it covers the whole hit

        /// Seconds until the hit it winds up for lands, 9 when it does not hit.
        static float HitIn(CharacterRoot r, float now)
        {
            if (!Moves(r).Contains("MeleeWindUp") || r.m_stateMachine?.m_activeLeafState?.TryCast<EmptyTimedState>() is not { } s) return 9f;
            return Mathf.Max(0f, s.m_startTime + s.m_duration - now);
        }

        static void Dodge(float now, Vector3 my) { dodgedAt = now; dodgeFrom = my.x; tryUntil = now + .2f; if (!StateName().Contains("Melee")) Keys[DodgeKey] = 1; FriendMod.Log.Msg($"Dodges to the {(outWay < 0 ? "left" : "right")} at {At(my)}, breath {status?.m_model.m_stamina.Value:0}."); }

        static Vector3 fleeTo; static float fleeUntil, fleeLook; static int fleeSide;
        /// Something is in the way behind them. A dead end, or a thing the game's own way leads over (a table, a window, a door, a ledge)? Then over it, to the other side.
        static bool OverIt(Vector3 my, int way, float now)
        {
            if (now < fleeLook) return false; fleeLook = now + .7f; ReadWays();
            for (float d = RoomTo(my, way) + 1.2f; d <= 4.5f; d += .4f)
            {
                float x = my.x + way * d; if (!FloorAt(x, my.y, .9f, out var h) || Mathf.Abs(h - my.y) > .9f) continue; var to = new Vector3(x, h, 0f);
                if (Way(my, to, false, out _) > d + 2f || RoomTo(to, way) < 1f || Enemies().Any(z => Mathf.Abs(z.Item1.CharacterTransform.position.y - h) < 1f && (z.Item1.CharacterTransform.position.x - my.x) * way > 0f && Mathf.Abs(z.Item1.CharacterTransform.position.x - my.x) < 6f)) continue;
                fleeTo = to; fleeSide = way; fleeUntil = now + 4f; noWaySince = 0f; FriendMod.Log.Msg($"No dead end behind at {At(my)}: climbs over to {At(to)}."); return true;
            }
            FriendMod.Log.Msg($"A dead end behind at {At(my)}."); return false;
        }

        const float EdgeKeep = 1.2f;
        /// How far it can go to that side before a wall or an edge, up to 3 m.
        static float RoomTo(Vector3 my, int way)
        {
            ReadWays();
            for (float d = .5f; d <= 3f; d += .5f)
            {
                var at = new Vector3(my.x + way * d, my.y, 0f);
                if (!Clear(my + Vector3.up * .9f, at + Vector3.up * .9f)) return d - .5f;
                // An edge is worse than a wall: the next hit throws them over it, they hang there with both hands on the ledge and every zombie gets its hit in.
                if (!FloorAt(at.x, my.y, .6f, out var floor) || Mathf.Abs(floor - my.y) > .6f) return Mathf.Max(0f, d - .5f - EdgeKeep);
            }
            return 3f;
        }

    }
}
