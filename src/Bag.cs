using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using Il2CppInterop.Runtime;
using Il2CppDRS.Database.Visuals.Inventory;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.FlowContext;
using Il2CppDRS.Game.Location;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Model;
using Il2CppDRS.Model.Inventory;
using Il2CppDRS.Model.Item;
using Il2CppDRS.Model.ShelterCharacter;
using Il2CppDRS.Presentation.UI.Screens;
using Il2CppPikPok.UI;
using FlowManager = Il2CppPikPok.TreeFlowManager.FlowManager;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// <summary>
    /// The friend's own bag. Hold T next to it: the game's window with two bags opens, like at a cupboard.
    /// </summary>
    static unsafe partial class Friend
    {
        const float TradeNear = 2.5f, TradeHold = .6f;
        static float tradeSince;
        static bool tradeDone, bagOpen;

        static Inventory Bag => Here ? status?.m_inventory : null;

        /// null = the bags can be opened now
        static string WhyNoTrade()
        {
            if (!Here || Me == null || Bag == null) return "The friend is not here.";
            if (Apart(root.CharacterTransform.position, Me.CharacterTransform.position) > TradeNear) return "The friend is too far away.";
            if (fighting) return "Not while the friend fights.";
            if (StateName().Contains("Struggle") || StateName().Contains("Downed")) return "Not while a zombie holds the friend.";
            return null;
        }

        static void HoldToTrade()
        {
            bool down = Set.Held(Set.TradeKey);
            HoldToAsk(down);
            if (!down) { tradeSince = 0f; tradeDone = false; return; }
            if (tradeDone || bagOpen || Cursor.visible || Time.timeScale == 0f || Watching || Far(Other) <= Far(root)) return;
            if (WhyNoTrade() != null) { tradeSince = 0f; return; }
            if (tradeSince == 0f) tradeSince = Time.realtimeSinceStartup;
            KeySign(root, Set.TradeKey, (Time.realtimeSinceStartup - tradeSince) / TradeHold);
            if (Time.realtimeSinceStartup - tradeSince < TradeHold) return;
            tradeDone = true; if (WhyNoTrade() == null) OpenBags();
        }

        static string OpenBags()
        {
            if (WhyNoTrade() is { } why) return why;
            var flow = FlowManager.Instance; var visuals = game.m_visualsData; var items = visuals.m_itemVisualDatabase; var stock = game.m_inventoryManager;
            if (flow == null || flow.IsTransitioning) return "busy";
            if (!game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var who)) return "no survivor";
            var model = game.GameModel;
            var context = new InventoryTransferFlowContext(
                new Il2CppSystem.ValueTuple<InventoryModel, InventoryModel>(Bag.m_model, who.m_inventory.m_model), stock.m_balancing, items, visuals.m_equipmentVisualDatabase,
                new Il2CppSystem.ValueTuple<string, string>(BagTitle, Il2CppDRS.Static.InventoryNameConsts.BACKPACK_NAME),
                new Il2CppSystem.ValueTuple<ItemCategoryDisplayRules, ItemCategoryDisplayRules>(items.m_lootPointDisplayRules, items.m_scavengingBackpackDisplayRules),
                new Il2CppSystem.ValueTuple<int, int>(-1, -1), All<Il2CppDRS.Database.Balancing.EquipmentBalancingData>().First(), stock.Cast<Il2CppDRS.Game.Public.PresentationCallbackHandlers.IInventoryScreenCallbackHandler>(), game.m_configsData,
                new ObservableValue<SerializableGuid>(who.m_model.Guid).Cast<IReadOnlyObservableValue<SerializableGuid>>(),
                (Il2CppSystem.Func<SerializableGuid, AShelterCharacterModel>)(Func<SerializableGuid, AShelterCharacterModel>)(g => model.GetSurvivorById(g)),
                (Il2CppSystem.Action)(Action)(() => bagOpen = false), game.PopupCloser);
            bagOpen = true; openedAt = Time.realtimeSinceStartup; flow.TriggerWithContext("Loot", context); return "ok";
        }

        // ---------- the weapon in its hands ----------

        static Il2CppSystem.Collections.Generic.List<InventoryStackModel> Stacks(Inventory b) => b.m_model.m_contents;
        static EquippableItemComponentModel Weapon(InventoryStackModel s) => Held(s, Hold.Melee);

        /// The friend holds the weapon it got last: one for close by, one that shoots. Is that taken away: another one from its bag.
        static void Arm() { if (root?.m_equipment == null || Bag == null || !Leads) return; ArmWith(Hold.Melee, ref known); ArmWith(Hold.Gun, ref knownGuns); }
        static void ArmWith(Hold kind, ref System.Collections.Generic.HashSet<Guid> seen)
        {
            var hands = root.m_equipment; EquippableItemComponentModel first = null, inHand = null, fresh = null; var now = new System.Collections.Generic.HashSet<Guid>();
            foreach (var s in Stacks(Bag))
            {
                var w = Held(s, kind); if (w == null || kind == Hold.Gun && Bag.CountTotal(AmmoOf(w.m_equipmentId).m_ammoItemRequirement.Guid) + LoadedIn(s) == 0) continue; // a gun without ammo stays in the bag
                var g = G(w.m_guid); now.Add(g); if (first == null || kind == Hold.Melee && Hurts(w) > Hurts(first)) first = w; if (hands.IsEquipped(w.Cast<IEquippableInstance>())) inHand = w;
                if (!seen.Contains(g) && (fresh == null || seen.Count > 0 || kind == Hold.Gun || Hurts(w) > Hurts(fresh))) fresh = w; // several at once, at the start of a trip: the best one
            }
            seen = now; var take = fresh ?? inHand ?? first; if (take == null || take.Pointer == inHand?.Pointer) return;
            FriendMod.Log.Msg($"Takes out {WeaponNamed(take.m_equipmentId)?.name ?? "a weapon"}{(inHand == null ? "" : " instead of " + WeaponNamed(inHand.m_equipmentId)?.name)}{(fresh != null ? ", new in the bag" : "")}.");
            hands.EquipOrUnequip(take.Cast<IEquippableInstance>());
        }
        /// In the middle of a fight the weapon broke: out with the next one, between two swings.
        static bool EmptyHanded()
        {
            string state = StateName(); if (state.Contains("Melee") || state.Contains("Execut") || state.Contains("Struggle") || Bag == null || root?.m_equipment == null) return false; bool has = false;
            foreach (var s in Stacks(Bag)) if (Weapon(s) is { } w) { if (InHand(w)) return false; has = true; }
            if (has) FriendMod.Log.Msg("The weapon is gone: takes the next one."); return has;
        }
        static bool InHand(EquippableItemComponentModel w) => root.m_equipment.IsEquipped(w.Cast<IEquippableInstance>());
        static float Hurts(EquippableItemComponentModel w) => WeaponNamed(w.m_equipmentId) is { } kind ? (who == null ? 0f : 1000f * Skill(who, kind)) + Blow(kind).Hurts : 0f;
        static int LoadedIn(InventoryStackModel s) { foreach (var c in s.m_itemModel.m_componentModels) if (c?.TryCast<LoadedAmmoComponentModel>() is { } l) return l.LoadedAmmo; return 0; }
        static System.Collections.Generic.HashSet<Guid> known = new(), knownGuns = new();

        // ---------- the start and the end of a trip ----------

        static Inventory carried; static SerializableGuid ownWeapon; static bool hasOwn, unpacked, counting, unloading; static float nextArm;
        static Inventory Home => game?.m_locationsManager?.GetLocation<ShelterLocation>(game.m_locationsManager.CurrentShelterLocationGuid)?.m_inventory;

        /// It brings only its weapon. The rest of what the game gives such a person would be free food on every trip.
        static void NewBag()
        {
            bagOpen = unpacked = false; if (!Leads) return; // it came with the other player's map
            known.Clear(); knownGuns.Clear(); hasOwn = false; if (Bag == null) return;
            if (who != null) { Bag.RemoveAll(); PackOwn(); NotFound(); }
            else for (int i = Stacks(Bag).Count - 1; i >= 0; i--)
            {
                var s = Stacks(Bag)[i]; if (s == null || s.IsEmpty()) continue;
                if (!hasOwn && Weapon(s) is { } w) { ownWeapon = w.m_guid; hasOwn = true; } else Bag.RemoveStackAtIndex(i);
            }
            Bag.RefreshItemsFromModel(); // the game made these things before the friend had a body, so its weapon would never wear out
            Arm(); Wearing();
        }

        /// What the follower takes along from home is not something found on the trip. The game keeps the same list for your own bag.
        static void NotFound()
        {
            try
            {
                if (Me == null || !game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var me) || me.m_model.m_scavengingResults is not { } list) return;
                int had = list.m_startingItems?.Count ?? -1; list.ProcessStartingInventory(Bag.m_model); FriendMod.Log.Msg($"Things from home: {had} kinds, with the follower's {list.m_startingItems?.Count ?? -1}");
            }
            catch (Exception e) { FriendMod.Complain("List: " + e); }
        }

        /// A weapon that was in the hand already does not count its hits.
        static void Wearing()
        {
            foreach (var s in Bag.m_contents)
                foreach (var c in s?.m_topItemInstance?.m_components ?? new())
                    if (c?.TryCast<Il2CppDRS.Game.Items.Components.DepleteDurabilityOnMeleeAttackComponent>() is { m_weaponModel: null } wear && Weapon(s.m_model) is { } w && root.m_equipment.IsEquipped(w.Cast<IEquippableInstance>()))
                        wear.OnEquipmentChanged(default, default, w.m_equipmentId, w.m_guid);
        }

        static void CarryBag()
        {
            if (Here && Bag != null && !unpacked) carried = status.m_model.m_health.Value > 0f ? Bag : null; else if (wanted && !Here && Me != null) carried = null;
            if (bagOpen && FlowManager.Instance is { IsTransitioning: false } f && f.ActiveState?.name != "Loot" && Time.realtimeSinceStartup - openedAt > 2f) bagOpen = false;
            if (bagWasOpen && !bagOpen) { Arm(); FriendMod.Log.Msg("Bags closed."); }
            bagWasOpen = bagOpen; if (bagOpen) NameBag();
            if (Here && !bagOpen && Time.time > nextArm && (!fighting || EmptyHanded())) { nextArm = Time.time + (fighting ? .3f : 1f); Arm(); }
        }
        static bool bagWasOpen; static float openedAt;

        /// The game looks the title up in its word list, where "Friend" is not in.
        static string BagTitle => who != null ? NameOf(who) : "Friend";
        static void NameBag()
        {
            var screen = All<InventoryTransferScreen>().FirstOrDefault(x => x.gameObject.scene.IsValid() && x.isActiveAndEnabled); if (screen == null) return;
            foreach (var t in screen.GetComponentsInChildren<ASmartText>(true)) if (t.text == "#" + BagTitle) t.text = BagTitle;
        }

        static void PatchBag(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(ScavengingResultsModel), nameof(ScavengingResultsModel.ProcessFoundItems)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(FoundPostfix))));
            h.Patch(AccessTools.Method(typeof(Inventory), nameof(Inventory.TransferAllToOther)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(UnpackPostfix))));
        }

        /// The weapon it came with stays with the friend.
        static void KeepOwnWeapon(Inventory bag)
        {
            for (int i = 0; hasOwn && i < Stacks(bag).Count; i++) if (Weapon(Stacks(bag)[i]) is { } w && Same(w.m_guid, ownWeapon)) { bag.RemoveStackAtIndex(i); hasOwn = false; }
        }

        /// The list of what the trip brought: the friend's bag counts too.
        static void FoundPostfix(ScavengingResultsModel __instance, InventoryModel __0, Il2CppSystem.Collections.Generic.List<InventoryStackModel> __1)
        {
            var bag = carried; if (counting || bag == null && coming.Count == 0 || unpacked || __0 == null || __0.Pointer == bag?.m_model.Pointer) return;
            try
            {
                counting = true; if (coopTrip) { if (Host && !cSkipHome()) CoopHome(m => __instance.ProcessFoundItems(m, __1)); return; }
                KeepOwnWeapon(bag); int was = __instance.m_itemsFound.Count, had = __1?.Count ?? -1; __instance.ProcessFoundItems(bag.m_model, __1);
                FriendMod.Log.Msg($"Found on this trip: {was} kinds, with the friend's bag {__instance.m_itemsFound.Count} ({had}, {__1?.Count ?? -1})");
            }
            catch (Exception e) { FriendMod.Complain("Counting: " + e); }
            finally { counting = false; }
        }

        /// At the end of a trip the game empties your bag into the storage at home. The friend's bag follows, without the weapon it came with.
        static void UnpackPostfix(Inventory __instance, Inventory __0, bool __1)
        {
            try
            {
                var bag = carried; if (unloading || bag == null && coming.Count == 0 || __instance.Pointer == bag?.Pointer || __0 == null || Home is not { } home || home.Pointer != __0.Pointer) return;
                if (coopTrip)
                {
                    if (!Host || cSkipHome()) return;
                    unloading = true;
                    CoopHome(m =>
                    {
                        var box = new Inventory(home.m_owner ?? You?.m_inventory?.m_owner, m, home.m_balancing, home.m_configs, home.m_cyclesPassedProvider, false, home.m_settingsController, home.m_transferRule, false); box.RefreshItemsFromModel();
                        FriendMod.Log.Msg("A friend brings home " + Items(box)); box.TransferAllToOther(home, false);
                    });
                    if (wentOut.Follower is { } f && coming.ContainsKey(G(BodyOf(f)))) BothHome(); coming.Clear(); carried = null; unpacked = true; return;
                }
                carried = null;
                unpacked = true; KeepOwnWeapon(bag);
                FriendMod.Log.Msg("The friend brings home " + Items(bag)); bag.TransferAllToOther(home, false);
            }
            catch (Exception e) { FriendMod.Complain("Unpacking: " + e); }
            finally { unloading = false; }
        }

        static string Items(Inventory b) => $"{b.m_model.m_maxSize} places: " + string.Join(", ", Stacks(b).ToArray().Where(s => s != null && !s.IsEmpty()).Select(s => $"{s.Count}x{ItemName(s.ItemId)}{Wear(s)}"));
        static string Wear(InventoryStackModel s) { foreach (var c in s.m_itemModel?.m_componentModels ?? new()) if (c?.TryCast<Il2CppDRS.Model.Item.DurabilityItemComponentModel>() is { } d) return $"({d.CurrentDurability:0.##}/{d.MaxDurability:0.##})"; return ""; }

        static string BagText()
        {
            if (Bag == null) return "no bag";
            var slots = root.m_equipment?.EquipmentSlotsModel?.m_slots; string held = "";
            if (slots != null) foreach (var kv in slots) if (kv.Value != null) held += $" {ItemName(kv.Value.m_equipmentDataGuid)}";
            return $"friend {Items(Bag)}\nyou {(game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var who) ? Items(who.m_inventory) : "-")}\nholds{held}";
        }

        static readonly System.Collections.Generic.Dictionary<Guid, string> thingNames = new();
        static string ItemName(SerializableGuid g) => thingNames.TryGetValue(G(g), out var n) ? n : All<Il2CppDRS.SerializableGuid.ScriptableObjectGuidProvider>().FirstOrDefault(x => Same(x.Guid, g))?.name is { } found ? thingNames[G(g)] = found : "?";
    }
}
