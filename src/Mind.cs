using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Il2CppInterop.Runtime;
using Il2CppDRS.AI.Public;
using Il2CppDRS.AI.Tasks.TaskState;
using Il2CppDRS.Game.AiTasks.ActionAiTasks.Inventory;
using Il2CppDRS.Database.AI.Navigation;
using Il2CppDRS.Database.Balancing;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.AI.Pathfinding;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.States;
using Il2CppDRS.Game.Culling;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Environment.Traversal;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Execution;
using Il2CppDRS.Pathfinding.Algorithm;
using Il2CppDRS.Pathfinding.Obstacle;
using Il2CppDRS.Pathfinding.PositionTracker;

namespace ITDFriend
{
    /// What the friend decides. While it fights, the game's own brain (a militia follower's) has the body.
    /// The rest of the time this file decides where to go, and the game's own path system walks it there: doors, stairs, ladders, vaults.
    static unsafe partial class Friend
    {
        internal enum Order { Follow, Wait, Hide, Sneak, Attack, Loot, Open }

        const float Near = 1.5f, StartAgain = 2.8f, RunFrom = 5f; // metres to the leader
        const float FightNear = 3.5f, FightAround = 6f, TooFar = 12f, BackAgain = 4f;

        const float SwingPause = .85f, Reach = 1.25f, StabReach = 1.6f;

        static Order order;
        static CharacterRoot target;       // of an order to attack or to kill quietly
        static ACoverVolume spot;      // of an order to hide
        static float swingAt, pressAt, orderAt, stuckSince, uprightUntil, sneakSeen;
        static Vector3 stuckAt;
        static Vector3 waitAt;
        static bool fighting, walking, leaving, cameOut;   // leaving: broke off a fight, comes to you first
        static float landedAt = -99f, hitAt = -99f, healthSeen, lookAgain, noWaySince;
        static PathId pathId;
        static PathfindingParameters pathParameters;
        /// The buttons it holds right now, for the tests.
        static string Held() { var o = ""; for (int i = 4; i < 0x21; i++) if (Keys[i] == 1 && (i < 0x14 || i > 0x1B)) o += $"{i:X} "; return o; }

        static CharacterRoot enemy;
        static string why = "";

        static byte* Keys => (byte*)inputs.Pointer + 0x10; // axis at 0, then one byte per button
        const int Sneak = 0x4, Sprint = 0x8, Back = 0x9, Front = 0xA, MeleeKey = 0x10;
        static readonly int[] FightKeys = { 0x10, 0x11, 0x13, 0x1C, 0x1D, 0x1E, 0x1F, 0x20 };

        static void PatchMind(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(HfsmRunnerWrapper), nameof(HfsmRunnerWrapper.Simulate)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(DecidePrefix))));
            h.Patch(AccessTools.Method(typeof(EquipItemInSlotAction), nameof(EquipItemInSlotAction.ExecuteInternal)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(EquipPrefix))));
            h.Patch(AccessTools.Method(typeof(NpcCullingTarget), nameof(NpcCullingTarget.DRS_Game_Culling_ICullingTarget_OnCullingEvent)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(OutOfViewPrefix))));
        }


        /// The game freezes people who are far away and out of view, also halfway on a ladder. The friend has to keep coming.
        static void OutOfViewPrefix(NpcCullingTarget __instance, ref int __0, ref bool __1)
        {
            if (!Here || __instance.m_characterRoot is not { } r || r.Pointer != root.Pointer) return;
            __0 = 0; __1 = true;
        }

        static void NewMind()
        {
            fighting = walking = leaving = false; place = null; order = Order.Follow; enemy = target = null; spot = null; ForgetBoxes(); ForgetDoors(); rounds.Clear(); ForgetPress(); NewMap(); ForgetLeaps(); ForgetBricks(); hitAt = -99f; healthSeen = status?.m_model.m_health.Value ?? 0f; noWaySince = 0f;
            ai.OverrideLodBand = 0;
            NeedPath(); ai.m_hfsmRunner?.Stop(); StopWalking();
        }
        static void NeedPath()
        {
            if (pathId == null) { pathId = ScriptableObject.CreateInstance(Il2CppType.Of<PathId>()).Cast<PathId>(); pathId.hideFlags = HideFlags.HideAndDontSave; pathId.name = "FriendPathId"; }
            if (pathParameters == null) foreach (var x in All<PathfindingParameters>()) if (pathParameters == null || x.name.EndsWith("_Default")) pathParameters = x;
        }

        /// In place of the friend's own decisions, except in a fight.
        /// Every frame, after the thinking. The sneak key is a switch in this game: one press crouches, the next one stands up. The game also clears
        /// the keys of its people every frame but lets them think less often, so running has to be held here.
        static void HoldKeys()
        {
            if (!Here || inputs == null || !Leads) return; WatchLeaps();
            bool mine = keysMine && !fighting, want = mine && heldSneak != 0; var real = RealStance(root); bool wants = StanceOf(root) == MotorControls.CharacterStance.Sneaking;
            // The key only works from standing or from sneaking. Pressed while somebody runs, it keeps them upright for good: let go of everything, and press once they stand.
            if (mine || real == MotorControls.CharacterStance.Sneaking) Keys[Sneak] = (byte)(want ? real == MotorControls.CharacterStance.Standing && !wants ? 1 : 0 : real == MotorControls.CharacterStance.Sneaking && wants ? 1 : 0);
            if (mine) Keys[Sprint] = want ? (byte)0 : heldRun; if (mine && holdAxis != 0f) *(float*)Keys = holdAxis; else if (mine && holdStill) *(float*)Keys = 0f; if (AtBrink(*(float*)Keys)) *(float*)Keys = 0f; if (mine && holdUp) Keys[ClimbUp] = 1; else if (upHeld) Keys[ClimbUp] = 0; upHeld = mine && holdUp; if (mine && holdJump) Keys[JumpKey] = 1; else if (jumpHeld) Keys[JumpKey] = 0; jumpHeld = mine && holdJump; // let go again: a key that stays down pulls the follower back up at every window
            HoldUse();
        }
        static bool keysMine; static byte heldSneak, heldRun;

        /// How somebody really moves right now, not what was asked for last. Null: on a ladder, in cover, falling and so on.
        static MotorControls.CharacterStance? RealStance(CharacterRoot r)
        {
            var x = r.m_stateMachine?.m_topLevelContainer?.TryCast<ACharacterState>();
            for (int i = 0; x != null && i < 5; i++, x = x.m_currentChildState?.TryCast<ACharacterState>())
                switch (ITDShared.Tools.Kind(x)) { case "StandingState": return MotorControls.CharacterStance.Standing; case "SneakingState": return MotorControls.CharacterStance.Sneaking; case "SpeedingState": return MotorControls.CharacterStance.Speeding; }
            return null;
        }

        static bool brainMine; // the game's brain that is thinking right now is the follower's
        /// At the start of every fight that brain takes the first weapon in the bag, whatever is in the hand. The follower keeps the one you gave it, or the best one.
        static bool EquipPrefix(EquipItemInSlotAction __instance, ref TaskState __result)
        {
            try
            {
                if (!brainMine || !Here || Bag == null || root?.m_equipment == null) return true;
                foreach (var s in Stacks(Bag)) if ((Weapon(s) ?? Held(s, Hold.Gun)) is { } w && InHand(w) && WeaponNamed(w.m_equipmentId)?.m_equipmentType is { } kind && Same(kind.Guid, __instance.m_equipmentType)) { __result = TaskState.Success; return false; }
            }
            catch (Exception e) { FriendMod.Complain("Weapon in hand: " + e); }
            return true;
        }
        static bool DecidePrefix(HfsmRunnerWrapper __instance, float __0)
        {
            brainMine = false; if (goesBody != null && goesAi?.m_hfsmRunner is { } going && going.Pointer == __instance.Pointer) { try { StepToTable(); } catch (Exception e) { FriendMod.Complain("To the table: " + e); ArrivedAtTable("gave up"); } return false; }
            if (!Here || ai?.m_hfsmRunner == null || __instance.Pointer != ai.m_hfsmRunner.Pointer) return true;
            try { keysMine = !Decide(__0); heldSneak = Keys[Sneak]; heldRun = Keys[Sprint]; brainMine = !keysMine; return !keysMine; } catch (Exception e) { FriendMod.Complain("Deciding: " + e); return false; }
        }

        static CharacterRoot sentTo; static float sentAtY;
        static bool Decide(float dt)
        {
            var me = Boss; float now = Time.time; holdAxis = 0f; holdUp = holdJump = holdStill = false;
            float health = status?.m_model.m_health.Value ?? 0f;
            if (Flies(StateName())) landedAt = now; if (health < healthSeen - .5f && now - landedAt > .7f) { hitAt = now; if (hers == null && health > 0f && health < status.m_model.m_health.MaxValue * .5f) Speak(Talk.Hurt, 45f); } healthSeen = health;
            if (me == null) { StopWalking(); return false; }
            Vector3 my = root.CharacterTransform.position, you = me.CharacterTransform.position;
            if (FellOut(my, you, me)) return false;
            float away = Apart(root, me);
            WatchDoors(my, you); OpenLadders(Time.time); WatchRounds(Time.time);
            bool sneaking = StanceOf(me) == MotorControls.CharacterStance.Sneaking;
            if (now >= lookAgain) { lookAgain = now + .2f; enemy = LookForEnemy(my, you, sneaking || Hush() && (now - sneakSeen < 5f || Moves(me).Contains("Execut"))); }

            if (Gone(target))
            {
                if (order == Order.Attack || order == Order.Sneak)
                {
                    bool quiet = order == Order.Sneak && target != null; if (quiet) lowUntil = now + 15f; if (target != null) Speak(Talk.KillDone, 3f); var next = ordered; float hidden = lieLow; Give(Order.Follow); ordered = next;
                    if (quiet && GoesOn(my, hidden, now)) return false;
                    if (quiet && !float.IsNaN(lieLow) && Enemies().Any(x => !Awake(x.Item2) && RoundOf(x.Item1).Known && !AlertName(x.Item2).Contains("Dormant") && Apart(my, x.Item1.CharacterTransform.position) < 14f)) { slips = true; slipBy = now + 13f; } // the others must not see it standing there
                }
                target = null;
            }
            // The zombie it was sent to dropped through a hole in the floor: nobody climbs down after it.
            if (order is Order.Attack or Order.Sneak && !Gone(target))
            {
                var there = target.CharacterTransform.position; if (target != sentTo) { sentTo = target; sentAtY = there.y; }
                if (sentAtY - there.y > 1.5f && my.y - there.y > 1.5f && gaps.Any(g => Mathf.Abs(g.From.y - sentAtY) < .8f && Mathf.Abs(g.From.x - there.x) < 5f)) { FriendMod.Log.Msg($"It dropped down to {At(there)}, stays up here."); Speak(Talk.Coming, 3f); Give(Order.Follow); target = null; }
            }
            else sentTo = null;
            string state = StateName();
            if (hers != null) { StopWalking(); Keys[MeleeKey] = Keys[Sneak] = 0; if (fighting) SetFighting(false); why = "is down"; return false; }
            if (state.Contains("Struggle") || state.Contains("Downed") || state.Contains("Execut")) { why = "is held"; if (!fighting) SetFighting(true); return true; } // the game's own brain frees itself

            if (now < crouchBy) { if (state.Contains("Sneaking") || Noticed(enemy)) { crouchBy = 0f; Keys[Sneak] = 0; } else if (state.Contains("Grounded")) { StopWalking(); holdStill = true; Keys[Sneak] = 1; why = "crouches"; return false; } } // first down, then the next step: an upright one is heard
            if (LeapNow) { if (fighting) SetFighting(false); if (LeapAfter(told.Count > 0 && told[0].Flying ? told : leaps, my, told.Count > 0 && told[0].Flying ? told[0].To : you, state, now)) return false; } // in the air
            if (WatchPlace(my, now, state)) return false;
            if (!LeapNow && !fighting && WatchEdge(my, you, me, state, now)) return false;

            // hit while waiting or hiding: run to the player
            if (hitAt > orderAt && now - hitAt < 1f && order is Order.Wait or Order.Hide) { Give(Order.Follow); leaving = true; }
            if (hitAt > orderAt && now - hitAt < 1f && (order == Order.Sneak || order == Order.Attack && (Gone(target) || Apart(my, target.CharacterTransform.position) > 3f))) Give(Order.Follow); // somebody else hits: fight back
            if (sneaking) sneakSeen = now; if (order == Order.Sneak) quietBack = true;
            if (order == Order.Loot && (hitAt > orderAt && now - hitAt < 1f || Awake(enemy) && Noticed(enemy))) { Stop(); searchAt = 0f; Give(Order.Follow); } // first the fight, then the box
            if (order == Order.Open && (hitAt > orderAt && now - hitAt < 1f || Awake(enemy) && Noticed(enemy))) { Stop(); spotIt = null; Give(Order.Follow); }
            if (order == Order.Hide) { if (fighting) SetFighting(false); HideThere(state, now); return false; }
            if (GoesOver(root.CharacterTransform.position, now)) return false;
            if (order != Order.Sneak) resting = false; if (Covered(state) && !resting) { if (OnItsWay(root.CharacterTransform.position, now)) return false; LeaveCover(now); why = "comes out"; cameOut = true; return false; }
            if (cameOut) { cameOut = false; *(float*)Keys = 0f; Keys[Front] = Keys[Back] = 0; }

            // to fight or not to fight
            if (GetsOut(my, you, state, now)) { if (fighting) SetFighting(false); return false; }
            if (order == Order.Follow && fighting && away > TooFar) leaving = true;
            if (leaving && away < BackAgain) leaving = false;
            bool fight = order switch { Order.Follow => enemy != null && (!leaving || SomeoneDown), Order.Attack => Awake(target) && Apart(my, target.CharacterTransform.position) < 3f, _ => false };
            if (HelpsNow && !(Awake(enemy) && Noticed(enemy) && Apart(my, enemy.CharacterTransform.position) < 1.6f)) fight = false; // told to help first: only hits back
            if (brickAt != null) fight = false; // both hands on the brick: fighting would take the aim away again
            if (fight != fighting) SetFighting(fight);
            if (!HelpsNow && (fighting || order == Order.Attack || order == Order.Follow && !leaving && !sneaking) && Finish(my, now)) return false;
            if (brickAt != null ? ThrowBrick(brickAt, now) : fighting && Awake(enemy) && ThrowBrick(enemy, now) || order == Order.Attack && Awake(target) && ThrowBrick(target, now)) { if (fighting) SetFighting(false); return false; }
            if (fighting && Awake(enemy) && Shoot(enemy, now) || order == Order.Attack && Awake(target) && Shoot(target, now)) return false;
            if (fighting || order != Order.Follow || enemy != null) LowerGun();
            if (fighting) { why = "fights"; if (Asleep(enemy)) Charge(enemy, now); else return true; return false; }

            if (!fighting && HelpYou(my, you, dt)) return false;
            if (!fighting && enemy == null && Treats(my, sneaking, now, dt)) return false;

            if (walkInTo is { } spotIn)
            {
                if (walkInBy == 0f) walkInBy = now + 6f;
                if (now > walkInBy || order != Order.Follow || enemy != null || sneaking || Mathf.Abs(my.x - spotIn.x) < .3f || away > 8f) { walkInTo = null; walkInBy = 0f; }
                else { why = "walks in"; WalkTo(null, spotIn, .25f, .4f, false, false); return false; }
            }
            if (order == Order.Follow && !slips && leaps.Count > 0) { if (LeapAfter(leaps, my, you, state, now)) return false; }
            if (!slips && order == Order.Follow && ordered != null) { var w = ordered; if (Gone(w) || away > 16f) ordered = null; else if (enemy == null) { target = w; Give(Order.Sneak); target = w; } }
            if (slips) { if (order != Order.Follow || enemy != null || now > slipBy) slips = false; else if (Mathf.Abs(lieLow - my.x) < .5f || closing) { closing = CloseDoor(my, you, true, now, true); if (closing) return false; slips = false; } else { why = "slips away"; WalkTo(null, new Vector3(lieLow, my.y, 0f), .3f, .5f, false, true); return false; } }
            if (order == Order.Attack) { why = "charges"; if (Peeks() && !Gone(target) && ShutBetween(my, target.CharacterTransform.position) is { } inTheWay && Pushes(inTheWay, my, now)) return false; Charge(target, now); return false; }
            if (order == Order.Sneak && BrickInstead(target, now)) return false;
            if (order == Order.Sneak) { why = "sneaks up"; SneakUp(target, now); return false; }
            if (order == Order.Loot) { LootThere(my, sneaking, now); return false; }
            if (order == Order.Open) { OpenThere(my, sneaking, now); return false; }
            if (order == Order.Wait) { why = "waits"; if (noWaySince > orderAt && now - noWaySince > 12f && Moves(root).Contains("Grounded")) { waitAt = my; noWaySince = 0f; FriendMod.Log.Msg($"No way to that place, waits at {At(my)}."); } bool close = Apart(my, waitAt) < 2f; WalkTo(null, waitAt, .35f, .6f, !close && !sneaking && Apart(my, waitAt) > RunFrom, close || sneaking); return false; }
            if (enemy == null && !leaving && away < RunFrom && TopUp(sneaking, now)) return false;
            if (enemy == null && !leaving && toSearch.Count > 0 && now - hitAt > 2f) { searchBy = now; Give(Order.Loot); return false; }
            if (enemy == null && !leaving && now - hitAt > 2f && (CloseDoor(my, you, sneaking, now) || LookAround(my, you, me))) return false;
            LowerGun();
            bool run = leaving || away > RunFrom || StanceOf(me) == MotorControls.CharacterStance.Speeding && away > Near;
            why = leaving ? "comes back" : run ? "runs after you" : "follows"; bool chased = enemy != null && Noticed(enemy) || hitAt > 0f && now - hitAt < 3f; if (chased || away < Near + 1f) quietBack = false;
            // The whole way back from a quiet kill stays quiet, however far away you are: it ran back past the sleeping ones and woke them. Also with nobody near: only when you run yourself, it runs too. And while you crouch it never runs.
            bool low = !chased && (sneaking || quietBack && StanceOf(me) != MotorControls.CharacterStance.Speeding || (quietBack || now - sneakSeen < 5f || now < lowUntil) && Hush()); if (low && run) why = "follows quietly"; WalkTo(me, you, Near, StartAgain, run, low);
            return false;
        }

        static void Give(Order what)
        {
            order = what; orderAt = Time.time; toldTries = 0; planAt = 0f; if (!LeapNow) told.Clear(); Keys[Front] = Keys[Back] = Keys[MeleeKey] = 0; leaving = treating = slips = false; helpNow = default; ordered = null; if (what is not (Order.Attack or Order.Sneak)) target = null;
        }

        static string StateName() => Moves(root);

        static bool Gone(CharacterRoot r) => r == null || r.m_isDisposed || !(game.m_nonPlayableCharacterManager.m_npcStatuses.TryGetValue(r, out var st) && st.m_model.m_health.Value > 0f);
        static ThreatAiEntity MindOf(CharacterRoot r) => game.m_nonPlayableCharacterManager.m_aiManager.m_characterRootToAiEntity.TryGetValue(r, out var e) ? e?.TryCast<ThreatAiEntity>() : null;
        static bool Awake(CharacterRoot r) => !Gone(r) && MindOf(r) is { } e && Awake(e);
        /// Asleep beside the lane one walks in: left alone unless you send it there. One that sleeps in the lane is a target like the others.
        static bool SleepsOutside(CharacterRoot r) => Mathf.Abs(r.CharacterTransform.position.z) >= .8f && AlertName(MindOf(r)).Contains("Dormant");
        static bool Asleep(CharacterRoot r) => !Gone(r) && MindOf(r) is { } e && !Awake(e);
        static float Facing(CharacterRoot r) => r.CharacterTransform.forward.x >= 0f ? 1f : -1f;

        /// Runs up to somebody who has not seen us yet and strikes. The game's brain only fights enemies it is alert to.
        static void Charge(CharacterRoot who, float now)
        {
            bool hush = Hush(who), comes = Noticed(who);
            var p = who.CharacterTransform.position; float dx = p.x - root.CharacterTransform.position.x;
            Keys[MeleeKey] = 0;
            if (Mathf.Abs(dx) > Reach || Mathf.Abs(p.y - root.CharacterTransform.position.y) > .75f)
            {
                bool yours = Boss is { } you && Apart(you, who) < FightNear; if (hush && comes && !yours && Time.time - orderAt < 12f) { StopWalking(); Keys[Sneak] = 1; why = "lets it come"; return; } // others sleep here: no running towards it
                bool quiet = hush && !comes && !yours; WalkTo(who, p, Reach * .9f, Reach, !quiet, quiet); return;
            }
            StopWalking(); Keys[Sneak] = 0;
            if (Facing(root) * dx < 0f) { *(float*)Keys = Mathf.Sign(dx) * .5f; return; }
            if (now - swingAt > SwingPause) { swingAt = now; Keys[MeleeKey] = 1; }
        }

        static bool backing, closing; static float quietUntil, seenFor, seenAt, turnedAt, sideSeen, turnedFor; static bool tooLate;
        /// How far somebody can see, and how much of us it has seen or heard in this moment. At about 20 it comes. Touch does not count: it is there as soon as one stands close, also with a shut door in between, and does not wake it up.
        static (float Far, float Noticed, bool Seen) Senses(CharacterRoot r)
        {
            var e = MindOf(r); float far = e?.m_sensorySystem?.TryCast<Il2CppDRS.Game.AI.Senses.AiSensorySystem>()?.m_sightSensor?.m_activeData?.m_sightScanData?.m_eyesightRange ?? 7f, much = 0f; bool seen = false;
            var sums = e?.m_alertnessSystem?.TryCast<Il2CppDRS.Game.AI.Alertness.SensorChannelAlertnessSystem>()?.m_sensorTypeToTriageScoreSumForActiveStimuli; if (sums != null) foreach (var x in sums) { if (x.Key?.name == "Touch") continue; much += x.Value; seen |= x.Value > 0f && x.Key?.name == "Sight"; }
            return (Mathf.Clamp(far, 3f, 14f), much, seen);
        }

        static void SneakUp(CharacterRoot who, float now)
        {
            var p = who.CharacterTransform.position; var my = root.CharacterTransform.position; float side = Facing(who), behind = (my.x - p.x) * -side, gap = Mathf.Abs(my.x - p.x); bool level = Mathf.Abs(p.y - my.y) < .5f, sleeps = AlertName(MindOf(who)).Contains("Dormant");
            var (sees, noticed, seen) = Senses(who); if (seenFor != orderAt) { seenFor = orderAt; seenAt = 0f; facedSince = 0f; turnedAt = alertAt = stirredAt = -99f; sideSeen = side; resting = false; tooLate = goingIn = saidRisky = false; turnedFor = 6.5f; lieLow = float.NaN; if (chained) { chained = false; goingIn = true; lieLow = cameFrom; } }
            if (Noticed(who)) { Speak(Talk.Seen); Give(Order.Attack); target = who; return; } // the game allows no quiet kill once it is after somebody
            if (level && gap > .3f && gap < StabReach && (behind > 0f || sleeps) && !Covered(StateName()) && ShutBetween(my, p) == null) // never through a shut door: open it first
            {
                StopWalking(); if (now - swingAt < 1f) return; swingAt = now;
                if (!Stab(who)) { Give(Order.Attack); target = who; }
                return;
            }
            // another one is after us and too near: no quiet kill now, fight it
            if (Enemies().Any(x => x.Item1.Pointer != who.Pointer && Awake(x.Item2) && Noticed(x.Item1) && Apart(my, x.Item1.CharacterTransform.position) < 3f)) { Speak(Talk.Seen); Give(Order.Follow); return; }
            var others = Others(who, p);
            if (level && ShutBetween(my, p) is { } shut)
            {
                bool more = ShutBetween(Past(shut, my), p) != null; var there = more ? Enemies().Select(x => x.Item1).Where(z => !Gone(z) && z.CharacterTransform.position is var q && LevelWith(q, shut) && ShutBetween(my, q)?.It.Pointer == shut.It.Pointer && ShutBetween(Past(shut, my), q) == null).ToList() : others.Append(who).ToList();
                if (!LooksThrough(shut, there, my, now)) return;
                if (more) // a room in between: whoever is in there comes first, else on to the next door
                {
                    there.RemoveAll(SleepsOutside); if (there.Count > 0) { ordered ??= who; target = there.OrderBy(z => Apart(my, z.CharacterTransform.position)).First(); return; }
                    enters = now + 1f; why = "goes on to the next door"; WalkTo(null, new Vector3(p.x, my.y, 0f), .3f, .5f, false, true); return;
                }
                if (behind <= 0f && !sleeps && StandsStill(who, now) && others.Count == 0) // it stands there and looks at the door
                {
                    if (facedSince == 0f) facedSince = now; if (now - facedSince > FacedAtDoor) { FriendMod.Log.Msg("It stands still and looks at the door: too risky, stays out."); lowUntil = now + 15f; Speak(Talk.Watched, 3f); Give(Order.Follow); return; } LeanOn(shut, my); why = "looks through the door"; Speak(Talk.Waiting, 25f); return;
                }
                if (sleeps && others.Count == 0) enters = now + 3f;
            }
            if (Stirred(who) && !(level && behind > .3f && behind < 2.4f) || others.Any(Stirred)) { if (alertAt < 0f || now - alertAt > 2f) stirredAt = now; alertAt = now; } // it has heard or seen something
            if (now - alertAt < 1.5f) { LieLow(who, others, my, now); return; }
            if (now - orderAt > (others.Count > 0 ? 150f : 100f)) { if (others.Count > 0 || Hush(who)) { Speak(Talk.Risky, 5f); Give(Order.Follow); } else { Give(Order.Attack); target = who; } return; }
            if (level && others.Count > 0) { SneakAmong(who, others, my, p, side, behind, now); return; }
            if (side != sideSeen) { if (behind <= 0f) { tooLate = true; if (turnedAt > 0f) turnedFor = Mathf.Clamp(now - turnedAt, 5f, 15f); } sideSeen = side; turnedAt = now; } // and learn how long it looks away
            if (seen) seenAt = Mathf.Clamp(gap, seenAt, 14f); sees = Mathf.Max(sees, seenAt); // some see further than their number says
            if (level && !StandsStill(who, now) && !Awake(who)) { SneakBehindWalker(who, my, p, side, behind, sees, noticed, now); return; }
            if (behind <= 0f && behind > -sees - 6f && level && !sleeps)
            {
                // It looks this way. Stay further away than it can see until it turns around. Too late for that: strike first.
                if (facedSince == 0f) facedSince = now; bool never = turnedAt < 0f && now - facedSince > FacedLong; // some never turn around
                if (Hush(who) || never && AcrossGap(my, p)) { if (never) { Speak(Talk.Risky, 5f); Give(Order.Follow); return; } } else if (behind > -4.5f || never) { Give(Order.Attack); target = who; return; }
                backing = noticed > 0f || behind > -sees - (backing ? 1.3f : .6f); float away = Mathf.Sign(my.x - p.x); float back = Mathf.Min(2.5f, FloorTo(my, (int)away, 3f) - .5f); if (backing && (back < .3f || !FreeTo(my, away, who))) backing = false;
                if (backing) { why = "backs away, it looks this way"; WalkTo(null, new Vector3(my.x + away * back, my.y, 0f), .3f, .5f, false, true); return; }
                StopWalking(); Keys[Sneak] = 1; why = "waits until it looks away"; Speak(Talk.Waiting, 25f); return;
            }
            backing = false; float far = Apart(my, p);
            bool soon = tooLate && now - turnedAt > turnedFor - 1.3f; // about to turn around again
            // It stands with its back to the door, or sleeps: straight from the look into the room. The walker alone and the look at the door held each other up.
            if (level && !(soon && far > 5f && now - turnedAt < turnedFor + 3f) && ShutBetween(my, p) is { } front)
            {
                if (now >= enters) { enters = now + 4.5f; FriendMod.Log.Msg($"It stands still{(sleeps ? ", asleep" : " with its back to the door")}: goes in."); } quietUntil = now + 2f; if (!goingIn) { goingIn = true; Speak(Talk.GoingIn, 15f); }
                if (Pushes(front, my, now)) return;
            }
            // close behind it and it begins to notice, or is about to turn: the last steps fast
            if (level && behind > .3f && behind < 4.5f && (soon || noticed > 0f) && !Hush(who)) { why = "dashes"; WalkTo(null, new Vector3(p.x - side * 1f, p.y, 0f), .15f, .3f, true, false); return; }
            if (soon && far > 5f && now - turnedAt < turnedFor + 3f && level) { StopWalking(); Keys[Sneak] = 1; why = "waits for the right moment"; Speak(Talk.Waiting, 25f); return; }
            if (noticed > 0f) quietUntil = now + 2f; if (far < 8f && !goingIn) { goingIn = true; Speak(Talk.GoingIn, 15f); }
            WalkTo(null, new Vector3(p.x + (sleeps ? Mathf.Sign(my.x - p.x) : -side) * 1.15f, p.y, 0f), .15f, .3f, false, far < 9f || now < quietUntil || Hush(who));
        }

        static float alertAt, stirredAt, lieLow, slipBy, lowUntil; static bool goingIn, saidRisky, slips, quietBack;

        /// It has heard or seen something, but is not after anybody yet.
        static bool Stirred(CharacterRoot r) => Awake(r) && !AlertName(MindOf(r)).Contains("Waking");

        /// One more step that way: not into the next zombie and not over an edge.
        static bool FreeTo(Vector3 my, float way, CharacterRoot but) =>
            !Enemies().Any(x => x.Item1.Pointer != but?.Pointer && x.Item1.CharacterTransform.position is var q && Mathf.Abs(q.y - my.y) < 1f && (q.x - my.x) * way is > 0f and < 5f)
            && Floor(new Vector3(my.x + way * 1.2f, my.y + .5f, my.z), out var under) && Mathf.Abs(under.y - my.y) < .4f && Mathf.Abs(under.x - my.x) > .9f;

        const float FacedLong = 20f, FacedAtDoor = 10f; /* one that walks its round stands still for 4.2 s at most, measured */ static float facedSince;

        /// The game's own quiet kill, with the weapon the friend holds.
        const bool TestLog = false;
        static bool Stab(CharacterRoot who) => Kill(who, "StealthExecutionType", FromHands<StealthExecutionComponentDefinition>()?.m_stealthExecutionData ?? All<StandingExecutionData>().FirstOrDefault(x => x.name == "1hBluntStealthExecution01Data"));

        static readonly Dictionary<string, ExecutionType> killKinds = new();
        static bool Kill(CharacterRoot who, string how, AExecutionData move)
        {
            if (!killKinds.TryGetValue(how, out var type) || type == null) killKinds[how] = type = All<ExecutionType>().FirstOrDefault(x => x.name == how);
            if (TestLog) FriendMod.Log.Msg($"KILL {how} {who.Pointer.ToInt64() & 0xFFFF:X} at {At(who.CharacterTransform.position)} from {At(root.CharacterTransform.position)}, {(ShutBetween(root.CharacterTransform.position, who.CharacterTransform.position) == null ? "way free" : "THROUGH A SHUT DOOR")}");
            if (type == null || move == null) { FriendMod.Complain($"No such kill: {how} {(type == null ? "unknown" : "known")}, move {move?.name ?? "none"}"); return false; }
            game.m_executionManager.RegisterExecution(root, who, move, type); return true;
        }

        /// A zombie on the ground gets up again with some health back. So the friend kills it there, like you do, unless another one is about to hit.
        static bool Finish(Vector3 my, float now)
        {
            if (Critical(my, now)) return true;
            CharacterRoot down = null; float least = 99f; var you = Boss.CharacterTransform.position;
            foreach (var (r, e) in Enemies())
            {
                float d = Apart(my, r.CharacterTransform.position); string s = Moves(r);
                if (s.Contains("Downed") && !s.Contains("Recovery")) 
                {
                    // also the ones you knocked down, unless you are at it yourself
                    if (d < least && (d < 3f || d < 8f && r.Pointer == brickLast || d < FinishFar && Apart(you, r.CharacterTransform.position) < FightNear) && Controls(r)?.m_executionSequence == null) { least = d; down = r; }
                }
                else if (d < 2f && Noticed(r) && (my.x - r.CharacterTransform.position.x) * Facing(r) > -.3f) return false; // it would hit in the middle of it
            }
            if (down == null || !(FromHands<DownedExecutionComponentDefinition>()?.m_downedExecutionData is { } move)) return false;
            why = "finishes it"; Keys[MeleeKey] = 0; var p = down.CharacterTransform.position;
            if (least > 1.2f) { bool hush = Hush(down); WalkTo(down, p, 1f, 1.1f, !hush, hush); return true; }
            StopWalking(); if (now - finishAt > 1f) { finishAt = now; Kill(down, "DownedExecutionType", move); }
            return true;
        }
        /// After a good hit the game shows its button for a moment and one press kills the zombie at once. The friend presses it too.
        static bool Critical(Vector3 my, float now)
        {
            CharacterRoot reels = null; float least = CriticalFar;
            foreach (var (r, e) in Enemies())
            {
                float d = Apart(my, r.CharacterTransform.position); if (d >= least || Controls(r)?.m_executionSequence != null || Reaction(r) is not { m_critVulnerabilityActive: true }) continue;
                least = d; reels = r;
            }
            if (reels == null || now - criticalAt < 1f || !(FromHands<CriticalExecutionComponentDefinition>()?.m_criticalExecutionDatas is { Count: > 0 } moves)) return false;
            criticalAt = now; why = "critical kill"; StopWalking(); Keys[MeleeKey] = 0; FriendMod.Log.Msg($"Uses the finish button, {least:0.0} m away.");
            return Kill(reels, "CriticalExecutionType", moves[UnityEngine.Random.Range(0, moves.Count)]);
        }
        const float CriticalFar = 2.2f;
        static float criticalAt;

        static readonly Dictionary<IntPtr, Il2CppDRS.Game.AI.HitReaction.AiHitReactionSystem> reactions = new();
        static Il2CppDRS.Game.AI.HitReaction.AiHitReactionSystem Reaction(CharacterRoot r)
        {
            if (reactions.TryGetValue(r.Pointer, out var known) && known.m_ownerRoot?.Pointer == r.Pointer) return known;
            var list = r.m_damageableObject?.m_damageReceivers; if (list == null) return null;
            for (int i = 0; i < list.Count; i++) if (list[i]?.TryCast<Il2CppDRS.Game.AI.HitReaction.AiHitReactionSystem>() is { } x) { if (reactions.Count > 200) reactions.Clear(); return reactions[r.Pointer] = x; }
            return null;
        }

        const float FinishFar = 8f;
        static float finishAt;

        /// What the weapon in the friend's hands can do.
        static T FromHands<T>() where T : AWeaponComponentDefinition
        {
            var slots = root.m_equipment?.EquipmentSlotsModel?.m_slots; if (slots == null) return null;
            foreach (var kv in slots) if (kv.Value != null && G(kv.Value.m_equipmentDataGuid) != Guid.Empty && WeaponNamed(kv.Value.m_equipmentDataGuid)?.m_baseComponentDefinitions is { } parts)
                foreach (var c in parts) if (c?.TryCast<T>() is { } d) return d;
            return null;
        }

        static bool Covered(string state) => state.Contains("HidingSpot") || state.Contains("Cover");

        static void HideThere(string state, float now)
        {
            Keys[Front] = Keys[Back] = 0;
            if (spot == null || !spot.isActiveAndEnabled) { Give(Order.Follow); return; }
            if (Covered(state)) { why = "hides"; Speak(Talk.Hiding, 15f); walking = false; *(float*)Keys = 0f; Keys[Sneak] = (byte)(spot.IsFrontPlaneCover ? 1 : 0); return; } // standing up would end it
            var web = resting ? new Vector3(restAt.x, root.CharacterTransform.position.y, 0f) : spot.GetClosestPointOnWeb(); why = "goes hiding"; float off = Apart(root.CharacterTransform.position, web);
            if (off > .3f) { bool quiet = now - sneakSeen < 1f || order == Order.Sneak; WalkTo(null, web, .15f, .25f, off > RunFrom && !quiet, quiet); return; }
            StopWalking();
            if (spot.IsFrontPlaneCover) { Keys[Sneak] = 1; *(float*)Keys = CoverSide() * .6f; return; } // beside a table or a low wall: crouch and lean on it
            Keys[Sneak] = 0;
            if (now - pressAt > .5f) { pressAt = now; Keys[Back] = 1; }
        }

        static void LeaveCover(float now)
        {
            Keys[Front] = Keys[Back] = 0; Keys[Sneak] = 0; *(float*)Keys = 0f;
            if (spot != null && spot.IsFrontPlaneCover) { *(float*)Keys = -CoverSide(); return; }
            if (now - pressAt > .5f) { pressAt = now; Keys[Front] = 1; }
        }

        static float CoverSide() => Mathf.Sign(spot.GetComponent(Il2CppType.Of<Collider>()).Cast<Collider>().bounds.center.x - root.CharacterTransform.position.x);

        static MotorControls.CharacterStance StanceOf(CharacterRoot r) => r.m_stateMachine?.TryCast<CharacterStateMachine>()?.m_motorControls?.DesiredStance ?? 0;
        static MotorControls Controls(CharacterRoot r) => r.m_stateMachine?.TryCast<CharacterStateMachine>()?.m_motorControls;
        /// Another floor counts as far.
        static float Apart(Vector3 a, Vector3 b) { float x = Mathf.Abs(a.x - b.x), y = Mathf.Abs(a.y - b.y); return x + (y > .75f ? Mathf.Max(y, 1f) * 3f : 0f); }

        /// Somebody halfway up the stairs is not next to somebody on the floor above.
        static float Apart(CharacterRoot a, CharacterRoot b)
        {
            Vector3 p = a.CharacterTransform.position, q = b.CharacterTransform.position; float y = Mathf.Abs(p.y - q.y);
            return Mathf.Abs(p.x - q.x) + (y > .75f || OnStairs(a) != OnStairs(b) ? Mathf.Max(y, 1f) * 3f : 0f);
        }

        static bool OnStairs(CharacterRoot r) => r.m_stateMachine?.TryCast<CharacterStateMachine>()?.m_motorControls?.IsOnStairs ?? false;

        static IPathfindingPositionTracker PlaceOf(CharacterRoot who)
        {
            if (place != null && placeOwner == who.Pointer) return place;
            var machine = who.m_stateMachine?.TryCast<CharacterStateMachine>(); place = null; if (machine == null) return null;
            foreach (var kv in game.m_characterManager.m_pathfindingPositionTrackers)
                if (kv.Value?.m_stateMachine is { } m && m.Pointer == machine.Pointer) { place = new IPathfindingPositionTracker(kv.Value.Pointer); placeOwner = who.Pointer; break; }
            return place;
        }
        static IPathfindingPositionTracker place;
        static IntPtr placeOwner;

        static void SetFighting(bool on)
        {
            fighting = on; walking = false;
            if (on) { ai.m_pathfindingSystem.TraversalHandler.StopTraversing(); Keys[Sprint] = Keys[Sneak] = 0; ai.m_hfsmRunner.Start(); }
            else { ai.m_hfsmRunner.Stop(); StopWalking(); foreach (int k in FightKeys) Keys[k] = 0; }
        }

        static void StopWalking()
        {
            walking = false; ai?.m_pathfindingSystem?.TraversalHandler?.StopTraversing();
            if (inputs != null) { *(float*)Keys = 0f; Keys[Sprint] = 0; }
        }

        static float climbsUntil, climbsSince;
        /// Seen in play (30 December): you crouched on a roof, the follower crouched too, got out of the window under you and never took hold of the edge: down again, up again, for ever. The game only lets those pull themselves up who stand.
        /// So it stands up for the last steps before an edge that is higher than it can step.
        static bool ClimbAhead(PathfindingPath path, Vector3 here)
        {
            var all = path.m_path; if (all == null) return false;
            for (int i = 0; i < Mathf.Min(all.Count, 6); i++)
            {
                if (all[i] is not { FromNode: not null, ToNode: not null } c) continue; Vector3 a = c.FromNode.Position, b = c.ToNode.Position; if (Mathf.Abs(a.x - here.x) > 1.8f || Mathf.Abs(a.y - here.y) > 1.5f) continue;
                if (b.y - a.y > 1.2f && Mathf.Abs(b.x - a.x) < .5f && c.AssociatedPermanentConnection?.m_traversableBy?.name is var by && (by == null || !by.Contains("Ladder") && !by.Contains("Stairs"))) return true;
            }
            return false;
        }

        static void WalkTo(CharacterRoot who, Vector3 goal, float near, float startAgain, bool run, bool sneak)
        {
            if (resting && order == Order.Sneak && Covered(StateName())) { resting = false; FriendMod.Log.Msg($"Leaves its hiding place at {At(root.CharacterTransform.position)}: {why}."); return; } // nobody walks out of a hiding place: come out of it first
            if (Clears()) return; if (told.Count > 0 && !leapWalks && LeapAfter(told, root.CharacterTransform.position, told[0].To, StateName(), Time.time)) return; var s = ai.m_pathfindingSystem; var t = s.TraversalHandler; bool special = t.CurrentState == PathfindingTraversalState.SpecialTraversal;
            // nobody climbs over things while crouched: no step forward for a moment = stand up for a moment
            var here = root.CharacterTransform.position; float t0 = Time.time;
            if (!walking || special || (here - stuckAt).sqrMagnitude > .04f) { stuckAt = here; stuckSince = t0; }
            else if (t0 - stuckSince > (order == Order.Sneak ? 2f : 1f)) { if (!sneak || MayStand(here)) uprightUntil = t0 + 1.6f; stuckSince = t0; ClearWay(here); }
            if (special) uprightUntil = 0f; // over it: down again at once, a standing step is heard
            if (t0 < uprightUntil && (!sneak || MayStand(here))) sneak = false;
            if (sneak && t0 < climbsUntil) { if (special || MayStand(here) || t0 - climbsSince > 15f) sneak = false; else { StopWalking(); Keys[Sneak] = 1; climbsUntil = t0 + 1f; why = "waits to climb up"; return; } } else if (t0 >= climbsUntil) climbsSince = t0;
            if (!special) { Keys[Sneak] = (byte)(sneak ? 1 : 0); Keys[Sprint] = (byte)(run && !sneak && walking ? 1 : 0); }
            float away = who != null ? Apart(root, who) : Apart(root.CharacterTransform.position, goal); if (who != null && away < Near * 2f) toldTries = 0;
            if (!special && away <= (walking ? near : startAgain)) { if (walking) StopWalking(); noWaySince = 0f; return; }
            // a person's own place on the net, as the game's own following uses it: a bare position next to a ladder ends on the ladder itself
            var place = who == null ? null : PlaceOf(who); PathfindingPath path;
            ShortestPathResult found; CloseDeep(true); try { found = place != null ? s.GetPathWithId(pathId, out path, place, .3f, default) : s.GetPathWithId(pathId, out path, goal, .3f, default); } finally { CloseDeep(false); }
            if (found != ShortestPathResult.PathFound && place != null && order == Order.Follow && who.CharacterTransform.position.y < here.y - 1f) // you let yourself down somewhere and nothing else leads there
            {
                dropToo = true; CloseDeep(true); try { if (s.GetPathWithId(pathId, out var after, place, .3f, default) == ShortestPathResult.PathFound && after != null) { found = ShortestPathResult.PathFound; path = after; } } finally { CloseDeep(false); dropToo = false; }
            }
            if (!special && !leapWalks && (order is Order.Wait or Order.Hide or Order.Loot or Order.Open or Order.Sneak or Order.Attack || who != null && order == Order.Follow && RealStance(who) != null) && PlanLeap(here, goal, found == ShortestPathResult.PathFound, order == Order.Follow)) return;
            if (found != ShortestPathResult.PathFound && found != ShortestPathResult.FallbackPathFound || path == null) { if (noWaySince == 0f) noWaySince = Time.time; why += ", no way there"; if (!special) StopWalking(); return; }
            if (found == ShortestPathResult.PathFound) noWaySince = 0f; else { if (noWaySince == 0f) noWaySince = Time.time; why += ", only part of the way"; }
            if (!special && ClimbAhead(path, here)) climbsUntil = t0 + 2.5f;
            t.UpdateCurrentPathfindingTraversalParams(new PathfindingTraversalParams(goal, 1f, new IReadOnlyPathfindingPath(path.Pointer), pathParameters));
            if (!t.TraversingPath) t.TryStartTraversing(); walkTried = Time.time;
            walking = true;
        }

        /// Somebody worth a fight: awake enemies close to the friend or to you. While you sneak only those who already come for one of us, or after a hit.
        static CharacterRoot LookForEnemy(Vector3 my, Vector3 you, bool sneaking)
        {
            CharacterRoot best = null; float least = 99f; bool hit = Time.time - hitAt < 4f, gun = Loaded() is { } g && (g.CurrentLoadedAmmo > 0 || g.CanReload); var all = Enemies();
            onlyGun = gun && known.Count == 0; crowd = all.Count(x => Awake(x.Item2) && (Apart(my, x.Item1.CharacterTransform.position) < TooFar || Apart(you, x.Item1.CharacterTransform.position) < TooFar)); gun &= GunTime;
            foreach (var (r, e) in all)
            {
                if (SleepsOutside(r)) continue; // left alone unless you send it there
                var p = r.CharacterTransform.position; float toMe = Apart(my, p), toYou = Apart(you, p);
                bool awake = Awake(e); float reach = awake ? (gun ? GunFar : FightAround) : sneaking || Hush(r) ? 0f : FightNear;
                if (hit && toMe < FightNear && (awake || !Hush(r)) || toMe < reach && toYou < TooFar || awake && toYou < FightNear && toMe < TooFar) { if (!awake && ShutBetween(my, p) != null) continue; /* calm, and behind a shut door: leave it. Seen in a test: to and fro in front of a locked one */ float d = Mathf.Min(toMe, toYou + 1f); if (d < least) { least = d; best = r; } }
            }
            return best;
        }

        static List<(CharacterRoot, ThreatAiEntity)> Enemies(bool outside = false)
        {
            var o = new List<(CharacterRoot, ThreatAiEntity)>(); var m = game.m_nonPlayableCharacterManager;
            foreach (var kv in m.m_aiManager.m_characterRootToAiEntity)
            {
                var r = kv.Key; if (r == null || r.m_isDisposed || r.Pointer == root.Pointer) continue;
                var e = kv.Value?.TryCast<ThreatAiEntity>(); if (e == null || !outside && Mathf.Abs(r.CharacterTransform.position.z) > 3f || !Hostile(e)) continue; // some only walk in the background
                if (m.m_npcStatuses.TryGetValue(r, out var st) && st.m_model.m_health.Value > 0f) o.Add((r, e));
            }
            return o;
        }

        static bool Hostile(ThreatAiEntity e) => ai.m_faction != null && e.m_faction != null && e.m_faction.Pointer != ai.m_faction.Pointer && (e.m_faction.GetRelationshipForOtherFaction(ai.m_faction)?.m_canDamage ?? false);
        /// It knows about us. One that only heard something can still be killed from behind, the game allows that to the player too.
        static bool Noticed(CharacterRoot r) => !Gone(r) && MindOf(r) is { } e && AlertName(e) is var n && (n.Contains("Aggro") || n.Contains("Frantic"));
        static bool Awake(ThreatAiEntity e) { var n = AlertName(e); return n.Length > 0 && !n.Contains("Unalert") && !n.Contains("Dormant") && !n.Contains("Idle"); }
        static readonly Dictionary<IntPtr, string> alertNames = new();
        static string AlertName(ThreatAiEntity e)
        {
            var t = e.m_alertnessSystem?.CurrentAlertnessType; if (t == null) return "";
            if (!alertNames.TryGetValue(t.Pointer, out var n)) alertNames[t.Pointer] = n = t.name;
            return n;
        }
    }
}
