using System;
using HarmonyLib;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Systems.InteractionSystem;
using Il2CppDRS.Game.Environment.Interactable;
using Il2CppDRS.Game.Environment.Interactable.Module.UnlockModule;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Il2CppAnimancer;
using Il2CppDRS.Game.Character.Visual;
using Il2CppDRS.Game.Character.Visual.Animations;
using UnityEngine;

namespace ITDFriend
{
    /// Using things with the game's own use button. The game plays the movement, takes its time, makes the noise and wears out the tool, the same as for you.
    static unsafe partial class Friend
    {
        enum Pressed { Holding, Used, Unlocked, No }

        const int PressKey = 0x6, ReleaseKey = 0x7; const float NoUse = 2.5f, UseMost = 20f;
        static Interactable pressing; static float pressSince, pressCalled, pressNext; static bool pressRelease; static bool pressed, done; static IntPtr gotUsed, gotUnlocked;

        static void PatchPress(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Interactable), nameof(Interactable.DoResponse)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(UsedPostfix))));
            h.Patch(AccessTools.Method(typeof(CharacterInteractionSystem), nameof(CharacterInteractionSystem.DRS_Game_Character_Systems_ICharacterSystem_Simulate)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(LookPrefix))));
            h.Patch(AccessTools.Method(typeof(Interactable), nameof(Interactable.DoUnlock)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(UnlockedPostfix))));
        }
        /// The game's own look around for things to use finds nothing for people who are not survivors, and would let go of this one again in every frame.
        static bool LookPrefix(CharacterInteractionSystem __instance) => pressing == null && usesThere == null || root == null || __instance.m_root?.Pointer != root.Pointer;
        static void UsedPostfix(Interactable __instance, CharacterRoot __0) { if (pressing != null && __0 != null && root != null && __0.Pointer == root.Pointer) { gotUsed = __instance.Pointer; usedAt = Time.time; } }
        static void UnlockedPostfix(Interactable __instance, CharacterRoot __0) { if (pressing != null && __0 != null && root != null && __0.Pointer == root.Pointer) gotUnlocked = __instance.Pointer; }

        /// Holds the button on this thing. Has to be asked again all the time: whoever stops asking lets go.
        static Pressed Press(Interactable it, float now)
        {
            pressCalled = now; if (pressRelease) return Pressed.Holding; if (Controls(root) == null) return Pressed.No;
            if (pressing == null || pressing.Pointer != it.Pointer) { if (Finishing) return Pressed.Holding; if (pressing != null) { LetGo(); return Pressed.Holding; } pressing = it; pressSince = now; pressed = done = false; gotUsed = gotUnlocked = IntPtr.Zero; }
            if (gotUnlocked == it.Pointer) { LetGo(); return Pressed.Unlocked; } if (gotUsed == it.Pointer) { if (Finishing) return Pressed.Holding; LetGo(); return Pressed.Used; }
            if (now - pressSince > (Using ? UseMost : NoUse)) { LetGo(); return Pressed.No; } return Pressed.Holding;
        }

        static bool Using => StateName().Contains("Interacting");
        /// The door is shut before the arm has finished pushing it. Letting go then cuts the movement off, and who was crouched seems to jump up and down again.
        static bool Finishing => pressing != null && gotUsed == pressing.Pointer && !fighting && Time.time - usedAt < 1.3f && Using && StillMoves();
        static CharacterAnimation movesOf; static IntPtr movesRoot; static float usedAt;
        static bool StillMoves()
        {
            if (movesRoot != root.Pointer) { movesRoot = root.Pointer; movesOf = null; if (root.m_sharedReferences?.CharacterManager?.m_characterAnimations is { } all) foreach (var kv in all) if (kv.Value?.m_characterRoot is { } x && x.Pointer == root.Pointer) movesOf = kv.Value; }
            var an = movesOf?.m_animancerComponent; var top = an != null && an.Layers.Count > 0 ? an.Layers[0].CurrentState : null;
            return top?.Clip != null && !movesOf.m_interactingAnimIsLooping && top.NormalizedTime < .97f;
        }

        static void LetGo()
        {
            if (pressing == null) return; var it = pressing; pressing = null; pressRelease = true; if (root == null || root.m_isDisposed) return;
            try { it.CharacterReleaseInteract(root); } catch (Exception e) { FriendMod.Complain("Letting go: " + e); }
            if (Controls(root) is { } c && c.CurrentInteractable?.Pointer == it.Pointer) c.CurrentInteractable = null;
        }

        /// Every frame, after the thinking.
        static void HoldUse()
        {
            if (pressing != null && Time.time - pressCalled > .3f && !Finishing) LetGo();
            if (pressing != null)
            {
                bool busy = Using; *(float*)Keys = 0f; Keys[Sprint] = 0; Keys[HoldKey] = 1; bool press = !busy && Time.time >= pressNext; if (press) pressNext = Time.time + .1f; Keys[PressKey] = (byte)(press ? 1 : 0); Keys[ReleaseKey] = 0;
                // The people of the game who are not survivors have nothing that looks for things to use, so this does what it does for you, with the same functions of the thing.
                Controls(root).CurrentInteractable = pressing; if (done || Time.deltaTime <= 0f) return;
                if (!pressed) { pressed = true; if (pressing.CharacterPressedInteract(root)) { done = true; return; } }
                if (busy || !pressing.RequireInteractingState || Time.time - pressSince > .6f) done = pressing.CharacterHoldingInteract(Time.deltaTime, root);
            }
            else if (pressRelease) { Keys[HoldKey] = Keys[PressKey] = 0; bool busy = Using; Keys[ReleaseKey] = (byte)(busy ? 1 : 0); if (!busy) pressRelease = false; }
        }

        static void ForgetPress() { pressing = null; usesThere = null; usesTold = IntPtr.Zero; pressRelease = false; }

        /// "It is locked", with the tool it needs.
        static string LockedWord(Interactable it) => it.m_unlockModule?.TryCast<IUnlockWithItemModule>() is { } u && !u.UnlockItemGuid.IsEmpty() && NameOf(u.UnlockItemGuid) is { Length: > 1 } n ? "Locked. They need: " + n : "It is locked";
    }
}
