using Il2CppDRS.Database.Damage;
using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.Database.Visuals.Character;
using Il2CppDRS.Database.Visuals.Npcs;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Equipment;
using Il2CppDRS.Game.Damage.Modification;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Model.Location.NpcSpawning;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// <summary>
    /// The follower's body on the map. The game made it for an NPC, so it can think and find its way. Looks, voice, health, skills, bag and death are the survivor's.
    /// </summary>
    static unsafe partial class Friend
    {
        /// The survivor the body belongs to. null = nobody (a stranger in a test).
        static Survivor who;

        /// The body's number says whose it is, so the other PC knows it too.
        static SerializableGuid BodyOf(Survivor s) { var g = s.m_guid; ((ulong*)&g)[1] = Mark; return g; }
        static Survivor OwnerOf(SerializableGuid body)
        {
            foreach (var s in game.m_survivorManager.m_idToCharacter) { var g = s.Key; if (((ulong*)&g)[0] == ((ulong*)&body)[0]) return s.Value; }
            return null;
        }

        // ---------- looks ----------

        static readonly System.Collections.Generic.Dictionary<Guid, NpcPresentation> looks = new();

        /// A copy of an NPC's look with everything from the survivor in it. The game finds it in its list like all others.
        static void Dress(NpcSpawnModel spawn, Survivor s)
        {
            var all = game.m_visualsData.m_npcPresentationDatabase.m_guidToDefinition; var look = BodyOf(s);
            if (!game.m_visualsData.SurvivorsPresentationDatabase.TryGetValue(s.m_data.Guid, out var his) || his == null) { FriendMod.Log.Warning("No look for " + NameOf(s)); return; }
            if (!looks.TryGetValue(G(look), out var mine) || mine == null)
            {
                if ((!all.TryGetValue(spawn.m_visualGuid, out var like) || like == null) && (like = AnyLook(all)) == null) { FriendMod.Log.Warning("No look to start from."); return; }
                mine = looks[G(look)] = UnityEngine.Object.Instantiate(like); mine.hideFlags = HideFlags.HideAndDontSave; mine.name = "Follower_" + NameOf(s); mine.m_guid = look;
            }
            var a = mine.Cast<ACharacterPresentation>(); var b = his.Cast<ACharacterPresentation>();
            bool Copy(int bit) => (copies & 1 << bit) != 0;
            if (Copy(0)) a.m_visualPrefab = b.m_visualPrefab;
            if (Copy(1)) a.m_animations = b.m_animations;
            if (Copy(2)) { a.m_characterPoolingBlood = b.m_characterPoolingBlood; a.m_characterTypeFmodParamValue = b.m_characterTypeFmodParamValue; a.m_deathEvent = b.m_deathEvent; }
            if (Copy(3)) { a.m_animationEventAudioData = b.m_animationEventAudioData; a.m_characterStateAudioEvents = b.m_characterStateAudioEvents; }
            if (Copy(4)) { a.m_emotingAudioData = b.m_emotingAudioData; a.m_damageReceivedAudioData = b.m_damageReceivedAudioData; a.m_characterStatusAudioData = b.m_characterStatusAudioData; }
            if (Copy(5)) { a.m_struggleGrabberAudio = b.m_struggleGrabberAudio; a.m_struggleVictimAudio = b.m_struggleVictimAudio; }
            all[look] = mine; spawn.m_visualGuid = look; if (Copy(6)) spawn.m_barksGuid = his.BarksGuid;
        }

        /// The other PC made the follower and only this mod knows that look. Everything that shows comes from the survivor, so any person's look is a start.
        static NpcPresentation AnyLook(Il2CppSystem.Collections.Generic.Dictionary<SerializableGuid, NpcPresentation> all)
        {
            NpcPresentation best = null; int points = -1;
            foreach (var p in all) if (p.Value is { } l && l != null && !l.name.StartsWith("Follower_")) { int n = l.name.Contains("Scavenger") ? 2 : l.name.Contains("Human") ? 1 : 0; if (n > points) { points = n; best = l; } }
            return best;
        }

        /// The brain looks for eyes, ears and hands on the model. NPC models have them, survivor models don't. The game asks for them right after this point.
        static void TagPrefix(CharacterRoot __instance)
        {
            try
            {
                if (__instance == null || mySpawn == null || __instance.m_model is not { } m || !IsFriend(m.Guid)) return;
                var bones = __instance.CharacterTransform.GetComponentInChildren<Il2CppDRS.Game.Character.Visual.SkeletonTransforms>(true); if (bones == null) { FriendMod.Log.Warning("The model has no skeleton."); return; }
                var have = bones.GetComponents<Il2CppDRS.Utils.ExposedReferencesContext>().Where(c => c.m_data != null).Select(c => c.m_data.Pointer).ToHashSet(); int added = 0;
                Transform Point(string name, Transform on, Vector3 off)
                {
                    var p = new GameObject(name).transform; p.SetParent(on, false); p.position = on.position + __instance.CharacterTransform.rotation * off; p.rotation = __instance.CharacterTransform.rotation; return p;
                }
                void Add(ScriptableObject data, PropertyName key, Func<Transform> point)
                {
                    if (have.Contains(data.Pointer)) return; var c = bones.gameObject.AddComponent<Il2CppDRS.Utils.ExposedReferencesContext>();
                    c.m_data = data; c.m_dictionary ??= new(); c.SetReferenceValue(key, point()); added++;
                }
                foreach (var d in All<Il2CppDRS.Database.AI.ExposedReferenceContracts.SightSensorExposedReferences>()) Add(d, d.m_eyesRef.exposedName, () => Point("VisionHolder", bones.m_headTransform, new Vector3(0f, .1f, .1f)));
                foreach (var d in All<Il2CppDRS.Database.AI.ExposedReferenceContracts.NoiseSensorExposedReferences>()) Add(d, d.m_earTransform.exposedName, () => bones.m_headTransform);
                foreach (var d in All<Il2CppDRS.Database.AI.ExposedReferenceContracts.TouchSensorExposedReferences>()) Add(d, d.m_touchPosRef.exposedName, () => bones.m_hipsRotateTransform);
                if (added > 0) FriendMod.Log.Msg($"The model got {added} senses.");
            }
            catch (Exception e) { FriendMod.Complain("Senses: " + e); }
        }

        static int copies = -1;

        // ---------- health and skills ----------

        static IntPtr skillsOn;

        /// Once per body: health from the survivor, and what the survivor's skills change.
        static void Embody()
        {
            who = OwnerOf(id); if (who == null) return;
            var life = status.m_model.m_health; var his = who.m_model.m_health;
            life.MaxValue = his.MaxValue; if (Leads) life.Value = his.Value;
            var t = who.m_traitsBalancingData; var traits = who.m_characterTraitSystem;
            if (Leads && t != null && traits != null)
            {
                if (root.m_equipment?.TryCast<CharacterEquipment>() is { } hands) hands.m_equipmentDurabilityModifier = new SurvivorEquipmentDurabilityModifier(traits.Cast<Il2CppDRS.Game.ShelterCharacter.Traits.ICharacterTraitValueRequester>(), t.m_weaponDurabilityLoss).Cast<Il2CppDRS.Game.Character.IEquipmentDurabilityModifier>();
                if (root.m_applyingDamageModifiers?.TryCast<Il2CppSystem.Collections.Generic.List<IApplyingDamageModifier>>() is { } hits) hits.Add(new TraitsDamageModifier(who, root, t.m_weaponDamage, t.m_knockdownAmount, t.m_weaponCritChance).Cast<IApplyingDamageModifier>());
                else FriendMod.Log.Warning("The follower's skills can't change hits.");
                Listening(true);
            }
            try { NoiseLikeYours(who); } catch (Exception e) { FriendMod.Complain("Its noise: " + e.Message); }
            FriendMod.Log.Msg($"The follower is {NameOf(who)}, health {his.Value:0.#}/{his.MaxValue:0.#}");
        }

        static Survivor hears; static Il2CppDRS.Game.GamePhase.AGamePhase hearsIn;
        /// Traits that react to what happens on a trip only listen for the survivor you play. Now also for the follower.
        static void Listening(bool on)
        {
            try
            {
                if (hears is { } before) { hears = null; try { before.m_characterTraitSystem?.DeactivateTraitEventListeners(hearsIn); } catch { } } // after a restart that survivor is gone, and with it what listened
                if (!on || game.m_gameCycleManager.m_currentCycle.m_currentPhase?.TryCast<Il2CppDRS.Game.GamePhase.AGamePhase>() is not { } phase) return;
                who.m_characterTraitSystem.ActivateTraitEventListeners(phase); hears = who; hearsIn = phase;
            }
            catch (Exception e) { FriendMod.Complain("Traits: " + e); }
        }

        /// The survivor's health is the real one. The body shows the same.
        static void SameHealth()
        {
            if (who == null || status?.m_model is not { m_health: { } life }) return; var his = who.m_model.m_health;
            if (Leads) { if (Mathf.Abs(life.Value - his.Value) > .01f) life.Value = his.Value; } else if (Mathf.Abs(life.Value - his.Value) > .01f) his.Value = life.Value;
        }

        // ---------- the bag ----------

        static int Rounds => Mathf.Max(1, Mathf.RoundToInt(N(Set.Rounds)));

        /// At home nobody has anything in the bag. On the way out the follower takes weapons from the storage, after you have packed.
        static void PackOwn()
        {
            if (who.m_inventory != null) { who.m_inventory.RefreshItemsFromModel(); who.m_inventory.TransferAllToOther(Bag, false); }
            if (Home is not { } home) { FriendMod.Log.Warning("No storage found."); return; }
            var rnd = new System.Random();
            var melee = new System.Collections.Generic.List<(SerializableGuid Item, float Skill, float Hurts)>(); var guns = new System.Collections.Generic.List<(SerializableGuid Item, SerializableGuid Ammo, int Full)>();
            foreach (var s in Stacks(home).ToArray())
            {
                if (Weapon(s) is { } w) { var kind = WeaponNamed(w.m_equipmentId); melee.Add((s.ItemId, Skill(who, kind), Blow(kind).Hurts)); }
                else if (Held(s, Hold.Gun) is { } g && AmmoOf(g.m_equipmentId) is { } a && home.CountTotal(a.m_ammoItemRequirement.Guid) >= Rounds) guns.Add((s.ItemId, a.m_ammoItemRequirement.Guid, a.m_ammoCapacity));
            }
            int want = 2, seen = melee.Count; string took = "";
            if (GunSkill(who) && guns.Count > 0)
            {
                var g = guns[rnd.Next(guns.Count)]; int shots = Mathf.Min(home.CountTotal(g.Ammo), Mathf.Max(Rounds, 2 * g.Full));
                if (Take(home, g.Item, 1)) { want = 1; Take(home, g.Ammo, shots); took += $" {ItemName(g.Item)} + {Bag.CountTotal(g.Ammo)}x{ItemName(g.Ammo)}"; }
            }
            // The best weapon first, then a random one, both of the kind it is good at. Only when there is no second one of that kind: any other.
            bool first = true;
            while (want > 0 && melee.Count > 0)
            {
                float top = melee.Max(m => m.Skill); var good = melee.Where(m => m.Skill >= Mathf.Min(top, 1f) - .001f).ToArray();
                var pick = first ? good.OrderByDescending(m => m.Skill).ThenByDescending(m => m.Hurts).First() : good[rnd.Next(good.Length)];
                if (first) melee.RemoveAll(m => Same(m.Item, pick.Item) && melee.Any(o => !Same(o.Item, pick.Item) && o.Skill >= Mathf.Min(top, 1f) - .001f)); melee.Remove(pick);
                if (Take(home, pick.Item, 1)) { took += $" {ItemName(pick.Item)} (skill {pick.Skill:0}, {pick.Hurts:0} a second)"; want--; first = false; }
            }
            if (Set.BringTools.Value) foreach (var tool in new[] { "Lockpick", "BoltCutters" }) // for locked boxes and doors
                if (Stacks(home).ToArray().FirstOrDefault(s => s != null && !s.IsEmpty() && ItemName(s.ItemId) == tool) is { } t && Take(home, t.ItemId, 1)) took += " " + tool;
            took += PackBricks(home);
            FriendMod.Log.Msg($"{NameOf(who)} takes from the storage:{(took == "" ? " nothing" : took)} (it has {seen} melee weapons, {guns.Count} guns with ammo)");
        }

        static float Left(Il2CppDRS.Model.Inventory.InventoryStackModel s) { foreach (var c in s.m_itemModel?.m_componentModels ?? new()) if (c?.TryCast<Il2CppDRS.Model.Item.DurabilityItemComponentModel>() is { } d) return d.CurrentDurability; return 0f; }

        /// The least worn one, with its wear.
        static bool Take(Inventory from, SerializableGuid item, int count)
        {
            int before = Bag.CountTotal(item);
            while (Bag.CountTotal(item) - before < count)
            {
                int best = -1, had = Bag.CountTotal(item); float good = -1f; var all = Stacks(from);
                for (int i = 0; i < all.Count; i++) if (all[i] is { } s && !s.IsEmpty() && Same(s.ItemId, item) && Left(s) > good) { good = Left(s); best = i; }
                if (best < 0) break; from.TransferSingleToOther(best, Bag, false); if (Bag.CountTotal(item) == had) { FriendMod.Log.Warning("The storage did not give " + ItemName(item)); break; }
            }
            return Bag.CountTotal(item) > before;
        }

        static float ReachOf(ADamageableFinderDefinition f) => f.m_originOffsetByDirection + (f.TryCast<CapsuleDamageableFinderDefinition>() is { } c ? c.m_lengthInDamageDirection : f.TryCast<SphereDamageableFinderDefinition>() is { } r ? r.m_sphereRadius : f.TryCast<LineDamageableFinderDefinition>() is { } l ? l.m_distance : 0f);

        /// The first of its normal swings: how far, and how long until it lands.
        static (float Far, float Lands) FirstSwing(WeaponDefinition w)
        {
            foreach (var mode in w.m_modes ?? new(0))
            {
                float far = 0f, lands = 0f;
                foreach (var p in mode?.m_weaponComponentDefinitions ?? new(0))
                {
                    if (p?.TryCast<CharacterMeleeAttackComponentDefinition>()?.m_meleeAttackData is { } m) lands = m.m_timeToDamage;
                    if (p?.TryCast<DamageApplicationComponentDefinition>() is { m_targetFinder: { } f } d && d.m_damageProvider?.TryCast<FactionBasedDamageDefinition>() != null) far = ReachOf(f);
                }
                if (far > 0f && lands > 0f) return (far, lands);
            }
            return (0f, 0f);
        }

        /// What a weapon does in a fight, from the game's own data: how far every one of its normal swings reaches, how much damage a second it does to a zombie, how many one swing hits.
        /// The swings that only knock somebody back belong to a skill and don't count.
        static (float Far, float Hurts, int Many) Blow(WeaponDefinition w)
        {
            float far = 99f, hit = 0f, takes = 0f; int many = 0;
            foreach (var mode in w.m_modes ?? new(0))
            {
                float reach = -1f, time = 0f, does = 0f; int max = 0;
                foreach (var p in mode?.m_weaponComponentDefinitions ?? new(0))
                {
                    if (p?.TryCast<CharacterMeleeAttackComponentDefinition>()?.m_meleeAttackData is { } m) time = m.m_timeToDamage + m.m_damageToEarlyCancelDuration;
                    if (p?.TryCast<DamageApplicationComponentDefinition>() is not { m_targetFinder: { } f } d || d.m_damageProvider?.TryCast<FactionBasedDamageDefinition>() is not { } x) continue;
                    reach = ReachOf(f);
                    does = x.m_defaultDamageDefinition?.MeanDamage ?? 0f; max = f.m_maxTargets;
                }
                if (reach < 0f || time <= 0f || time > 1.6f) continue;
                far = Mathf.Min(far, reach); hit += does; takes += time; many = Mathf.Max(many, max);
            }
            return takes == 0f ? (0f, 0f, 0) : (far, hit / takes, many);
        }

        /// How much better than normal somebody hits with a weapon: all traits that change its damage, chance to kill or knock down.
        static float Skill(Survivor s, WeaponDefinition kind)
        {
            float sum = 0f; var hits = Parts(kind).Select(p => p.TryCast<CharacterMeleeAttackComponentDefinition>()?.m_meleeAttackData).Where(d => d != null).Select(d => G(d.Guid)).ToHashSet(); hits.Add(G(kind.Guid));
            foreach (var m in s.m_model.m_characterTraits)
                foreach (var pair in s.m_traitsBalancingData.GetTraitDefinitionByGuid(m.Guid)?.m_effectPairs ?? new(0))
                {
                    if (pair?.m_effects == null || !Counts(pair.m_conditions, hits)) continue;
                    foreach (var e in pair.m_effects) if (e != null) sum += e.name.StartsWith("Higher") || e.name.Contains("Increased") ? 1f : e.name.StartsWith("Lower") ? -1f : 0f;
                }
            return sum;
        }

        static bool Counts(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppDRS.Utils.SerializableConditions.ASerializableCondition> all, System.Collections.Generic.HashSet<Guid> hits)
        {
            if (all == null) return false;
            foreach (var c in all)
            {
                if (c?.TryCast<Il2CppDRS.Utils.SerializableConditions.OrCondition>() is { } or && Counts(or.m_conditions, hits)) return true;
                if (c?.TryCast<Il2CppDRS.Game.Conditions.Character.IsDamageFrom>() is { m_damageSources: { } from }) foreach (var g in from) if (hits.Contains(G(g))) return true;
            }
            return false;
        }

        static readonly string[] GunSkills = { "Gunslinger", "Marksman", "Sharpshooter" };
        static bool GunSkill(Survivor s) { foreach (var m in s.m_model.m_characterTraits) if (s.m_traitsBalancingData.GetTraitDefinitionByGuid(m.Guid)?.name is { } n && GunSkills.Any(n.Contains)) return true; return false; }

    }
}
