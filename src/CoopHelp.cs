using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MelonLoader;
using Il2CppDRS.Database.Character.CharacterData.ShelterCharacter.Traits.TraitDefinitions;
using Il2CppDRS.Database.Items;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.SerializableGuid;
using ITDShared;
using UnityEngine;

namespace ITDFriend
{
    /// <summary>
    /// Two players and the follower: everybody can help everybody up and give medicine and food. Dead Together (2.0.0 or later) does this for the players,
    /// this mod for the follower, on the PC that leads the map. The other PC sees how the follower is, and asks for what its player does. The host's numbers count.
    /// </summary>
    static unsafe partial class Friend
    {
        static Func<int> cDown; static Action<bool, float> cHelps; static Action<string> cDied; static Func<Survivor, SerializableGuid, bool> cGive;

        static Fallen far;                                      // the follower is down, and the other PC leads
        static float farAt, farTold, farHelp, nextFar, nextDown, otherHelp, otherHelpAt, fedAt = -9f, refusedAt = -99f; static byte hits, farHits; static bool downTold, someoneWasDown;
        static SerializableGuid offered, refused;
        static readonly Dictionary<string, float> hostSays = new();

        static int WhoIsDown => cDown != null && Coop ? cDown() : 0;
        static bool IAmDown => mine != null || (WhoIsDown & 1) != 0;
        static bool SomeoneDown => mine != null || (WhoIsDown & 5) != 0;
        static bool Stands => Here && who != null && hers == null && far == null && status?.m_model.m_health.Value > 0f;
        /// A player who could help the follower up.
        static bool SomeoneStands => !Coop ? mine == null : Me != null && !Watching && (WhoIsDown & 1) == 0 && !IsDead(Me) || Other != null && (WhoIsDown & 4) == 0;
        static bool IsDead(CharacterRoot r) => !(r.m_model?.m_health.Value > 0f);

        /// A number of the host's when two play.
        static float N(MelonPreferences_Entry<float> e) => Coop && !Host && hostSays.TryGetValue(e.Identifier, out var v) ? v : e.Value;

        static void MeetPlayers(Type t, BindingFlags all)
        {
            if (t.GetMethod("WhoIsDown", all) is not { } down) { FriendMod.Log.Warning("Dead Together 2.0.0 or later is needed for helping and healing with two players."); return; }
            T Of<T>(string name) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), t.GetMethod(name, all) ?? throw new MissingMethodException(name));
            void Put(string name, Delegate d) => (t.GetField(name, all) ?? throw new MissingFieldException(name)).SetValue(null, d);
            cHelps = Of<Action<bool, float>>("ThirdHelps"); cDied = Of<Action<string>>("ThirdDied"); cGive = Of<Func<Survivor, SerializableGuid, bool>>("GiveTo");
            Put("thirdStands", (Func<bool>)(() => Stands)); Put("thirdBody", (Func<CharacterRoot>)(() => Stands ? root : null)); Put("thirdName", (Func<string>)(() => who == null ? "The follower" : NameOf(who)));
            Put("thirdHealth", (Func<float>)(() => status?.m_model.m_health.Value ?? 0f)); Put("thirdWhyNot", (Func<int, string>)WhyNotHer); Put("thirdUse", (Func<int, bool>)UseOnHer);
            cOffer = Of<Func<SerializableGuid, bool>>("ThirdOffers"); cOther = Of<Func<Survivor>>("OtherSurvivor"); cWhyNot = Of<Func<InventoryItemDefinition, string>>("WhyNotOther"); Put("thirdGave", (Action<SerializableGuid, bool, string>)TookIt);
            cDown = (Func<int>)Delegate.CreateDelegate(typeof(Func<int>), down);
        }

        // ---------- the follower helps a player ----------

        static IntPtr helpNow; static float helpUntil; // a click on a player who is down: this one, and before the fight
        static bool HelpsNow => helpNow != default && Time.time < helpUntil && DownedOne(helpNow) != null;
        static CharacterRoot DownedOne(IntPtr who) { int d = WhoIsDown; return (d & 1) != 0 && Me is { } m && m.Pointer == who ? m : (d & 4) != 0 && Other is { } o && o.Pointer == who ? o : null; }

        /// The player who lies where the click went. A click higher up, on a zombie that stands there, still means the zombie.
        static CharacterRoot DownedAt(Vector3 at)
        {
            CharacterRoot best = null; float least = 1.1f;
            foreach (var r in new[] { Me, Other })
            {
                if (r == null || DownedOne(r.Pointer) == null) continue; var p = r.CharacterTransform.position; float x = Mathf.Abs(p.x - at.x);
                if (x < least && at.y > p.y - .3f && at.y < p.y + (EnemyAt(at) == null ? 1.4f : .7f)) { least = x; best = r; }
            }
            return best;
        }
        static void HelpFirst(CharacterRoot r) { toSearch.Clear(); Give(Order.Follow); leaving = false; helpNow = r.Pointer; helpUntil = Time.time + 30f; }

        static bool HelpThem(Vector3 my, float dt)
        {
            int d = WhoIsDown; if ((d & 5) == 0) { helpNow = default; return false; }
            bool me = (d & 1) != 0 && Me != null && ((d & 4) == 0 || Other == null || Apart(root, Me) <= Apart(root, Other)); if (HelpsNow) me = Me != null && helpNow == Me.Pointer; var body = me ? Me : Other; if (body == null) return false;
            var at = body.CharacterTransform.position;
            if (Apart(my, at) > 1.1f) { why = "comes to help"; WalkTo(body, at, .7f, .9f, Apart(my, at) > 3f, false); return true; }
            StopWalking(); Speak(Talk.HelpingUp, 8f); why = "helps somebody up"; if (Time.time - hitAt > .5f) cHelps(me, dt); return true;
        }

        // ---------- a player helps the follower ----------

        /// On the PC that leads: tells the other one how the follower is.
        static void TellDown()
        {
            bool down = SomeoneDown; if (down && !someoneWasDown && order != Order.Follow) Give(Order.Follow); someoneWasDown = down;
            if (hers == null ? !downTold : Time.time < nextDown) return; nextDown = Time.time + (hers?.Helped > 0f ? .2f : .4f); downTold = hers != null; var f = hers;
            Send(Mail.Down, w => { w.Write(f?.Left ?? 0f); w.Write(f?.Full ?? 0f); w.Write(hits); w.Write(f?.Lay ?? false); w.Write((f?.Helped ?? 0f) / N(Set.HelpSeconds)); });
        }

        static void HearDown(BinaryReader r)
        {
            float left = r.ReadSingle(), full = r.ReadSingle(); byte h = r.ReadByte(); bool lay = r.ReadBoolean(); float helped = r.ReadSingle(); if (!float.IsFinite(left) || !float.IsFinite(full) || !float.IsFinite(helped)) throw new InvalidDataException("bad number");
            if (full <= 0f || who == null) { FarUp(); farHelp = 0f; return; }
            if (far == null) { far = new Fallen { Who = who, Body = root }; farHelp = 0f; Falling.Knock(root); SayDown(who); FriendMod.Log.Msg($"{NameOf(who)} is down."); }
            if (h != farHits) { farHits = h; farHelp = 0f; } far.Left = left; far.Full = full; far.Lay = lay; farTold = Mathf.Clamp01(helped); farAt = Time.time;
        }

        /// Up again, or dead: then the body stays as it is.
        static void FarUp() { if (far is { } f && !f.Body.m_isDisposed && status?.m_model.m_health.Value > 0f) Falling.GetUp(f.Body); far = null; }

        static void SayDown(Survivor s) => Say($"{NameOf(s)} is down. Stand next to them and hold {Set.HelpKey.Value} to help.");

        /// On the other PC: the sign, and how long its player has helped.
        static void FarDown()
        {
            RedLook.Show(false); downSign.Hide(); hers = mine = null; if (far == null) return; if (!Here || Time.time - farAt > 3f) { FarUp(); return; } if (Time.timeScale != 0f) Falling.StayDown(far.Body);
            float dt = Time.timeScale == 0f ? 0f : Time.deltaTime; far.Left = Mathf.Max(0f, far.Left - dt * N(Set.Loss)); float all = Mathf.Max(.1f, N(Set.HelpSeconds)); far.Helped = Mathf.Max(0f, farHelp);
            if (!Helping(far)) { if (farHelp > 0f) Send(Mail.Help, w => w.Write(0f)); farHelp = 0f; return; }
            if (farHelp < 0f) return; farHelp += dt; float share = Mathf.Clamp01(farHelp / all);
            if (share >= 1f || Time.time > nextFar) { nextFar = Time.time + .2f; Send(Mail.Help, w => w.Write(share)); } if (share >= 1f) farHelp = -1f;
        }

        /// The other player's share of helping, as long as news keeps coming.
        static float TheirHelp => Coop && Time.time - otherHelpAt < .7f ? otherHelp : 0f;

        // ---------- medicine and food for the follower ----------

        static string WhyNotHer(int at)
        {
            var bag = You?.m_inventory; var d = bag?.m_contents is { } l && at >= 0 && at < l.Count ? l[at]?.m_itemDefinition : null; if (d == null || who == null) return "";
            string n = NameOf(who);
            if (Leads) return HealBox.NoUse(who, d) ?? (HealBox.Can(bag, at, who) ? null : n + " can't use it now.");
            if (Same(refused, d.Guid) && Time.time - refusedAt < 8f) return n + " has no use for it now.";
            return HealBox.Medicine(d) && status?.m_model.m_health is { } life && life.Value > life.MaxValue - 1f ? n + HealBox.FullHealth : null;
        }

        static bool UseOnHer(int at)
        {
            var bag = You?.m_inventory; if (bag == null || who == null) return false; if (Leads) return HealBox.Use(bag, at, who);
            if (Time.time - fedAt < 3f && !offered.Equals(default(SerializableGuid))) return false; fedAt = Time.time; var what = offered = bag.m_contents[at].m_itemDefinition.Guid; Send(Mail.Feed, w => Write(w, what)); return true;
        }

        static void HearFed(SerializableGuid what, bool did)
        {
            if (!Same(offered, what)) return; offered = default; if (!did) { refused = what; refusedAt = Time.time; if (who != null) Say(NameOf(who) + " has no use for it now."); return; }
            var l = You?.m_inventory?.m_contents; for (int i = 0; l != null && i < l.Count; i++) if (l[i]?.m_itemDefinition is { } d && Same(d.Guid, what) && l[i].Count > 0) { l[i].RemoveCount(1); FriendMod.Log.Msg($"{NameOf(who)} got {d.name}."); return; }
        }

        // ---------- how the follower is, for the host's game ----------

        /// The player who leads is not the host: what happened to the follower there goes into the host's game.
        static void TellState()
        {
            if (Host || who?.m_model is not { } m) return; var states = new List<SerializableGuid>();
            foreach (var t in who.m_characterTraitSystem.m_traits) if (t?.m_characterTraitDefinition is { } d && d.name.StartsWith("State_")) states.Add(d.Guid);
            Send(Mail.State, w => { Write(w, id); w.Write(m.m_health.Value > Falling.Low * 1.5f ? m.m_health.Value : 0f); w.Write(m.m_hunger.Value); w.Write((byte)states.Count); foreach (var g in states) Write(w, g); });
        }

        static void HearState(BinaryReader r)
        {
            var npc = ReadId(r); float health = r.ReadSingle(), hunger = r.ReadSingle(); var states = new List<SerializableGuid>(); for (int n = r.ReadByte(); n > 0; n--) states.Add(ReadId(r));
            if (!Host || OwnerOf(npc) is not { m_model: { } m } s || !float.IsFinite(health) || !float.IsFinite(hunger)) return;
            m.m_hunger.Value = Mathf.Clamp(hunger, 0f, m.m_hunger.MaxValue);
            Kits.Silent(() =>
            {
                var all = s.m_characterTraitSystem; var old = new List<CharacterTraitDefinition>(); foreach (var t in all.m_traits) if (t?.m_characterTraitDefinition is { } d) old.Add(d);
                foreach (var d in old) if (Kits.IsState(d.name) && !states.Any(g => Same(g, d.Guid))) all.RemoveTrait(d.Guid, null);
                foreach (var d in Tools.All<CharacterTraitDefinition>()) if (states.Any(g => Same(g, d.Guid)) && !old.Any(o => Same(o.Guid, d.Guid))) all.TryAddTrait(d);
            });
            if (health <= 0f) Falling.LetGo(m.m_health); m.m_health.Value = Mathf.Clamp(health, 0f, m.m_health.MaxValue);
            FriendMod.Log.Msg($"{NameOf(s)} on the other PC: health {health:0}, hunger {hunger:0.#}, {states.Count} states.");
        }

        internal static void TellNumbers() { if (Host) Send(Mail.Numbers, w => { var all = Set.All.OfType<MelonPreferences_Entry<float>>().ToList(); w.Write((byte)all.Count); foreach (var e in all) { w.Write(e.Identifier); w.Write(e.Value); } }); }
        static void HearNumbers(BinaryReader r) { for (int n = r.ReadByte(); n > 0; n--) { string k = r.ReadString(); float v = r.ReadSingle(); if (float.IsFinite(v)) hostSays[k] = Mathf.Clamp(v, 0f, 100f); } }
    }
}
