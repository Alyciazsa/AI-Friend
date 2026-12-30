using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ITDShared;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Model.Inventory;
using Il2CppDRS.Model.Location.NpcSpawning;
using Il2CppDRS.Model.NPC;
using Il2CppDRS.Model.Survivor;
using Il2CppDRS.SerializableGuid;
using UnityEngine;

namespace ITDFriend
{
    /// <summary>
    /// Two players with the co-op mod "Dead Together" (1.2 or later). This mod does not need it and only talks to it when it is there.
    /// One PC decides about everybody on a map (it leads). Only there the friend thinks; Dead Together repeats it on the other PC like
    /// anybody else on the map. What the other player orders is sent there. The friend follows whoever gave the last order.
    /// </summary>
    static unsafe partial class Friend
    {
        const byte Letter = 240; // Dead Together leaves numbers it does not know alone
        enum Mail : byte { IHaveIt, Click, Come, Hands, BagHome, Numbers, Down, Help, Feed, Fed, Died, State, Found, Uses, Treat, Speak }

        static Func<Inventory, bool> cBoxBusy; // the other player just moves something in or out of this box
        static bool lookedForCoop;
        static Type online;
        static AccessTools.FieldRef<bool> cCopying, cLeads, cTogether, cTrip, cSkipHome, cWatching;
        static AccessTools.FieldRef<int> cWorld;
        static AccessTools.FieldRef<CharacterRoot> cPuppet;
        static FieldInfo cLink, cRole, cTrade;
        static MethodInfo pack, unpack;

        static AccessTools.FieldRef<List<byte[]>> cJobs; static AccessTools.FieldRef<bool> cJobsNew;

        /// The host's map table has a place for the follower. This PC's needs it too before the follower can stand there.
        static void JobsPrefix()
        {
            try
            {
                if (!cJobsNew() || cJobs() is not { } jobs || !AtHome || Table() is not { } t) return;
                var place = G(t.m_assignmentModule.Cast<Il2CppDRS.Game.Environment.Interactable.Module.AssignmentModule.InteractableAssignmentModule>().m_parent.Guid).ToByteArray();
                foreach (var j in jobs) if (j.AsSpan(16, 16).SequenceEqual(place)) // the other player's new follower walks there on this PC too
                    foreach (var p in game.m_playableCharacterManager.m_survivorIdToCharacterRoots) if (G(p.Key).ToByteArray().AsSpan().SequenceEqual(j.AsSpan(0, 16)) && !Sent(p.Key) && game.m_survivorManager.GetSurvivorById(p.Key) is { } who && !(WorksAt(who, out var at) && G(at).ToByteArray().AsSpan().SequenceEqual(place))) GoesToTable(who, p.Value);
                int last = jobs.Where(j => j.AsSpan(16, 16).SequenceEqual(place)).Select(j => (int)j[32]).DefaultIfEmpty(-1).Max(); if (last >= t.m_assignmentModule.SlotCount && last < 16) { needPlaces = last + 1; try { CountPlaces(t); } finally { needPlaces = 0; } }
            }
            catch (Exception e) { FriendMod.Complain("The follower's place: " + e); }
        }

        static bool Coop => online != null && cTrip() && cLink.GetValue(null) != null;
        static bool Leads => !Coop || cLeads();
        static bool Host => !Coop || Convert.ToInt32(cRole.GetValue(null)) == 1;
        /// Playing in somebody else's game, in the shelter too.
        static bool Guest => online != null && cLink.GetValue(null) != null && Convert.ToInt32(cRole.GetValue(null)) == 2;
        static CharacterRoot Other => Coop && cTogether() && cPuppet() is { m_isDisposed: false } r && r.m_model?.m_health.Value > 0f ? r : null;
        static bool Watching => Coop && cWatching();

        static bool bossIsOther, otherHasIt;
        /// Whom the friend follows.
        static CharacterRoot Boss { get { var me = Watching ? null : Me; return bossIsOther ? Other ?? me : me ?? Other; } }

        static void FindCoop(HarmonyLib.Harmony h)
        {
            lookedForCoop = true;
            var t = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ITDCoop")?.GetType("ITDCoop.Online"); if (t == null) return;
            const BindingFlags All = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
            try
            {
                AccessTools.FieldRef<T> Ref<T>(string name) => AccessTools.StaticFieldRefAccess<T>(t.GetField(name, All) ?? throw new MissingFieldException(name));
                cCopying = Ref<bool>("copyingBubble"); cLeads = Ref<bool>("leads"); cTogether = Ref<bool>("together"); cTrip = Ref<bool>("trip"); cSkipHome = Ref<bool>("skipHome"); cWatching = Ref<bool>("watching"); cWorld = Ref<int>("worldId"); cPuppet = Ref<CharacterRoot>("puppet");
                FieldInfo Field(string name) => t.GetField(name, All) ?? throw new MissingFieldException(name);
                cLink = Field("link"); cRole = Field("role"); cTrade = Field("trade");
                MethodInfo Find(string name, int inputs) => t.GetMethods(All).FirstOrDefault(m => m.Name == name && !m.IsGenericMethod && m.GetParameters().Length == inputs) ?? throw new MissingMethodException(name);
                pack = Find("Pack", 1); unpack = t.GetMethods(All).First(m => m.Name == "Unpack" && m.GetParameters()[0].ParameterType == typeof(InventoryModel));
                HarmonyMethod Mine(string name) => new HarmonyMethod(AccessTools.Method(typeof(Friend), name));
                cJobs = Ref<List<byte[]>>("hostJobs"); cJobsNew = Ref<bool>("jobsNew"); h.Patch(Find("ApplyJobs", 0), Mine(nameof(JobsPrefix)));
                h.Patch(Find("Read", 2), Mine(nameof(ReadPrefix)));
                var boxId = (Func<Inventory, SerializableGuid>)Find("BoxId", 1).CreateDelegate(typeof(Func<Inventory, SerializableGuid>)); var busy = (Func<SerializableGuid, bool>)Find("Locked", 1).CreateDelegate(typeof(Func<SerializableGuid, bool>)); cBoxBusy = b => Coop && busy(boxId(b));
                cThingId = (Func<Interactable, SerializableGuid>)Find("ThingId", 1).CreateDelegate(typeof(Func<Interactable, SerializableGuid>)); cThingBy = (Func<SerializableGuid, Interactable>)Find("ThingBy", 1).CreateDelegate(typeof(Func<SerializableGuid, Interactable>));
                h.Patch(Find("FromGroup", 3), null, Mine(nameof(SpawnOfPostfix)));
                h.Patch(Find("DataOf", 2), null, Mine(nameof(DataOfPostfix)));
                h.Patch(Find("AllBags", 0), null, Mine(nameof(AllBagsPostfix)));
                h.Patch(Find("HoldToTrade", 1), Mine(nameof(TheirTradePrefix)));
                h.Patch(Find("TellOut", 1), null, Mine(nameof(LeftPostfix)));
                MeetPlayers(t, All); online = t; FriendMod.Log.Msg("Works together with Dead Together.");
            }
            catch (Exception e) { FriendMod.Log.Error("This Dead Together is not known, the friend only works without co-op: " + e.Message); }
        }

        // ---------- the friend on both PCs ----------

        static NpcSpawnModel mySpawn; static NpcModel myModel;

        /// Everybody who appears comes through here, on both PCs.
        static void AppearsPrefix(NpcSpawnModel __0, NpcModel __1)
        {
            if (__0 == null || __1 == null || !IsFriend(__0.m_npcGuid)) return;
            if (OwnKind(null) == null) FriendMod.Log.Warning("The game has no body for the friend yet.");
            who = OwnerOf(__0.m_npcGuid); if (who != null) Dress(__0, who);

            mySpawn = __0; myModel = __1; id = __0.m_npcGuid; root = null; wanted = true;
        }

        /// It never gets into the lists of the map, so no saved game knows it.
        static bool AddNpcPrefix(NpcModel __0) => __0 == null || !IsFriend(__0.m_guid);

        static void SpawnOfPostfix(SerializableGuid who, ref NpcSpawnModel __result) { if (__result == null && otherHasIt && mySpawn != null && Same(who, mySpawn.m_npcGuid)) __result = mySpawn; }
        static void DataOfPostfix(SerializableGuid who, ref NpcModel __result) { if (__result == null && mySpawn != null && Same(who, mySpawn.m_npcGuid)) __result = myModel; }
        static void AllBagsPostfix(List<Inventory> __result) { if (Bag != null && status.m_model.m_health.Value > 0f && !__result.Any(x => x.Pointer == Bag.Pointer)) __result.Add(Bag); }

        // ---------- letters ----------

        static void Send(Mail what, Action<BinaryWriter> more = null)
        {
            if (!Coop) return;
            var m = new MemoryStream(); var w = new BinaryWriter(m); w.Write(cWorld()); w.Write((byte)what); more?.Invoke(w);
            var link = cLink.GetValue(null); var send = link.GetType().GetMethod("Send"); send.Invoke(link, new[] { Enum.ToObject(send.GetParameters()[0].ParameterType, Letter), m.ToArray() });
        }

        static bool ReadPrefix(object[] __args)
        {
            if (Convert.ToByte(__args[0]) != Letter) return true;
            try { Hear(new BinaryReader(new MemoryStream((byte[])__args[1]))); } catch (Exception e) { FriendMod.Complain("A letter: " + e); }
            return false;
        }

        static Guid G(SerializableGuid g) => *(Guid*)&g;
        static void Write(BinaryWriter w, SerializableGuid g) { ulong* p = (ulong*)&g; w.Write(p[0]); w.Write(p[1]); }
        static SerializableGuid ReadId(BinaryReader r) { SerializableGuid g; ulong* p = (ulong*)&g; p[0] = r.ReadUInt64(); p[1] = r.ReadUInt64(); return g; }

        static void Hear(BinaryReader r)
        {
            int world = r.ReadInt32(); var what = (Mail)r.ReadByte();
            if (what == Mail.IHaveIt) { if (!otherHasIt) { otherHasIt = true; Send(Mail.IHaveIt); TellNumbers(); FriendMod.Log.Msg("The other PC has the friend too."); } return; }
            if (what == Mail.Numbers) { HearNumbers(r); return; }
            if (!Coop || world != cWorld()) return;
            if (what == Mail.State) { HearState(r); return; }
            if (what == Mail.Found) { var at = new Vector3(r.ReadSingle(), r.ReadSingle(), 0f); Say(r.ReadString(), at); saidFor = 3.2f; return; }
            if (what == Mail.Died) { cDied?.Invoke(r.ReadString()); return; }
            if (what == Mail.BagHome) { if (Host) { var who = ReadId(r); coming[G(who)] = (ReadId(r), r.ReadBytes(r.ReadInt32())); FriendMod.Log.Msg("The friend on the other PC brings something home."); } return; }
            if (!Here) return;
            if (what == Mail.Hands) { if (!Leads) { ownWeapon = ReadId(r); hasOwn = r.ReadBoolean(); TakeInHand(ReadId(r)); float h = r.ReadSingle(); if (h >= 0f && who != null) who.m_model.m_hunger.Value = h; if (r.BaseStream.Position < r.BaseStream.Length) { inHands = new HashSet<Guid>(); for (int n = r.ReadByte(); n > 0; n--) inHands.Add(G(ReadId(r))); HoldAll(); } } return; }
            if (what == Mail.Down) { if (!Leads) HearDown(r); return; }
            if (what == Mail.Treat) { if (!Leads) { seesTreat = Mathf.Clamp01(r.ReadSingle()); seesTreatOther = r.ReadBoolean(); seesTreatAt = Time.time; } return; }
            if (what == Mail.Speak) { var t = (Talk)r.ReadByte(); byte n = r.ReadByte(); if (!Leads) Utter(t, n); return; }
            if (what == Mail.Uses) { var g = ReadId(r); if (!Leads) UseThere(g.IsEmpty() ? null : cThingBy?.Invoke(g)); return; }
            if (what == Mail.Fed) { var g = ReadId(r); HearFed(g, r.ReadBoolean()); return; }
            if (what == Mail.Feed) { var g = ReadId(r); bool did = Leads && Stands && cGive != null && cGive(who, g); Send(Mail.Fed, w => { Write(w, g); w.Write(did); }); return; }
            if (what == Mail.Help) { if (Leads && hers != null) { float share = r.ReadSingle(); otherHelp = float.IsFinite(share) ? Mathf.Clamp01(share) : 0f; otherHelpAt = Time.time; } return; }
            if (!Leads || Other == null || !(status?.m_model.m_health.Value > 0f)) return;
            bossIsOther = true;
            if (what == Mail.Come) { Speak(Talk.Coming, 1f); toSearch.Clear(); Give(Order.Follow); leaving = fighting; }
            else if (what == Mail.Click) FriendMod.Log.Msg("The other player: " + Click(new Vector3(r.ReadSingle(), r.ReadSingle(), 0f), true, r.ReadBoolean()));
        }

        /// The leading PC does what is ordered here, the other one asks for it.
        static void Obey(Vector3 at, bool thing = false) { if (Leads) { bossIsOther = false; Say(Click(at, true, thing), at); } else { Say(Click(at, false, thing), at); Send(Mail.Click, w => { w.Write(at.x); w.Write(at.y); w.Write(thing); }); } }
        static void ComeToMe() { if (PointAt(out var at)) Say("Come back", at); else Say("Come back"); if (Leads) { bossIsOther = false; Speak(Talk.Coming, 1f); toSearch.Clear(); Give(Order.Follow); leaving = fighting; } else Send(Mail.Come); }

        /// Host, once at the end of the trip: what all friends bring, also the one that is with this player.
        static void CoopHome(Action<InventoryModel> take)
        {
            var who = id; if (carried != null && !coming.ContainsKey(G(who))) coming[G(who)] = (hasOwn ? ownWeapon : default, (byte[])pack.Invoke(null, new object[] { carried.m_model }));
            foreach (var m in ComingHome()) take(m);
        }

        static float nextHands; static bool led = true; static object saidTo;
        static void UpdateCoop()
        {
            if (!Coop) { otherHasIt = bossIsOther = downTold = false; saidTo = null; led = true; far = null; return; }
            var link = cLink.GetValue(null); if (!ReferenceEquals(link, saidTo)) { saidTo = link; otherHasIt = false; Send(Mail.IHaveIt); }
            bool lead = Leads; if (lead && !led && Here) { FriendMod.Log.Msg("The friend is led by this PC now."); bossIsOther = false; NewMind(); TakeOver(); } // the other player went home
            led = lead;
            if (Here && lead) TellDown();
            if (Here) SameUse(lead);
            if (!Here || !lead || !cTogether()) { handsTold = null; if (Here && !lead && cTogether()) SeenThrowing(); return; }
            if (Time.time < lookHands) return; lookHands = Time.time + .05f;
            SerializableGuid held = default; var all = new List<SerializableGuid>(); string now = "";
            foreach (var s in Stacks(Bag)) if (Held(s, Hold.Melee | Hold.Gun | Hold.Brick) is { } w && root.m_equipment.IsEquipped(w.Cast<Il2CppDRS.Model.IEquippableInstance>())) { all.Add(w.m_guid); now += G(w.m_guid); if (Weapon(s) != null) held = w.m_guid; }
            if (now == handsTold && Time.time < nextHands) return; // a brick is in the hand for less than a second: what changes is told at once
            handsTold = now; nextHands = Time.time + 1f;
            Send(Mail.Hands, w => { Write(w, ownWeapon); w.Write(hasOwn); Write(w, held); w.Write(who?.m_model.m_hunger.Value ?? -1f); w.Write((byte)all.Count); foreach (var g in all) Write(w, g); });
        }

        static float lookHands; static string handsTold; static HashSet<Guid> inHands; static readonly Dictionary<Guid, float> askedHands = new();
        /// The copy holds what the friend holds on the PC that leads: gun and brick too, so it can be seen shooting and throwing.
        static void HoldAll()
        {
            if (Bag == null || bagOpen || inHands == null) return;
            foreach (var s in Stacks(Bag)) if (Held(s, Hold.Melee | Hold.Gun | Hold.Brick) is { } w)
            {
                var i = w.Cast<Il2CppDRS.Model.IEquippableInstance>(); var g = G(w.m_guid); if (root.m_equipment.IsEquipped(i) == inHands.Contains(g) || askedHands.TryGetValue(g, out float t) && Time.time - t < .8f) continue; // it takes the game a moment, and asking twice undoes it
                askedHands[g] = Time.time; root.m_equipment.EquipOrUnequip(i);
            }
        }
        /// The buttons for the throw come from Dead Together. Its brick must stop at the zombie here too, what it does to the zombie is decided on the PC that leads.
        static void SeenThrowing() { if (inHands != null && Thrower() is { } hand && Enemies().FirstOrDefault().Item1 is { } z) ThrowsLikeYou(hand, z); }

        /// The other player led until now and went home. What this PC only watched is its own now.
        static void TakeOver()
        {
            if (who?.m_model is { } m && status?.m_model.m_health is { } life && life.Value > 0f) m.m_health.Value = Mathf.Max(Falling.Low, life.Value);
            if (far != null) { hers = far; hers.Body = root; far = null; }
        }

        // ---------- using things, seen on the other PC ----------

        static IntPtr usesTold; static Interactable usesThere; static float usesSince; static int usesHeard;

        /// Boxes have another number on each PC. Dead Together knows which ones belong together.
        static Func<Interactable, SerializableGuid> cThingId; static Func<SerializableGuid, Interactable> cThingBy;

        /// The movement needs the thing the friend stands at. Only the leading PC really uses it, the other one gets the buttons from Dead Together and plays the movement.
        static void SameUse(bool lead)
        {
            if (lead)
            {
                UseThere(null); var now = pressing?.Pointer ?? IntPtr.Zero; if (now == usesTold) return; usesTold = now; var g = pressing == null || cThingId == null ? default : cThingId(pressing); if (cTogether()) Send(Mail.Uses, w => Write(w, g)); return;
            }
            usesTold = IntPtr.Zero; if (usesThere == null) return; if (Time.time - usesSince > UseMost) { UseThere(null); return; } if (Controls(root) is { } c) c.CurrentInteractable = usesThere;
        }
        static void UseThere(Interactable it)
        {
            if (it == null && usesThere != null && root is { m_isDisposed: false } && Controls(root) is { } c && c.CurrentInteractable?.Pointer == usesThere.Pointer) c.CurrentInteractable = null;
            usesThere = it; usesSince = Time.time; if (it != null) usesHeard++;
        }

        static void TakeInHand(SerializableGuid what)
        {
            if (Bag == null || bagOpen) return;
            foreach (var s in Stacks(Bag)) if (Weapon(s) is { } w && Same(w.m_guid, what)) { var i = w.Cast<Il2CppDRS.Model.IEquippableInstance>(); if (!root.m_equipment.IsEquipped(i)) root.m_equipment.EquipOrUnequip(i); return; }
        }

        // ---------- trading: whoever is nearest ----------

        static float Far(CharacterRoot r) => r == null || Me == null ? 99f : Apart(r.CharacterTransform.position, Me.CharacterTransform.position);
        /// Hold T means the friend, not the other player.
        static bool FriendIsNearest() => Here && Far(root) <= TradeNear && Far(root) < Far(Other);
        static bool TheirTradePrefix() => !FriendIsNearest() || cTrade.GetValue(null) != null;

        // ---------- the way home ----------

        /// What friends carry, until the whole trip is over. A player may turn around at home and go back, then the newer news counts.
        static readonly Dictionary<Guid, (SerializableGuid Own, byte[] Bag)> coming = new Dictionary<Guid, (SerializableGuid, byte[])>();
        static bool coopTrip;

        /// The last player left this map: the friend goes too.
        static void LeftPostfix() { try { if (Coop && !cTogether() && Leads) BagGoesHome(); } catch (Exception e) { FriendMod.Complain("Going home: " + e); } }

        static void BagGoesHome()
        {
            if (hers is { } f) { FriendMod.Log.Msg($"{NameOf(f.Who)} was left behind."); hers = null; Dies(f); askDeathAt = 0f; return; }
            if (Bag == null || !(status.m_model.m_health.Value > 0f)) return;
            if (!Host && who != null) { Regen.Finish(who); Kits.Rest(who); TellState(); }
            var b = (byte[])pack.Invoke(null, new object[] { Bag.m_model }); var npc = id;
            var mine = hasOwn ? ownWeapon : default;
            if (Host) coming[G(npc)] = (mine, b); else Send(Mail.BagHome, w => { Write(w, npc); Write(w, mine); w.Write(b.Length); w.Write(b); });
            FriendMod.Log.Msg("The friend goes home too, with " + Items(Bag));
        }

        /// Host, at the end of the trip. Each friend keeps the weapon it came with.
        static InventoryModel[] ComingHome()
        {
            var all = new List<InventoryModel>();
            foreach (var (mine, b) in coming.Values)
            {
                var m = new InventoryModel(40, false); for (int i = m.m_contents.Count; i < 40; i++) m.m_contents.Add(new InventoryStackModel(i));
                unpack.Invoke(null, new object[] { m, b });
                for (int i = 0; i < m.m_contents.Count; i++) if (Weapon(m.m_contents[i]) is { } w && Same(w.m_guid, mine)) m.RemoveStack(i);
                all.Add(m);
            }
            return all.ToArray();
        }
    }
}
