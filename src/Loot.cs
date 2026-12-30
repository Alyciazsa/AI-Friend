using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Il2CppDRS.Game.Environment.Interactable.Module.UnlockModule;
using Il2CppInterop.Runtime;
using Il2CppDRS.Database.Items;
using Il2CppDRS.Database.Visuals.Inventory;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Mode;
using Il2CppDRS.Game.Environment.Interactable.Module.InventoryProviderModule;
using Il2CppDRS.Game.Environment.Interactable.Response;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Inventory;
using Il2CppPikPok.TreeFlowManager;
using Il2CppDRS.SerializableGuid;
using UnityEngine;

namespace ITDFriend
{
    /// Searching boxes: a click on one, or by itself when it comes past one. The friend uses the box the way the game does it, with the same time and the same noise,
    /// and puts what it may take into its own bag. The rest stays in the box.
    static unsafe partial class Friend
    {
        /// Something to search. Quick: a single thing that lies there. The others open like a cupboard.
        sealed class Box { public Interactable It; public Inventory Bag; public bool Quick; public float Left, Right; public Vector3 At; public bool Tried; public float YoursSince; }

        static readonly List<Box> boxes = new(), toSearch = new(); static int boxCount = -1; static float boxesNext, searchAt, searchBy; static bool byItself;

        static void ForgetBoxes() { boxes.Clear(); toSearch.Clear(); boxCount = -1; searchAt = 0f; emptying = null; byItself = false; clearing = null; }

        static void FindBoxes()
        {
            if (Time.realtimeSinceStartup < boxesNext) return; boxesNext = Time.realtimeSinceStartup + .5f;
            var all = game?.m_interactableManager?.m_allInteractables; if (all == null) { boxes.Clear(); boxCount = -1; return; } if (all.Count == boxCount) return; boxCount = all.Count;
            var known = new Dictionary<IntPtr, Box>(); foreach (var b in boxes) known[b.It.Pointer] = b; boxes.Clear(); locks.Clear(); covers.Clear(); Dictionary<IntPtr, Bounds> zones = null;
            for (int i = 0; i < all.Count; i++)
            {
                var it = all[i]; if (it?.m_model == null || it.m_modules == null || it.m_interactableObject == null) continue; Inventory bag = null;
                foreach (var m in it.m_modules) if (m.Value?.TryCast<InteractableInventoryModule>()?.m_inventory is { m_model: not null } x) { bag = x; break; }
                if (bag == null) { if (it.m_unlockModule?.TryCast<IUnlockWithItemModule>() != null) locks.Add(it); if (Opens(it)) covers.Add((it, CirclesOf(it))); continue; } bool use = false, quick = false; foreach (var s in it.m_states) if (UseOf(s, out bool q) != null) { use = true; quick |= q; } if (!use) continue; zones ??= Zones();
                var at = it.m_interactableObject.transform.position; var b = new Box { It = it, Bag = bag, Quick = quick, At = at, Left = at.x - .5f, Right = at.x + .5f, Tried = known.TryGetValue(it.Pointer, out var old) && old.Tried, YoursSince = old?.YoursSince ?? 0f };
                if (zones.TryGetValue(it.m_interactableObject.Pointer, out var z)) { b.Left = Mathf.Min(z.min.x, at.x - .4f); b.Right = Mathf.Max(z.max.x, at.x + .4f); }
                boxes.Add(b);
            }
        }

        /// How far each thing reaches: where the game lets somebody use it.
        static Dictionary<IntPtr, Bounds> Zones()
        {
            var o = new Dictionary<IntPtr, Bounds>();
            foreach (var t in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<InteractableObjectTrigger>(), FindObjectsSortMode.None))
            {
                var x = t.Cast<InteractableObjectTrigger>(); if (x.GetComponent(Il2CppType.Of<Collider>())?.TryCast<Collider>() is not { } c || x.m_interactableObjects == null) continue;
                foreach (var it in x.m_interactableObjects) if (it != null) o[it.Pointer] = c.bounds;
            }
            return o;
        }

        /// The way of using a thing that gives what is in it. Null: it has none in this state.
        static InteractableState.ModeBehaviourSet UseOf(InteractableState s, out bool quick)
        {
            quick = false; if (s?.m_modeBehaviourSets == null) return null;
            foreach (var set in s.m_modeBehaviourSets) if (set?.m_responses != null) foreach (var r in set.m_responses)
                { if (r?.TryCast<LootPointResponse>() != null) return set; if (r?.TryCast<AutoTransferInventoryResponse>() != null) { quick = true; return set; } }
            return null;
        }

        static bool Searched(Box b) => b.It.m_model == null || b.It.m_model.m_hasBeenInteractedWith;
        static bool Usable(Box b) => b.It.m_model != null && b.It.m_interactableObject != null && b.Bag.m_model != null && UseOf(b.It.m_activeState, out _) != null && !(Searched(b) && b.Bag.IsEmpty());
        static bool Locked(Box b) => LockOf(b) != null;
        /// The lock on a box. In a car it is a thing of its own, at the same place as what is in the car; you don't see that one until the car is open.
        static Interactable LockOf(Box b)
        {
            if (b.It.m_unlockModule is { } u && u.IsLocked(root)) return b.It;
            foreach (var l in locks) if (l.m_model != null && l.m_interactableObject != null && l.m_interactableObject.transform.position is var p && Mathf.Abs(p.x - b.At.x) < .5f && Mathf.Abs(p.y - b.At.y) < .5f && l.m_unlockModule is { } o && o.IsLocked(root)) return l;
            return null;
        }
        /// The door of a car and things like it: used once, it switches something in the map and its circle goes away. What is behind it has a circle of its own at the same place, and that one is there from the start.
        /// So as long as the circle of the door is there, the door comes first.
        static Interactable CoverOf(Box b)
        {
            foreach (var (l, circles) in covers) if (l.m_model != null && l.m_interactableObject != null && l.m_interactableObject.transform.position is var p && Mathf.Abs(p.x - b.At.x) < .5f && Mathf.Abs(p.y - b.At.y) < .5f && circles.Any(c => c != null && c.isActiveAndEnabled && c.m_isEnabled)) return l;
            return null;
        }
        static readonly List<(Interactable It, List<InteractableObjectTrigger> Circles)> covers = new();
        static bool Opens(Interactable it)
        {
            foreach (var st in it.m_states) if (st?.m_modeBehaviourSets != null) foreach (var set in st.m_modeBehaviourSets) if (set?.m_responses != null)
            {
                bool switches = false, other = false; foreach (var r in set.m_responses) { if (r?.TryCast<UnityEventResponse>()?.m_eventWrapper?.m_event is { } e && e.GetPersistentEventCount() > 0) switches = true; else if (r?.TryCast<PlayAnimationClipResponse>() == null && r?.TryCast<PlayAudioResponse>() == null) other = true; }
                if (switches && !other) return true; // doors, talks and finds do something else as well
            }
            return false;
        }
        static List<InteractableObjectTrigger> CirclesOf(Interactable it)
        {
            var o = new List<InteractableObjectTrigger>(); foreach (var t in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<InteractableObjectTrigger>(), FindObjectsInactive.Include, FindObjectsSortMode.None)) { var x = t.Cast<InteractableObjectTrigger>(); if (x.m_interactableObjects != null) foreach (var q in x.m_interactableObjects) if (q != null && q.Pointer == it.m_interactableObject.Pointer) { o.Add(x); break; } }
            return o;
        }
        static readonly List<Interactable> locks = new();
        static Box unlocks; static float unlockedAt = -9f;
        /// The game's own count of empty places only works for bags that have been opened on screen.
        static bool Full { get { if (Bag == null) return true; int n = 0; foreach (var s in Stacks(Bag)) if (s != null && !s.IsEmpty()) n++; return n >= Bag.m_model.m_maxSize; } }

        /// The box on this place of the map.
        static Box BoxAt(Vector3 at)
        {
            FindBoxes(); Box best = null; float least = 99f;
            foreach (var b in boxes) { float d = Mathf.Abs(at.x - b.At.x); if (d < least && at.x > b.Left - .1f && at.x < b.Right + .1f && at.y > b.At.y - .3f && at.y < b.At.y + 2f && Usable(b)) { least = d; best = b; } }
            return best;
        }

        // ---------- the work ----------

        const float SeeBox = 4.5f, BoxFromYou = 8f, Danger = 10f, WayMost = 40f;

        /// One more box. Clicks on several boxes are done one after the other.
        static void Search(Box b, bool alone)
        {
            bool more = order == Order.Loot && !byItself && !alone; if (!more) { Stop(); toSearch.Clear(); byItself = alone; searchAt = 0f; searchBy = lootWaySince = Time.time; }
            if (!toSearch.Any(x => x.It.Pointer == b.It.Pointer)) toSearch.Add(b); if (!more) Give(Order.Loot);
        }

        static bool Threat(Vector3 my) => Enemies().Any(x => x.Item1.CharacterTransform.position is var p && Mathf.Abs(p.z) < 3f && (Apart(my, p) < Danger && !AlertName(x.Item2).Contains("Dormant") || Noticed(x.Item1) && Apart(my, p) < Danger * 2f));

        /// Comes past a box nobody has looked into yet: search it, when it is allowed to and nothing dangerous is near.
        static bool LookAround(Vector3 my, Vector3 you, CharacterRoot me)
        {
            if (!Set.AutoLoot.Value || Time.time < aroundNext || Full) return false; aroundNext = Time.time + .5f; FindBoxes(); if (boxes.Count == 0 || StanceOf(me) == Il2CppDRS.Game.Character.States.MotorControls.CharacterStance.Speeding) return false;
            Box best = null; float least = SeeBox; var other = Other;
            foreach (var b in boxes)
            {
                float d = Apart(my, b.At); if (d >= least || b.Tried || Searched(b) || Apart(you, b.At) > BoxFromYou || !Usable(b) || LockOf(b) is { } shut && !((Set.AutoTools.Value || Set.BringTools.Value) && shut.m_unlockModule.CanUnlock(root))) continue;
                if (Apart(you, b.At) < 1.1f || other != null && Apart(other.CharacterTransform.position, b.At) < 1.1f) // you stand there: you go first, but it does not wait forever
                {
                    if (b.YoursSince == 0f) b.YoursSince = Time.time; if (Time.time - b.YoursSince < 2.5f || OpenHere(b) || cBoxBusy != null && cBoxBusy(b.Bag)) continue;
                }
                else b.YoursSince = 0f;
                least = d; best = b;
            }
            if (best == null || Threat(my)) return false; Search(best, true); return true;
        }
        static float aroundNext, lootWaySince; static Vector3 lootWay; const float StandMost = 7f;

        static void LootThere(Vector3 my, bool sneaking, float now)
        {
            if (toSearch.Count == 0) { Give(Order.Follow); return; }
            var b = toSearch[0];
            if (emptying != null && emptying != b) ShutBox();
            if (emptying == b)
            {
                StopWalking(); Keys[Sneak] = (byte)(sneaking || now - sneakSeen < 1f ? 1 : 0); why = "takes things out"; if (now < takeNext) return; takeNext = now + TakeOne; bool more = false;
                try { more = b.It.m_model != null && b.Bag.m_model != null && TakeNext(b); } catch (Exception e) { FriendMod.Complain("Taking things: " + e); }
                if (!more) { var word = Found(); ShutBox(); Next(b, word); } return;
            }
            if (!Usable(b)) { Next(b, searchAt > 0f || byItself ? null : "Nothing left"); return; }
            if (byItself && Threat(my)) { Stop(); toSearch.Clear(); Give(Order.Follow); return; }
            float off = Apart(my, b.At);
            if (off > .5f && pressing == null)
            {
                if (Apart(my, lootWay) > .3f) { lootWay = my; lootWaySince = now; } if (now - lootWaySince > StandMost) { Next(b, "Can't get there"); return; }
                Stop(); why = "goes to search"; if (now - searchBy > WayMost) { Next(b, "Can't get there"); return; }
                bool crouch = sneaking || now - sneakSeen < 1f; WalkTo(null, b.At, .3f, .45f, off > RunFrom && !crouch, crouch); return;
            }
            StopWalking(); Keys[Sneak] = (byte)(sneaking || now - sneakSeen < 1f ? 1 : 0); why = "searches";
            var shut = LockOf(b); bool locked = shut != null; if (locked && !shut.m_unlockModule.CanUnlock(root)) { Speak(Talk.Locked, 3f); Next(b, LockedWord(shut)); return; }
            var cover = locked ? null : CoverOf(b); if (cover != null) shut = cover;
            // Three steps, as you do it, each when its circle is there: the lock, which uses up the tool, the door, and then what is inside.
            if (locked) unlocks = b; else if (unlocks == b) { unlocks = null; Stop(); presses = 0; unlockedAt = searchAt = lootWaySince = now; FriendMod.Log.Msg($"Opened the lock at {At(b.At)}."); return; }
            if (now >= unlockedAt && now - unlockedAt < .8f) return;
            var state = b.It.m_activeState; var use = UseOf(state, out _); if (searchAt == 0f) { searchAt = now; presses = 0; Speak(Talk.Searching, 6f); }
            if (pressing == null && (OpenHere(b) || cBoxBusy != null && cBoxBusy(b.Bag))) return; // somebody has it open: when they are done
            if (b.Quick && !locked && !Stacks(b.Bag).ToArray().Any(s => s != null && !s.IsEmpty() && Wanted(s.ItemId))) { Next(b, b.Bag.IsEmpty() ? null : "Not on their list"); return; } // it would be gone from its place
            if (locked) why = "opens the lock"; else if (cover != null) why = "opens the door"; if (pressing == null) hadBefore = Stacks(Bag).ToArray().Where(s => s != null && !s.IsEmpty()).GroupBy(s => G(s.ItemId)).ToDictionary(g => g.Key, g => Bag.CountTotal(g.First().ItemId));
            switch (Press(shut ?? b.It, now))
            {
                case Pressed.Unlocked: FriendMod.Log.Msg($"Opened the lock at {At(b.At)}."); searchAt = lootWaySince = now; return;
                case Pressed.Used when shut != null: FriendMod.Log.Msg($"Opened the {(locked ? "lock" : "door")} at {At(b.At)}."); unlocks = null; unlockedAt = searchAt = lootWaySince = now; presses = 0; return; // that was the lock or the door, not what is behind it
                case Pressed.Used: Opened(b, now); return;
                case Pressed.No: FriendMod.Log.Msg($"The use button does nothing at {At(b.At)}: {StateName()}"); if (++presses > 2) Next(b, "Can't get there"); else { LetGo(); searchAt = now; } return; // once more; never without the button
            }
        }
        static int presses; static Dictionary<Guid, int> hadBefore = new();

        static void Stop() { LetGo(); ShutBox(); }

        static void Next(Box b, string word)
        {
            Stop(); b.Tried = true; toSearch.Remove(b); searchAt = 0f; searchBy = lootWaySince = Time.time; if (!string.IsNullOrEmpty(word)) { SayBoth(word, b.At + Vector3.up * 1.6f); FriendMod.Log.Msg($"Searching at {At(b.At)}: {word}"); }
            if (toSearch.Count == 0) Give(Order.Follow);
        }

        /// What it found is for both players.
        static void SayBoth(string word, Vector3 at) { foreach (var kv in game.m_survivorManager.m_idToCharacter) if (kv.Value != null && word.StartsWith(NameOf(kv.Value) + " ")) { word = Id(kv.Key) + word[NameOf(kv.Value).Length..]; break; } Say(word, at); saidFor = 3.2f; Send(Mail.Found, w => { w.Write(at.x); w.Write(at.y); w.Write(word); }); }

        static bool OpenHere(Box b) => FlowManager.Instance is { } f && f.ActiveState?.name == "Loot" && Me != null && Mathf.Abs(Me.CharacterTransform.position.x - b.At.x) < 1.5f;

        // ---------- out of the box and into the bag, one thing after the other ----------

        static Box emptying; static float takeNext; static readonly List<(string Name, int Count)> got = new(); static readonly HashSet<Guid> noRoom = new(); static bool anyThere, leftThere;
        const float TakeOne = .7f; // a person needs about this long for each

        /// The game opened it for them. From here on they take what may come along.
        static void Opened(Box b, float now)
        {
            got.Clear(); noRoom.Clear(); leftThere = false; anyThere = Stacks(b.Bag).ToArray().Any(s => s != null && !s.IsEmpty()); if (b.It.m_model != null) b.It.m_model.m_hasBeenInteractedWith = true; emptying = b; takeNext = now + TakeOne * .5f;
            if (!b.Quick) return; // a single thing: the game has put it into the bag already
            foreach (var s in Stacks(Bag).ToArray().Where(s => s != null && !s.IsEmpty()).GroupBy(s => G(s.ItemId)).Select(g => g.First()).ToArray()) { int more = Bag.CountTotal(s.ItemId) - (hadBefore.TryGetValue(G(s.ItemId), out int h) ? h : 0); if (more > 0) { got.Add((Id(s.ItemId), more)); anyThere = true; } }
        }

        /// Takes the next thing. False: nothing more to take.
        static bool TakeNext(Box b)
        {
            leftThere = false;
            for (int i = 0; i < Stacks(b.Bag).Count; i++)
            {
                var s = Stacks(b.Bag)[i]; if (s == null || s.IsEmpty() || noRoom.Contains(G(s.ItemId))) continue; if (!Wanted(s.ItemId)) { leftThere = true; continue; }
                var id = s.ItemId; int had = Bag.CountTotal(id); Bag_Take(b.Bag, i); int more = Bag.CountTotal(id) - had; if (more > 0) got.Add((Id(id), more)); if (Stacks(b.Bag)[i] is { } rest && !rest.IsEmpty() && G(rest.ItemId) == G(id)) noRoom.Add(G(id));
                if (more > 0) return true;
            }
            return false;
        }

        /// Shuts it again, as you do when you leave the screen of a box.
        static void ShutBox()
        {
            if (emptying == null) return; var b = emptying; emptying = null; foreach (var s in Stacks(Bag)) { if (Held(s, Hold.Melee) is { } m) known.Add(G(m.m_guid)); if (Held(s, Hold.Gun) is { } g) knownGuns.Add(G(g.m_guid)); } // it keeps the weapon you gave it in the hand
            if (!b.Quick && b.It.m_model != null) try { b.It.OnLootFinish(); } catch (Exception e) { FriendMod.Complain("Closing the box: " + e.Message); }
        }

        /// What came out of it, in words.
        static string Found()
        {
            bool room = noRoom.Count == 0; Speak(!room ? Talk.Full : got.Count > 0 ? Talk.Found : Talk.Empty, 3f);
            if (got.Count == 0) return !anyThere ? "Nothing in it" : !room ? "The bag is full" : leftThere ? "Nothing on their list" : "Nothing in it";
            return string.Join(", ", got.GroupBy(x => x.Name).Take(3).Select(x => $"+{x.Sum(y => y.Count)} {x.Key}")) + (got.Select(x => x.Name).Distinct().Count() > 3 ? " and more" : "") + (room ? "" : ". The bag is full");
        }

        static void Bag_Take(Inventory from, int i) => from.TransferStackToOther(i, Bag, false, false);

        // ---------- a blocked door ----------

        static float clearNext; static Interactable clearing;

        /// Stands in front of a door with a chair under the handle, or something like it: moves it away, from the side where a person can do that.
        static void ClearWay(Vector3 my)
        {
            if (Time.time < clearNext) return; clearNext = Time.time + 1.5f; var zones = Zones();
            foreach (var (it, use) in Blocks())
            {
                var at = it.m_interactableObject.transform.position; if (Mathf.Abs(at.x - my.x) > 1.8f || Mathf.Abs(at.y - my.y) > 1f || it.m_unlockModule is { } u && u.IsLocked(root) && !u.CanUnlock(root)) continue;
                if (!zones.TryGetValue(it.m_interactableObject.Pointer, out var z) || my.x < z.min.x - .2f || my.x > z.max.x + .2f) continue;
                FriendMod.Log.Msg($"Moves {it.m_interactableObject.name} out of the way at {At(at)}."); clearing = it; return;
            }
        }

        /// Moves the chair away with the use button. False: there is nothing to move.
        static bool Clears()
        {
            if (clearing == null) return false; StopWalking(); why = "clears the way"; var it = clearing; var done = Press(it, Time.time); if (done == Pressed.Holding) return true;
            clearing = null; if (done == Pressed.No && it.m_model != null) { FriendMod.Log.Msg("The use button does nothing there: " + StateName()); } return true;
        }

        static IEnumerable<(Interactable, InteractableState.ModeBehaviourSet)> Blocks()
        {
            var all = game?.m_interactableManager?.m_allInteractables; for (int i = 0; all != null && i < all.Count; i++)
                if (all[i] is { } it && it.m_interactableObject != null && it.m_activeState?.m_modeBehaviourSets is { } sets) foreach (var set in sets)
                    if (set?.m_mode?.TryCast<InstantInteractionMode>() != null && set.m_responses != null && set.m_responses.ToArray().Any(r => r?.TryCast<NotifyPathfindingObstacleResponse>() != null)) { yield return (it, set); break; }
        }

        // ---------- what it may take ----------

        static Dictionary<Guid, InventoryItemDefinition> items;
        static InventoryItemDefinition ItemOf(SerializableGuid id)
        {
            if (items != null && items.TryGetValue(G(id), out var d) && Whole(d)) return d;
            items = new(); foreach (var x in All<InventoryItemDefinition>()) if (!items.TryGetValue(G(x.Guid), out var had) || !Whole(had)) items[G(x.Guid)] = x;
            return items.TryGetValue(G(id), out d) && d != null ? d : null;
        }
        /// Between two trips the game throws its items or their kinds away and loads them again. What was remembered is then an empty shell.
        static bool Whole(InventoryItemDefinition d) => d != null && d.m_category != null;

        static InventoryItemVisualDatabase itemLooks;
        static string NameOf(SerializableGuid id)
        {
            if (itemLooks == null) itemLooks = All<InventoryItemVisualDatabase>().FirstOrDefault(x => x.m_uiData is { Count: > 0 });
            try { if (itemLooks != null && itemLooks.m_uiData.TryGetValue(id, out var u) && u?.m_displayName is { Length: > 0 } key) return Word(key); } catch (Exception e) { FriendMod.Complain("Name of a thing: " + e.Message); }
            return ItemOf(id)?.name ?? "?";
        }
        static string Word(string key) { var t = new Il2CppPikPok.Localisation.LocalisedValue(key).ToString(); return string.IsNullOrEmpty(t) ? key : t; }

        /// The game's own word for a kind.
        internal static string KindName(string kind)
        {
            if (itemLooks == null) itemLooks = All<InventoryItemVisualDatabase>().FirstOrDefault(x => x.m_uiData is { Count: > 0 });
            try { foreach (var c in All<Il2CppDRS.Database.Items.Categories.ItemCategory>()) if (c.name == "ItemCategory_" + kind && itemLooks?.m_inventoryCategoryUIData is { } d && d.TryGetValue(c.Guid, out var u) && u?.m_displayName is { Length: > 0 } key) return Word(key); } catch (Exception e) { FriendMod.Complain("Name of a kind: " + e.Message); }
            return kind.Replace('_', ' ');
        }

        static bool Wanted(SerializableGuid id) =>
            LootKinds.May(ItemOf(id) is { } d && d.m_category != null ? d.m_category.name : null);

    }

    /// The kinds of things the friend takes, as the game sorts them. Several can be ticked.
    static class LootKinds
    {
        internal const string Mission = "Mission_Items", Rest = "Miscellaneous";
        internal static readonly string[] Names = { "Food", "Medical", "Weapons", "Firearms", "Crafting_Components", "Base_Resources", "Scavenging_Tools", "Consumables", "Valuables", Rest };

        static string Of(string category) => category?.Replace("ItemCategory_", "") is { } k && (k == Mission || Names.Contains(k)) ? k : Rest;
        static IEnumerable<string> Ticked => Set.LootKinds.Value.Split(',').Select(x => x.Trim());
        internal static bool All => Ticked.Any(x => x.Equals("All", StringComparison.OrdinalIgnoreCase));
        internal static bool Has(string kind) => All || Ticked.Any(x => x.Equals(kind, StringComparison.OrdinalIgnoreCase));

        /// Things of a mission are left to you: the game looks for them in your bag.
        internal static bool May(string category) => Of(category) is var k && k != Mission && Has(k);

        /// All is a tick of its own.
        internal static void Flip(string kind)
        {
            var on = Names.Where(Has).ToList(); if (kind == "All") on = All ? new() : Names.ToList(); else if (!on.Remove(kind)) on.Add(kind);
            Set.LootKinds.Value = on.Count == Names.Length ? "All" : on.Count == 0 ? "None" : string.Join(", ", on);
        }
    }
}
