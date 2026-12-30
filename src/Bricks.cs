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
        const float BrickNear = 2.4f, BrickFar = 6.5f, BrickHand = 1.45f, BrickAims = .55f, BrickAgain = 2.5f, BrickWait = 9f;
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
        static float brickPick, brickAimed, brickWasX, brickWasAt, brickPace, brickFlies = 10f;

        static bool LiesDown(CharacterRoot r) { var m = Moves(r); return m.Contains("Knock") || m.Contains("Prone") || m.Contains("Downed") || m.Contains("GetUp") || m.Contains("Crawl"); }

        static IntPtr partsOf; static Collider headPart, chestPart;
        /// The point on its body to hit: between the middle of the chest and the head, so that a little too high or too low still hits one of the two and never the legs. Where a counter hides the chest: the head.
        /// Taken from the parts the game itself counts hits on, so it fits big ones, bent ones and those that crawl.
        static Vector3 ChestOrHead(CharacterRoot z, Vector3 from)
        {
            if (partsOf != z.Pointer)
            {
                partsOf = z.Pointer; headPart = chestPart = null;
                foreach (var d in z.CharacterTransform.root.GetComponentsInChildren<Il2CppDRS.Game.Damage.DamageCollider>(true)) if (d.Collider is { } c) { if (d.name.StartsWith("Head")) headPart ??= c; else if (d.name.StartsWith("Chest")) chestPart ??= c; }
            }
            var foot = z.CharacterTransform.position; Vector3 chest = chestPart != null ? chestPart.bounds.center : foot + Vector3.up * 1.15f, head = headPart != null ? headPart.bounds.center : foot + Vector3.up * 1.6f;
            bool hidden = Physics.Linecast(new Vector3(from.x, from.y, 0f), new Vector3(chest.x, chest.y, 0f), SeesThroughNot); var at = hidden ? head : Vector3.Lerp(chest, head, .4f); at.z = 0f; return at;
        }

        /// Where to aim so that it comes down on that point. How fast it leaves the hand and how much higher than aimed is what the game says about the thing in the hand.
        static Vector2 BrickAim(ProjectileSpawnerComponent hand, Vector3 from, Vector3 to)
        {
            float speed = ThrowSpeed(hand); var lift = hand.m_definition?.m_directionYAddition;
            float far = Mathf.Abs(to.x - from.x), up = to.y - from.y, best = 99f, pull = -Physics.gravity.y; var aim = new Vector2(Mathf.Sign(to.x - from.x), 0f);
            for (float a = -.6f; a <= .9f; a += .02f)
            {
                var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); var v = new Vector2(d.x, d.y + (lift?.Evaluate(d.y) ?? 0f)).normalized * speed; float t = far / v.x, miss = Mathf.Abs(v.y * t - .5f * pull * t * t - up); if (miss < best) { best = miss; aim = new Vector2(d.x * Mathf.Sign(to.x - from.x), d.y); }
            }
            return aim;
        }

        /// Metres per second: how hard it is thrown, for its weight.
        static float ThrowSpeed(ProjectileSpawnerComponent hand)
        {
            var it = hand.Cast<Il2CppDRS.Game.Public.IProjectileInfoProvider>(); return Mathf.Max(1f, it.InitialSpeed / Mathf.Max(.01f, it.Mass));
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
                at = brickAt; StopWalking(); Keys[Sneak] = 0; why = "throws a brick"; var my = root.CharacterTransform.position + Vector3.up * BrickHand; var p = ChestOrHead(at, my);
                if (brickThrown > brickSince) { Keys[FireKey] = 0; if (now - brickThrown < .45f) return true; BrickDone(); return false; }
                if (now - brickWasAt > .1f) { brickPace = now - brickWasAt < .5f ? Mathf.Clamp((p.x - brickWasX) / (now - brickWasAt), -6f, 6f) : 0f; brickWasX = p.x; brickWasAt = now; }
                float gap = Mathf.Abs(p.x - my.x); if (gap < 1.7f) { BrickDone(); brickThrown = now; return false; } // too near by now: hit it instead
                p.x += Mathf.Clamp(brickPace * (.12f + gap / brickFlies), -gap * .6f, gap * .6f); // where it will be when the brick gets there
                if (!BrickInHand()) { if (now - brickPick > .35f) { brickPick = now; UseBrick(); } brickAimed = 0f; why = "takes a brick"; if (now - brickSince > 1.5f) { FriendMod.Log.Warning("The brick does not get into the hand."); brickTries = 9; BrickDone(); return false; } return true; } if (brickAimed == 0f) brickAimed = now;
                var hand = Thrower(); if (hand == null) return true; my = hand.GetLaunchPosition(); ThrowsLikeYou(hand, at); brickFlies = ThrowSpeed(hand); var aim = BrickAim(hand, my, p); Keys[AimKey] = 1; *(float*)(Keys + AimX) = aim.x; *(float*)(Keys + AimY) = aim.y;
                var goes = hand.GetLaunchDirection(); var wants = new Vector2(aim.x, aim.y + (hand.m_definition?.m_directionYAddition?.Evaluate(aim.y) ?? 0f)).normalized; bool onIt = Mathf.Abs(goes.normalized.y - wants.y) < .05f && goes.x * wants.x > 0f; // the arm follows the aim a little later: only throw when it points there
                if (!onIt && now - brickAimed < 1.5f) return true;
                if (now - brickAimed < BrickAims || !StateName().Contains("Aiming") && now - brickAimed < 1.5f) return true; if (!StateName().Contains("Aiming")) { FriendMod.Log.Warning("The brick can't be aimed: " + StateName()); BrickDone(); brickThrown = now; return false; }
                Keys[FireKey] = 1; brickThrown = now; brickTries++; FriendMod.Log.Msg($"Throws a brick from {At(my)} at {At(p)}, {Bricks} in the bag, hand {(hand == null ? "empty" : $"aims {hand.GetLaunchDirection().x:0.00},{hand.GetLaunchDirection().y:0.00} push {hand.Cast<Il2CppDRS.Game.Public.IProjectileInfoProvider>().InitialSpeed:0.0} mass {hand.Cast<Il2CppDRS.Game.Public.IProjectileInfoProvider>().Mass:0.00}")}, wanted {wants.x:0.00},{wants.y:0.00}, {p.y - at.CharacterTransform.position.y:0.00} m over its feet, body {StateName()}."); return true;
            }
            if (now - brickThrown < BrickAgain || brickLast == at?.Pointer && brickTries > 1 || !BrickReaches(at)) return false;
            if (brickLast != at.Pointer) { brickLast = at.Pointer; brickTries = 0; } if (aiming) LowerGun(); brickAt = at; brickSince = now; brickAimed = brickWasAt = 0f; return true;
        }
        static void BrickDone() { brickAt = null; if (inputs != null) { Keys[AimKey] = Keys[FireKey] = 0; *(float*)(Keys + AimX) = *(float*)(Keys + AimY) = 0f; } nextArm = 0f; }
        static IntPtr brickWay; static float brickWayUntil; // on its way to throw one at that zombie
        static void ForgetBricks() { brickAt = null; brickWay = IntPtr.Zero; brickLast = IntPtr.Zero; brickTries = 0; brickThrown = -99f; }

        /// A quiet kill that has to wait too long, or one that looks this way: a brick, and then in. Only when nobody else near it is awake.
        static bool BrickInstead(CharacterRoot who, float now)
        {
            if (Gone(who) || Brick().Item == null || AlertName(MindOf(who)).Contains("Dormant") || brickLast == who.Pointer && brickTries > 1) return false; Vector3 my = root.CharacterTransform.position, p = who.CharacterTransform.position;
            if (Mathf.Abs(p.y - my.y) > 1f || ShutBetween(my, p) != null || LeapNow || told.Count > 0) return false;
            if (Enemies().Any(x => x.Item1.Pointer != who.Pointer && x.Item1.CharacterTransform.position is var q && Mathf.Abs(q.y - p.y) < 1.5f && Mathf.Abs(q.z) < 3f && !AlertName(x.Item2).Contains("Dormant") && Mathf.Abs(q.x - p.x) < 7f)) return false;
            bool saw = Awake(who) || Noticed(who); if (!saw && now - orderAt < BrickWait) return false; float side = Mathf.Sign(my.x - p.x); if (!saw && Facing(who) * side < 0f && (brickWay != who.Pointer || now > brickWayUntil)) return false; // it has just turned its back: the knife is better. But once on the way to throw it goes on: seen in a test, it crept closer whenever the zombie looked, and went back hiding whenever it looked away
            if (Mathf.Abs(my.x - p.x) >= BrickFar || !BrickReaches(who)) { if (Mathf.Abs(my.x - p.x) < BrickNear || now - orderAt > 60f) return false; if (Covered(StateName())) { StopWalking(); LeaveCover(now); return true; } if (Mathf.Abs(p.x - my.x) - BrickFar + .8f is var step && FloorTo(my, (int)-side, step) < step - .2f) return false; /* a gap in between: jump first */ if (brickWay != who.Pointer || now > brickWayUntil + 5f) { brickWay = who.Pointer; brickWayUntil = now + 8f; }
                bool runs = !saw && Facing(who) * side < 0f && StepFar(true) + .5f < BrickFar - .8f && !Hush(who); why = "gets near enough for a brick"; WalkTo(null, new Vector3(p.x + side * (BrickFar - .8f), p.y, 0f), .2f, .3f, runs, !saw && !runs); return walking; }
            if (Covered(StateName())) { StopWalking(); LeaveCover(now); why = "comes out"; return true; } if (!ThrowBrick(who, now)) return false; var w = ordered; Give(Order.Attack); target = who; ordered = w; return true;
        }

    }
}
