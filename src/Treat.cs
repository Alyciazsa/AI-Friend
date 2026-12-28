using System;
using System.Collections.Generic;
using Il2CppDRS.Database.Items;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.SerializableGuid;
using ITDShared;
using UnityEngine;

namespace ITDFriend
{
    /// A click on a player who is hurt: the friend goes there and uses medicine out of its own bag, or food if it has none. It takes as long as holding
    /// the key does for you, and the same rules count. With two players the PC that leads does it, for the other player their own PC has the last word.
    static unsafe partial class Friend
    {
        static Func<SerializableGuid, bool> cOffer; static Func<Survivor> cOther; static Func<InventoryItemDefinition, string> cWhyNot;

        const float TreatFrom = 1.15f, TreatTo = 1.6f, TreatWait = 45f;
        static bool treating, treatOther; static float treatFor, treatUntil, treatLife, treatAsked, nextTreat; static readonly Sign treatSign = new();
        static readonly HashSet<string> treatNo = new(); // what their PC said no to, for this order
        static float seesTreat, seesTreatAt = -9f; static bool seesTreatOther; // the PC that does not lead

        static Survivor PatientOf(bool other) => other ? cOther?.Invoke() : You;

        /// The word for a click on a player's body, and with go the order. Null: the click means something else. At full health a click on yourself still means "Wait here".
        static string ClickOnPlayer(Vector3 at, bool go)
        {
            if (EnemyAt(at) != null) return null; CharacterRoot best = null; bool other = false; float least = .45f;
            foreach (var (r, o) in new[] { (Watching ? null : Me, false), (Other, true) })
            {
                if (r == null || r.m_isDisposed || DownedOne(r.Pointer) != null) continue; var p = r.CharacterTransform.position; float x = Mathf.Abs(p.x - at.x), high = StanceOf(r) == Il2CppDRS.Game.Character.States.MotorControls.CharacterStance.Sneaking ? 1.45f : 1.95f;
                if (x < least && at.y > p.y + .35f && at.y < p.y + high) { least = x; best = r; other = o; }
            }
            if (best == null || PatientOf(other) is not { } s) return null;
            if (go) treatNo.Clear(); bool self = go ? bossIsOther == other : !other; if (HealBox.Whole(s)) return self ? null : NameOf(s) + HealBox.FullHealth;
            if (!go) return self ? "Treat me" : "Treat them";
            if (Pick(s, other) < 0) { if (go) Speak(Talk.NoMedicine, 2f); string no = "No medicine or food for that"; if (bossIsOther) SayBoth(no, root.CharacterTransform.position + Vector3.up * 1.9f); return no; }
            toSearch.Clear(); Give(Order.Follow); leaving = false; treating = true; treatOther = other; treatFor = treatAsked = 0f; treatUntil = Time.time + TreatWait; return self ? "Treat me" : "Treat them";
        }

        /// The place in the friend's bag of what helps best: a kit when much health is missing, other medicine when little is, food if there is no medicine.
        static int Pick(Survivor s, bool other)
        {
            var l = Bag?.m_contents; int best = -1; float most = 0f; float missing = s.m_model.m_health.MaxValue - s.m_model.m_health.Value;
            for (int i = 0; l != null && i < l.Count; i++)
            {
                if (l[i]?.m_itemDefinition is not { } d || l[i].Count <= 0 || !HealBox.Fits(d) || treatNo.Contains(d.name) || (other ? cWhyNot(d) : HealBox.NoUse(s, d)) != null) continue;
                bool can = HealBox.Can(Bag, i, s); if (!can && !other) continue; // the medicine against an illness, for somebody who is not ill
                float good = !can ? .5f : HealBox.Medicine(d) ? HealBox.IsKit(d) == missing >= 40f ? 3f : 2f : 1f; if (good > most) { most = good; best = i; }
            }
            return best;
        }

        /// While it is on this order. False: there is nothing (more) to do.
        static bool Treats(Vector3 my, bool sneaking, float now, float dt)
        {
            if (!treating) return false; var r = treatOther ? Other : Me; var s = PatientOf(treatOther);
            if (r == null || r.m_isDisposed || s == null || now > treatUntil || DownedOne(r.Pointer) != null) { treating = false; return false; }
            if (treatAsked > 0f) { StopWalking(); why = "treats"; if (now - treatAsked > 3f) treating = false; return true; }
            var at = r.CharacterTransform.position; float far = Apart(my, at); bool quiet = sneaking || now - sneakSeen < 1f;
            if (far > (treatFor > 0f ? TreatTo : TreatFrom)) { treatFor = 0f; why = "comes to treat"; WalkTo(r, at, .8f, 1f, far > RunFrom && !quiet, quiet); return true; }
            int i = Pick(s, treatOther); if (i < 0) { treating = false; return false; } // somebody else was quicker
            StopWalking(); Keys[Sneak] = (byte)(quiet ? 1 : 0); why = "treats"; float life = s.m_model.m_health.Value; if (life < treatLife - .5f || now - hitAt < .5f) treatFor = 0f; treatLife = life; if (treatFor == 0f) Speak(Talk.Treating, 8f);
            treatFor += dt; if (now >= nextTreat) { nextTreat = now + .2f; float part = treatFor / N(Set.HealSeconds); bool o = treatOther; Send(Mail.Treat, w => { w.Write(part); w.Write(o); }); }
            if (treatFor < N(Set.HealSeconds)) return true;
            treatFor = 0f; var d = Bag.m_contents[i].m_itemDefinition; var what = d.Guid;
            if (treatOther) { if (cOffer(what)) treatAsked = now; else treating = false; return true; }
            treating = false; bool did = Coop ? cGive(s, what) : HealBox.Can(Bag, i, s) && HealBox.Use(Bag, i, s); if (did && Coop) Bag.m_contents[i].RemoveCount(1);
            Treated(d, s, did); return true;
        }

        static void Treated(InventoryItemDefinition d, Survivor s, bool did)
        {
            FriendMod.Log.Msg($"{NameOf(who)} treats {NameOf(s)} with {d.name}: {did}"); if (root != null) SayBoth(did ? "Used: " + Id(d.Guid) : Id(s.m_guid) + " can't use it now.", root.CharacterTransform.position + Vector3.up * 1.9f);
        }

        /// The answer of the other player's PC.
        static void TookIt(SerializableGuid what, bool took, string whyNot)
        {
            bool on = treating; treating = false; treatAsked = 0f; var l = Bag?.m_contents;
            if (!took)
            {
                for (int i = 0; l != null && i < l.Count; i++) if (l[i]?.m_itemDefinition is { } d && Same(d.Guid, what)) treatNo.Add(d.name);
                if (on && cOther?.Invoke() is { } p && Pick(p, true) >= 0) { treating = true; treatFor = N(Set.HealSeconds); return; } // the next thing in the bag, without waiting again
                if (root != null) SayBoth(whyNot, root.CharacterTransform.position + Vector3.up * 1.9f); return;
            }
            for (int i = 0; l != null && i < l.Count; i++) if (l[i]?.m_itemDefinition is { } d && Same(d.Guid, what) && l[i].Count > 0) { l[i].RemoveCount(1); if (cOther?.Invoke() is { } s) Treated(d, s, true); return; }
        }

        /// The ring above whoever is treated, on both PCs.
        static void TreatSign()
        {
            if (!Leads) { float ago = Time.time - seesTreatAt; if (Here && ago < .6f && seesTreat > 0f) treatSign.Show(seesTreatOther ? Me : Other, Pictures.Kit, Mathf.Clamp01(seesTreat + Mathf.Min(ago, .4f) / N(Set.HealSeconds))); else treatSign.Hide(); return; }
            if (Here && treating && treatFor > 0f) treatSign.Show(treatOther ? Other : Me, Pictures.Kit, Mathf.Clamp01(treatFor / N(Set.HealSeconds))); else treatSign.Hide();
        }
    }
}
