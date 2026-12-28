using System;
using HarmonyLib;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Game.Public.PresentationCallbackHandlers;
using Il2CppDRS.Game.Survivor;
using ITDShared;
using UnityEngine;

namespace ITDFriend
{
    /// The third box for medicine and food, holding a key to use what lies in it, and health that comes back slowly. On a trip only.
    static unsafe partial class Friend
    {
        static readonly Regen.Numbers feed = new();
        static bool fed;

        static void PatchHeal(HarmonyLib.Harmony h)
        {
            Kits.Patch(h); HealBox.Patch(h); Regen.Patch(h);
            Regen.PatchEating(h, s => !fed ? null : (who != null && s.Pointer == who.Pointer ? Leads : !Coop && You is { } you && you.Pointer == s.Pointer) ? feed : null);
        }

        static Survivor You => Me != null && game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var you) ? you : null;

        /// With Dead Together its own part does this for the two players; here only the follower is left.
        static void Feed(float dt)
        {
            Tools.Items = game?.m_inventoryManager; Tools.People = game?.m_survivorManager; if (!OnTrip || Me == null) { if (fed && !OnTrip) { fed = false; HealBox.Reset(); Regen.Reset(); } if (!OnTrip) Regen.AtHome(AtHome); return; }
            fed = true; feed.FoodMost = N(Set.FoodMost); feed.Seconds = N(Set.HealEvery); feed.PerFood = N(Set.HealPerFood); feed.Keep = N(Set.HungerKept);
            var you = Coop ? null : You; HealBox.Update(you);
            if (you != null) { Regen.Tick(you, mine == null, dt, feed); HoldToHeal(you, dt); }
            if (who != null && Here && Leads) Regen.Tick(who, hers == null, dt, feed);
        }

        static void HoldToHeal(Survivor you, float dt)
        {
            bool held = Set.Held(Set.HealKey); if (!held) { HealBox.Hold(false, false, 0f, 1f, null, null, null, null, null); return; }
            HealBox.Target For(Survivor s, CharacterRoot body) => new() { Body = body, Name = NameOf(s), Health = s.m_model.m_health.Value, WhyNot = at => HealBox.WhyNot(s, at), Use = at => HealBox.Use(you.m_inventory, at, s) };
            var near = who != null && Here && hers == null ? new[] { For(who, root) } : Array.Empty<HealBox.Target>();
            HealBox.Hold(true, mine == null && !Popup.Busy, dt, Set.HealSeconds.Value, Me, For(you, Me), near, Say, (at, part) => KeySign(at, Set.HealKey, part));
        }
    }
}
