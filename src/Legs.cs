using System;
using Il2CppDRS.Database.Visuals.Character.Animation.Locomotion;
using Il2CppDRS.Game.Character.Visual.Animations;
using Il2CppDRS.Database.Character.CharacterAttributeData.Locomotion;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Systems.LocomotionSystem;
using Il2CppDRS.Game.Character.States;

namespace ITDFriend
{
    /// The body of the follower comes from the game's strangers. They walk at 1 m/s and need half a second to get there, but the legs play the walk of a survivor,
    /// which is made for 2 m/s: the feet slid 80 cm per metre, those of a survivor 10. So the follower gets the walking settings of a survivor, the same ones as yours. Every PC does it for its own copy.
    static unsafe partial class Friend
    {
        static IntPtr legsOf;

        static CharacterLocomotionSystem LegsOf(CharacterRoot r)
        {
            var all = r?.m_systemsList; for (int i = 0; all != null && i < all.Count; i++) if (all[i]?.TryCast<CharacterLocomotionSystem>() is { } l) return l;
            return null;
        }

        static PrioritizedStanceAnimSet manner; static StanceLocomotionAnimSet mannerIs; static IntPtr mannerOf;

        /// How somebody walks and stands is a list as well. Strangers have one more entry than you, and as soon as they are wary the game puts the slow walk of hostile people there:
        /// 3 seconds a step, at your speed. In that entry the follower gets its own walk, the one all survivors have, and it stays there.
        static void Stance()
        {
            if (mannerOf == root.Pointer && manner != null) return;
            CharacterAnimation an = null; var all = root.m_sharedReferences?.CharacterManager?.m_characterAnimations; if (all == null) return;
            foreach (var kv in all) if (kv.Value?.m_characterRoot is { } x && x.Pointer == root.Pointer) an = kv.Value;
            if (an?.m_stanceAnimSets is not { } sets || an.m_characterPresentation?.StanceLocomotionAnimSet is not { } own) return;
            for (int i = 0; i < sets.Count; i++)
                if (sets[i] is { } one && one.Pointer != an.m_prioritizedStanceAnimSet?.Pointer && one.m_hasData && one.m_stanceSet?.name.StartsWith("NPC") == true)
                {
                    FriendMod.Log.Msg($"Its walk: {own.name} instead of {one.m_stanceSet.name}."); manner = one; mannerIs = own; mannerOf = root.Pointer; one.ChangeStanceSet(own); return;
                }
        }

        static void MannerPrefix(PrioritizedStanceAnimSet __instance, ref StanceLocomotionAnimSet __0)
        {
            try { if (Here && manner != null && mannerIs != null && __instance != null && mannerOf == root.Pointer && __instance.Pointer == manner.Pointer && __0?.name.StartsWith("NPC") == true) __0 = mannerIs; }
            catch (Exception e) { FriendMod.Complain("Its walk: " + e.Message); }
        }

        static void PatchLegs(HarmonyLib.Harmony h) =>
            h.Patch(HarmonyLib.AccessTools.Method(typeof(PrioritizedStanceAnimSet), nameof(PrioritizedStanceAnimSet.ChangeStanceSet)), new HarmonyLib.HarmonyMethod(HarmonyLib.AccessTools.Method(typeof(Friend), nameof(MannerPrefix))));

        static void Legs()
        {
            Stance();
            if (legsOf == root.Pointer) return;
            var from = LegsOf(Me)?.m_data ?? LegsOf(cPuppet?.Invoke())?.m_data; if (from == null || LegsOf(root) is not { m_data: { } old } mine) return; // nobody to take it from yet: again in a moment
            legsOf = root.Pointer; if (old.Pointer == from.Pointer) return;
            mine.m_data = from;
            // the set in use changes with the next stance, so the one of right now has to be changed by hand
            if (Controls(root) is { LocomotionStanceSet: { } now } c)
                foreach (var (a, b) in new[] { (old.m_standingSet, from.m_standingSet), (old.m_sneakingSet, from.m_sneakingSet), (old.m_speedingSet, from.m_speedingSet) })
                    if (a != null && b != null && a.Pointer == now.Pointer) { c.LocomotionStanceSet = b; if (!c.IsOnStairs && b.m_defaultLocomotion is { } d) c.LocomotionData = d.Cast<ILocomotionDataProvider>(); break; }
            FriendMod.Log.Msg($"Walks like a survivor: {from.m_standingSet?.m_defaultLocomotion?.m_forwardMovementData?.m_maxMoveSpeed} m/s instead of {old.m_standingSet?.m_defaultLocomotion?.m_forwardMovementData?.m_maxMoveSpeed}.");
        }
    }
}
