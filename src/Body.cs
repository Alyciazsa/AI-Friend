using System;
using System.Linq;
using System.Text;
using Il2CppDRS.Database.Character.CharacterData.NPC;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Database.Character.Status;
using Il2CppDRS.Database.Damage;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Equipment.Weaponry;
using Il2CppDRS.Game.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Game.Character.Status;
using Il2CppDRS.SerializableGuid;
using Il2CppDRS.Model;
using UnityEngine;

namespace ITDFriend
{
    /// <summary>Health, stamina and damage of the friend: the same rules as for a survivor you play.</summary>
    static unsafe partial class Friend
    {
        static IntPtr bodyOf;

        /// The game treats people like the friend as enemies: the difficulty for enemies counts for them, hits can knock them
        /// down and theirs never knock a zombie down. The friend gets the numbers of a survivor instead. Runs on both PCs.
        static void SameBody()
        {
            if (status?.m_model is not { m_health: { } life } m || Me == null) return;
            if (bodyOf != m.Pointer && game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var who) && who?.m_data is { } d)
            {
                bodyOf = m.Pointer; bool full = life.Value >= life.MaxValue; if (Friend.who == null) { life.MaxValue = d.m_maxHealth; if (full && Leads) life.Value = life.MaxValue; }
                if (d.m_knockdownData is { } down && status.m_knockdownStatus is { } k && m.m_knockdown != null)
                {
                    k.m_data = down; m.m_knockdown.MaxValue = down.m_knockdownThreshold; k.m_inverseMaxThreshold = 1f / down.m_knockdownThreshold;
                }
            }
            if (Me.Faction == null || root.m_equipment?.TryCast<Il2CppDRS.Game.Character.Equipment.CharacterEquipment>()?.m_equipmentTypeToRuntimeEquipment is not { } hands) return;
            var side = Me.Faction.Guid;
            foreach (var kv in hands)
            {
                if (kv.Value?.TryCast<Weapon>() is not { } w) continue;
                foreach (var c in w.m_baseWeaponComponents ?? new()) SameHit(c, side);
                foreach (var x in w.m_weaponModes ?? new()) foreach (var c in x?.m_weaponComponents ?? new()) SameHit(c, side);
            }
        }

        static void SameHit(AWeaponComponent c, SerializableGuid side)
        {
            if (c?.TryCast<DamageApplicationComponent>() is not { m_definition: { m_damageProvider: { } p } } hit) return;
            var like = p.GetDamageDefinition(side); if (like != null && like.Pointer != hit.m_damageDefinition?.Pointer) hit.m_damageDefinition = like;
        }

        /// The difficulty setting "damage taken" counts for the friend like for you.
        static void HurtPrefix(NpcStatus __instance, Il2CppDRS.Game.Damage.Damage __0, out float __state)
        {
            __state = -1f; // an error in here would take the hit away from whoever it was for, so nothing may get out
            try
            {
                // Only while the follower is there. After its trip what is left of it is old: a zombie that dies on your next one has nothing to do with it.
                if (__0 == null || __instance == null || !Here || !Leads || status == null || __instance.Pointer != status.Pointer) return;
                if (status.m_immunityStatus?.IsDamageImmune(__0) == true) return; // in a dodge: the game turns this hit away, so the survivor's own body must not get it either
                float full = __0.m_damageAmount;
                if (Friend.who is { m_model.m_health: { } life } he) // the survivor's own body takes the hit, with armour, traits, injuries and difficulty; the NPC's shows the same
                {
                    if (hers != null) { __state = full; HitWhileDown(hers, full); __0.m_damageAmount = 0f; return; }
                    float had = life.Value; __state = full; he.DRS_Game_Damage_IDamageReceiver_Damage(__0); __0.m_damageAmount = Mathf.Max(0f, had - life.Value); return;
                }
                if (Me is { } me && game?.m_survivorManager is { } all && all.TryGetSurvivorFromCharacterRoot(me, out var you) && you?.m_settingsController is { } set && set.TryGetSettingValue<float>("drs.difficulty.player_damage_taken", out var part)) { __state = full; __0.m_damageAmount = full * part; }
            }
            catch (Exception e) { FriendMod.Complain("A hit: " + e); }
        }
        static void HurtPostfix(Il2CppDRS.Game.Damage.Damage __0, float __state) { if (__0 != null && __state >= 0f) __0.m_damageAmount = __state; } // the same hit may go on to somebody else

        /// What a weapon can do.
        static System.Collections.Generic.IEnumerable<AWeaponComponentDefinition> Parts(WeaponDefinition w)
        {
            foreach (var c in w.m_baseComponentDefinitions ?? new(0)) if (c != null) yield return c;
            foreach (var m in w.m_modes ?? new(0)) foreach (var c in m?.m_weaponComponentDefinitions ?? new(0)) if (c != null) yield return c;
        }

    }
}
