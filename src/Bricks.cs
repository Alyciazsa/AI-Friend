using System;
using System.Linq;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Equipment;
using Il2CppDRS.Game.Character.Equipment.Weaponry;
using Il2CppDRS.Game.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Model.Item;
using IEquippableInstance = Il2CppDRS.Model.IEquippableInstance;
using Il2CppDRS.SerializableGuid;
using Il2CppDRS.Model.Character.Equipment;
using Il2CppDRS.Model.Inventory;
using UnityEngine;

namespace ITDFriend
{
    /// Bricks: thrown with the game's own aim and fire keys. One knocks a zombie down and is heard only 2 m around it. Then the follower runs in and finishes it.
    static unsafe partial class Friend
    {
        const float BrickNear = 2.4f, BrickFar = 6.5f, BrickSpeed = 10f, BrickHand = 1.45f, BrickAims = .55f, BrickAgain = 2.5f, BrickWait = 9f;
        static CharacterRoot brickAt; static float brickSince, brickThrown = -99f; static int brickTries; static IntPtr brickLast;

        static bool IsBrick(WeaponDefinition w) => w.name.StartsWith("ThrowableBrick");
        static (InventoryStackModel Stack, EquippableItemComponentModel Item) Brick()
        {
            if (Bag != null) foreach (var s in Stacks(Bag)) if (Held(s, Hold.Brick) is { } b) return (s, b); return default;
        }
        internal static int Bricks { get { int n = 0; if (Bag != null) foreach (var s in Stacks(Bag)) if (Held(s, Hold.Brick) != null) n += s.Count; return n; } }

        /// From the storage at home, as many as the slider says.
        static string PackBricks(Inventory home)
        {
            int want = Mathf.RoundToInt(N(Set.Bricks)); if (want < 1 || Stacks(home).ToArray().FirstOrDefault(s => Held(s, Hold.Brick) != null) is not { } one) return "";
            var id = one.ItemId; Take(home, id, Mathf.Min(want, home.CountTotal(id))); int got = Bag.CountTotal(id); return got > 0 ? $" {got}x{ItemName(id)}" : "";
        }

        /// Uses it from the bag. The key for things to throw does the same for you.
        static void UseBrick() { var all = Stacks(Bag); for (int i = 0; i < all.Count; i++) if (Held(all[i], Hold.Brick) != null) { Bag.InventoryOwnerUseItemAtIndex(i); return; } }
        static bool BrickInHand() => Stacks(Bag).ToArray().Any(s => Held(s, Hold.Brick) is { } b && root.m_equipment.IsEquipped(b.Cast<IEquippableInstance>()));
        static float brickPick, brickAimed, brickWasX, brickWasAt, brickPace;

        static bool LiesDown(CharacterRoot r) { var m = Moves(r); return m.Contains("Knock") || m.Contains("Prone") || m.Contains("Downed") || m.Contains("GetUp") || m.Contains("Crawl"); }

        /// Where to aim so that it comes down on the chest: the game throws a little higher than it is aimed.
        static Vector2 BrickAim(Vector3 from, Vector3 to)
        {
            float far = Mathf.Abs(to.x - from.x), up = to.y - from.y, best = 99f, pull = -Physics.gravity.y; var aim = new Vector2(Mathf.Sign(to.x - from.x), 0f);
            for (float a = -.6f; a <= .9f; a += .02f)
            {
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var v = new Vector2(d.x, d.y + .25f * (1f - Mathf.Abs(d.y))).normalized * BrickSpeed; float t = far / v.x, miss = Mathf.Abs(v.y * t - .5f * pull * t * t - up); if (miss < best) { best = miss; aim = new Vector2(d.x * Mathf.Sign(to.x - from.x), d.y); }
            }
            return aim;
        }

        /// What throws the brick, once it is in the hand.
        static ProjectileSpawnerComponent Thrower()
        {
            if (root?.m_equipment?.TryCast<CharacterEquipment>()?.m_equipmentTypeToRuntimeEquipment is not { } all) return null;
            foreach (var e in all) if (e.Value?.TryCast<Weapon>() is { m_weaponDefinition: not null } w && IsBrick(w.m_weaponDefinition)) foreach (var list in new[] { w.m_baseWeaponComponents }) if (list != null) foreach (var p in list) if (p?.TryCast<ProjectileSpawnerComponent>() is { } t) return t;
            return null;
        }

        /// The game lets only the survivors you play hit zombies with things thrown. The people of the computer are on another side, and theirs fly through: this brick counts as thrown by one of yours.
        static void ThrowsLikeYou(ProjectileSpawnerComponent hand, CharacterRoot at)
        {
            if (hand.m_parentWeapon is not { m_weaponOwnerFaction: { } side } w || Boss?.m_faction is not { } yours || side.Pointer == yours.Pointer || at.m_faction is not { } theirs) return;
            var r = side.GetRelationshipForOtherFaction(theirs); if (r != null && r.m_canHitWithProjectiles) return;
            FriendMod.Log.Msg($"{side.name} may not hit {theirs.name} with things thrown: throws as {yours.name}."); w.m_weaponOwnerFaction = yours;
        }

        static bool BrickReaches(CharacterRoot at)
        {
            if (Gone(at) || LiesDown(at) || Brick().Item == null || StateName() is var body && (!body.Contains("Grounded") || body.Contains("Jump"))) return false; Vector3 my = root.CharacterTransform.position, p = at.CharacterTransform.position; float d = Mathf.Abs(p.x - my.x);
            return d > BrickNear && d < BrickFar && Mathf.Abs(p.y - my.y) < 1f && Mathf.Abs(p.z) < 1f && ShutBetween(my, p) == null && Clear(my + Vector3.up * BrickHand, p + Vector3.up * 1.2f) && !InTheWay(my + Vector3.up * BrickHand, p + Vector3.up * 1.2f);
        }

        /// Throws one. True: busy with it. Two that miss the same zombie are enough.
        static bool ThrowBrick(CharacterRoot at, float now)
        {
            if (brickAt != null)
            {
                if (Gone(brickAt) || now - brickSince > 4f) { BrickDone(); return false; }
                at = brickAt; StopWalking(); Keys[Sneak] = 0; why = "throws a brick"; var my = root.CharacterTransform.position + Vector3.up * BrickHand; var p = at.CharacterTransform.position + Vector3.up * 1.15f;
                if (brickThrown > brickSince) { Keys[FireKey] = 0; if (now - brickThrown < .45f) return true; BrickDone(); return false; }
                if (now - brickWasAt > .1f) { brickPace = now - brickWasAt < .5f ? Mathf.Clamp((p.x - brickWasX) / (now - brickWasAt), -6f, 6f) : 0f; brickWasX = p.x; brickWasAt = now; }
                float gap = Mathf.Abs(p.x - my.x); if (gap < 1.7f) { BrickDone(); brickThrown = now; return false; } // too near by now: hit it instead
                p.x += Mathf.Clamp(brickPace * (.12f + gap / 10f), -gap * .6f, gap * .6f); // where it will be when the brick gets there
                if (!BrickInHand()) { if (now - brickPick > .35f) { brickPick = now; UseBrick(); } brickAimed = 0f; why = "takes a brick"; if (now - brickSince > 1.5f) { FriendMod.Log.Warning("The brick does not get into the hand."); brickTries = 9; BrickDone(); return false; } return true; } if (brickAimed == 0f) brickAimed = now;
                var hand = Thrower(); if (hand != null) { my = hand.GetLaunchPosition(); ThrowsLikeYou(hand, at); } var aim = BrickAim(my, p); Keys[AimKey] = 1; *(float*)(Keys + AimX) = aim.x; *(float*)(Keys + AimY) = aim.y;
                if (now - brickAimed < BrickAims || !StateName().Contains("Aiming") && now - brickAimed < 1.5f) return true; if (!StateName().Contains("Aiming")) { FriendMod.Log.Warning("The brick can't be aimed: " + StateName()); BrickDone(); brickThrown = now; return false; }
                Keys[FireKey] = 1; brickThrown = now; brickTries++; FriendMod.Log.Msg($"Throws a brick from {At(my)} at {At(p)}, {Bricks} in the bag, hand {(hand == null ? "empty" : $"aims {hand.GetLaunchDirection().x:0.00},{hand.GetLaunchDirection().y:0.00} push {hand.Cast<Il2CppDRS.Game.Public.IProjectileInfoProvider>().InitialSpeed:0.0} mass {hand.Cast<Il2CppDRS.Game.Public.IProjectileInfoProvider>().Mass:0.00}")}, wanted {aim.x:0.00},{aim.y:0.00}, body {StateName()}."); return true;
            }
            if (now - brickThrown < BrickAgain || brickLast == at?.Pointer && brickTries > 1 || !BrickReaches(at)) return false;
            if (brickLast != at.Pointer) { brickLast = at.Pointer; brickTries = 0; } if (aiming) LowerGun(); brickAt = at; brickSince = now; brickAimed = brickWasAt = 0f; return true;
        }
        static void BrickDone() { brickAt = null; if (inputs != null) { Keys[AimKey] = Keys[FireKey] = 0; *(float*)(Keys + AimX) = *(float*)(Keys + AimY) = 0f; } nextArm = 0f; }
        static void ForgetBricks() { brickAt = null; brickLast = IntPtr.Zero; brickTries = 0; brickThrown = -99f; }

        /// A quiet kill that has to wait too long, or one that looks this way: a brick, and then in. Only when nobody else near it is awake.
        static bool BrickInstead(CharacterRoot who, float now)
        {
            if (Gone(who) || Brick().Item == null || AlertName(MindOf(who)).Contains("Dormant") || brickLast == who.Pointer && brickTries > 1) return false; Vector3 my = root.CharacterTransform.position, p = who.CharacterTransform.position;
            if (Mathf.Abs(p.y - my.y) > 1f || ShutBetween(my, p) != null || LeapNow || told.Count > 0) return false;
            if (Enemies().Any(x => x.Item1.Pointer != who.Pointer && x.Item1.CharacterTransform.position is var q && Mathf.Abs(q.y - p.y) < 1.5f && Mathf.Abs(q.z) < 3f && !AlertName(x.Item2).Contains("Dormant") && Mathf.Abs(q.x - p.x) < 7f)) return false;
            bool saw = Awake(who) || Noticed(who); if (!saw && now - orderAt < BrickWait) return false; float side = Mathf.Sign(my.x - p.x); if (!saw && Facing(who) * side < 0f) return false; // it has just turned its back: the knife is better
            if (Mathf.Abs(my.x - p.x) >= BrickFar || !BrickReaches(who)) { if (Mathf.Abs(my.x - p.x) < BrickNear || now - orderAt > 60f) return false; if (Covered(StateName())) { StopWalking(); LeaveCover(now); return true; } if (Mathf.Abs(p.x - my.x) - BrickFar + .8f is var step && FloorTo(my, (int)-side, step) < step - .2f) return false; /* a gap in between: jump first */ why = "gets near enough for a brick"; WalkTo(null, new Vector3(p.x + side * (BrickFar - .8f), p.y, 0f), .2f, .3f, false, !saw); return walking; }
            if (Covered(StateName())) { StopWalking(); LeaveCover(now); why = "comes out"; return true; } if (!ThrowBrick(who, now)) return false; var w = ordered; Give(Order.Attack); target = who; ordered = w; return true;
        }

    }
}
