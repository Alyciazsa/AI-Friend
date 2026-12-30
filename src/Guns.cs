using System;
using System.Linq;
using HarmonyLib;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.AI.RangedAttackSystem;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Equipment;
using Il2CppDRS.Game.Character.Equipment.Weaponry;
using Il2CppDRS.Game.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Model.Character.Equipment;
using Il2CppDRS.Model.Inventory;
using Il2CppDRS.Model.Item;
using Il2CppDRS.SerializableGuid;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace ITDFriend
{
    /// Guns in the hands of the friend: which one it holds, its ammo, and who uses ammo up.
    static unsafe partial class Friend
    {
        [Flags] enum Hold { None, Melee = 1, Gun = 2, Brick = 4 }
        static readonly System.Collections.Generic.Dictionary<Guid, Hold> armsKinds = new();

        static Hold KindOf(SerializableGuid g)
        {
            if (armsKinds.TryGetValue(G(g), out var known)) return known;
            var w = All<WeaponDefinition>().FirstOrDefault(x => Same(x.Guid, g)); if (w == null) return armsKinds[G(g)] = Hold.None;
            var k = Hold.None;
            bool ammo = false, reload = false; // things to throw have ammo too (themselves), but nothing to reload
            foreach (var p in Parts(w)) { if (p.TryCast<StealthExecutionComponentDefinition>() != null) k |= Hold.Melee; ammo |= p.TryCast<AmmoComponentDefinition>()?.m_ammoItemRequirement != null; reload |= p.TryCast<ReloadComponentDefinition>() != null; }
            if (ammo && reload) k |= Hold.Gun; if (IsBrick(w)) k |= Hold.Brick;
            return armsKinds[G(g)] = k;
        }

        static EquippableItemComponentModel Held(InventoryStackModel s, Hold kind)
        {
            if (s == null || s.IsEmpty() || s.m_itemModel?.m_componentModels == null) return null;
            foreach (var c in s.m_itemModel.m_componentModels) if (c?.TryCast<EquippableItemComponentModel>() is { } e && (KindOf(e.m_equipmentId) & kind) != 0) return e;
            return null;
        }

        /// A look through all things that are loaded takes as long as a whole picture of the game, so what was found is remembered. Between two trips the game loads its kinds again: an empty shell is looked up anew.
        static readonly System.Collections.Generic.Dictionary<Guid, WeaponDefinition> weaponKinds = new();
        static WeaponDefinition WeaponNamed(SerializableGuid g)
        {
            if (weaponKinds.TryGetValue(G(g), out var w) && w != null && w.m_baseComponentDefinitions != null) return w;
            foreach (var x in All<WeaponDefinition>()) if (!weaponKinds.TryGetValue(G(x.Guid), out var had) || had == null || had.m_baseComponentDefinitions == null) weaponKinds[G(x.Guid)] = x;
            return weaponKinds.TryGetValue(G(g), out w) && w != null ? w : null;
        }
        static AmmoComponentDefinition AmmoOf(SerializableGuid weapon) => WeaponNamed(weapon) is { } w ? Parts(w).Select(p => p.TryCast<AmmoComponentDefinition>()).FirstOrDefault(p => p != null) : null;

        /// The gun in its hands, and the ammo part of it.
        static AmmoComponent Loaded()
        {
            if (root?.m_equipment?.TryCast<CharacterEquipment>()?.m_equipmentTypeToRuntimeEquipment is not { } all) return null;
            foreach (var e in all) if (e.Value?.TryCast<Weapon>() is { m_baseWeaponComponents: { } parts }) foreach (var p in parts) if (KindOf(e.Value.TryCast<Weapon>().m_weaponDefinition.Guid).HasFlag(Hold.Gun) && p?.TryCast<AmmoComponent>() is { m_definition: not null } a) return a;
            return null;
        }

        static IAiRangedAttackSystem Ranged => ai?.m_rangedAttackSystem;

        /// Only people you play use ammo up. The follower takes it from your storage, so it counts for the follower too.
        static void ConsumesPostfix(WeaponAmmoProvider __instance, ref bool __result) { if (!__result && __instance.m_root != null && root != null && __instance.m_root.Pointer == root.Pointer) __result = true; }

        static void PatchGuns(HarmonyLib.Harmony h) =>
            h.Patch(AccessTools.PropertyGetter(typeof(WeaponAmmoProvider), nameof(WeaponAmmoProvider.ConsumesAmmo)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(ConsumesPostfix))));

        // ---------- shooting ----------

        const int AimKey = 0x13, AimX = 0x14, AimY = 0x18, FireKey = 0x1C, ReloadKey = 0x1F;
        const float GunNear = 1.8f, GunFar = 9f, ShotPause = .9f;
        static int Crowd => Mathf.Max(1, Mathf.RoundToInt(N(Set.Crowd)));
        const float CrowdNear = .9f; // in a crowd there is always one close by
        static float apart;
        static int crowd; static bool onlyGun;

        /// The follower likes the melee weapon much better: quiet, and it saves ammo. The gun is for a crowd, 4 or more that have noticed one of you,
        /// or when there is nothing else to hit with.
        static bool GunTime => crowd >= Crowd || onlyGun;
        static bool aiming; static float aimSince, shotAt, reloadAt;

        static void LowerGun() { if (!aiming) return; aiming = false; if (inputs == null) return; Keys[AimKey] = Keys[FireKey] = Keys[ReloadKey] = 0; *(float*)(Keys + AimX) = *(float*)(Keys + AimY) = 0f; }

        /// Shoots at somebody who is awake and not close yet. Close by it uses the other weapon, that is quicker and saves ammo.
        static bool Shoot(CharacterRoot at, float now)
        {
            if (!GunTime || Loaded() is not { } gun || at == null || gun.CurrentLoadedAmmo == 0 && !gun.CanReload) { LowerGun(); return false; }
            Vector3 my = root.CharacterTransform.position + Vector3.up * 1.35f, p = at.CharacterTransform.position + Vector3.up * 1.25f, way = p - my; float d = way.magnitude;
            apart = d; if (d < (crowd >= Crowd ? CrowdNear : GunNear) || d > GunFar || Mathf.Abs(way.y) > Mathf.Abs(way.x) || !Clear(my, p)) { LowerGun(); return false; }
            StopWalking(); Keys[Sneak] = 0; Keys[FireKey] = Keys[ReloadKey] = 0;
            if (!aiming) { aiming = true; aimSince = now; }
            way /= d; Keys[AimKey] = 1; *(float*)(Keys + AimX) = way.x; *(float*)(Keys + AimY) = way.y; why = "aims";
            if (gun.CurrentLoadedAmmo == 0) { why = "reloads"; if (now - reloadAt > 1f) { reloadAt = now; Keys[ReloadKey] = 1; } return true; }
            if (now - aimSince < .5f || now - shotAt < ShotPause || InTheWay(my, p)) return true;
            shotAt = now; Keys[FireKey] = 1; why = "shoots"; return true;
        }

        static float calmFrom;
        /// Fills the magazine when nobody is around: when it is empty, or not full after a fight.
        static bool TopUp(bool sneaking, float now)
        {
            if (sneaking || Speed(Boss) > .2f || Loaded() is not { } gun || gun.CurrentLoadedAmmo >= gun.m_definition.m_ammoCapacity || !gun.CanReload) { calmFrom = now; return false; }
            if (now - calmFrom < 1.5f) return false;
            StopWalking(); Keys[Sneak] = 0; if (!aiming) { aiming = true; aimSince = now; }
            Keys[AimKey] = 1; Keys[FireKey] = Keys[ReloadKey] = 0; *(float*)(Keys + AimX) = Facing(root); *(float*)(Keys + AimY) = -.15f; why = "reloads";
            if (now - aimSince > .4f && now - reloadAt > 1f) { reloadAt = now; Keys[ReloadKey] = 1; }
            return true;
        }
        static float Speed(CharacterRoot r) => r?.Motor == null ? 0f : r.Motor.Velocity.magnitude;

        /// Not through you.
        static bool InTheWay(Vector3 my, Vector3 p)
        {
            if (Boss == null) return false; var you = Boss.CharacterTransform.position + Vector3.up; float t = (you.x - my.x) / (p.x - my.x);
            return t > 0f && t < 1f && Mathf.Abs(you.y - Mathf.Lerp(my.y, p.y, t)) < 1f && StanceOf(Boss) != Il2CppDRS.Game.Character.States.MotorControls.CharacterStance.Sneaking;
        }

        static bool Clear(Vector3 a, Vector3 b)
        {
            var mine = root == null || root.m_isDisposed ? null : root.CharacterTransform; // none yet while they come in
            foreach (var h in Physics.RaycastAll(a, b - a, Vector3.Distance(a, b), ~0, QueryTriggerInteraction.Ignore))
                if (h.collider != null && (mine == null || !h.collider.transform.IsChildOf(mine)) && h.collider.GetComponentInParent<Il2CppPikPok.Core.GameObjectPool.Poolable>() == null) { blockedBy = h.collider.name; return false; }
            blockedBy = ""; return true;
        }
        static string blockedBy = "";

    }
}
