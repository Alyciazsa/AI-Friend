using System;
using HarmonyLib;
using Il2CppDRS.Database.Noise;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.AI.Senses;
using Il2CppDRS.Game.AI.StimulusProvider;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Noise;
using Il2CppDRS.Game.ShelterCharacter.Traits;
using UnityEngine;

namespace ITDFriend
{
    /// Noises of the follower. In the game two things make the steps, blows and shots of a survivor louder or quieter: the skills and the difficulty setting for noise.
    /// Both leave out everybody nobody plays, so with a quiet setting the follower was heard twice as far as you. Here its noises get the same two.
    /// And who around would hear its steps: the game's own count, with the way the sound takes and how far somebody is in the background.
    static unsafe partial class Friend
    {
        static SurvivorNoise skillsOfNoise; static IntPtr noiseOf;

        static void PatchNoise(HarmonyLib.Harmony h) =>
            h.Patch(AccessTools.Method(typeof(GenericNoise), nameof(GenericNoise.ApplyModifierInternal)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(NoisePostfix))));

        /// The game's own object for a survivor's noise, only asked for what the skills do. It makes no noise by itself.
        static void NoiseLikeYours(Il2CppDRS.Game.Survivor.Survivor s)
        {
            skillsOfNoise = null; noiseOf = IntPtr.Zero; if (root?.m_noise is not { } mine || s?.m_traitsBalancingData is not { } t || s.m_characterTraitSystem is not { } traits) return;
            skillsOfNoise = new SurvivorNoise(game.m_noiseManager, mine.m_characterConfigs, traits.Cast<ICharacterTraitValueRequester>(), t) { m_stateMachine = mine.m_stateMachine };
            skillsOfNoise.GenerateNoiseModifierContextData(); noiseOf = mine.Pointer;
        }

        /// Every noise asks its maker once how far it carries. The follower's body has nothing to say there, so this does.
        static void NoisePostfix(GenericNoise __instance, INoiseIntensityModifier __0)
        {
            try
            {
                if (__0 == null || noiseOf == IntPtr.Zero || __0.Pointer != noiseOf || __instance == null) return;
                if (skillsOfNoise != null) __instance.ApplyModifierInternal(skillsOfNoise.Cast<INoiseIntensityModifier>());
                if (NoiseSetting(__instance.m_data) is var part && part != 1f) __instance.ApplyMaxRangeModifierInternal(part);
            }
            catch (Exception e) { FriendMod.Complain("Its noise: " + e.Message); }
        }

        /// The difficulty setting for noise. 1 when the game counts it for this noise by itself.
        static float NoiseSetting(ANoiseData d)
        {
            if (root?.m_noise?.m_faction is { } side && d != null && game.m_noiseManager?.m_settingsConfigs?.ShouldModifyNoise(side.Guid, d.Guid) == true) return 1f;
            return who?.m_settingsController?.TryGetSettingValue<float>("drs.difficulty.noise_range", out var part) == true ? part : 1f;
        }

        // ---------- who would hear it ----------

        static GenericNoise step; static readonly float[] stepFar = new float[2]; static readonly float[] stepNext = new float[2]; static readonly GenericNoiseData[] stepOf = new GenericNoiseData[2];

        /// How far one step carries now, walking or running. Crouched steps make no noise in this game.
        static float StepFar(bool run)
        {
            int k = run ? 1 : 0; float now = Time.time; if (now < stepNext[k] && now > stepNext[k] - 2f) return stepFar[k]; stepNext[k] = now + 1f; stepFar[k] = 0f;
            if (root?.m_noise is not { m_noiseData: { } d } mine) return 0f; var one = d.DefaultNoiseSet?.m_footstep;
            if (run) foreach (var kv in d.m_characterStateNoises) if (kv.Value?.m_footstep is { } f && (one == null || f.m_maxRange > one.m_maxRange)) one = f;
            stepOf[k] = one; if (one == null) return 0f; step ??= new GenericNoise(); step.m_data = one; step.m_maxRange = one.m_maxRange; step.m_duration = one.m_duration;
            step.ApplyModifierInternal(mine.Cast<INoiseIntensityModifier>()); return stepFar[k] = step.m_maxRange;
        }

        /// How much of such a step from here this one would hear, 0 to 1. The game's own count.
        static float Hears(ThreatAiEntity e, Vector3 here, bool run)
        {
            float far = StepFar(run); int k = run ? 1 : 0; if (far <= 0f || stepOf[k] is not { } one || root.m_noise.m_noiseStimulusProvider is not { } maker) return 0f;
            var ears = e.m_sensorySystem?.TryCast<AiSensorySystem>()?.m_noiseSensors; if (ears == null) return 0f;
            step.m_data = one; step.m_maxRange = step.m_currentRange = far; step.m_position = step.m_groundedPosition = here; step.m_noiseType = one.m_noiseType;
            var heard = new NoiseEvent(step.Cast<INoise>(), maker.Cast<IStimulusProvider>(), root.m_noise.m_faction, default); float most = 0f;
            foreach (var ear in ears) if (ear != null) most = Mathf.Max(most, PathfindingNoiseHelper.GetHearingAmountPercent(ear.Cast<INoiseListener>(), heard, game.m_pathfindingManager));
            return most;
        }

        const float WalkOn = 1f, RunOn = 2.5f; // half a second further on

        /// Would this one, who has noticed nobody yet, notice the follower when it gets up and walks or runs? It hears the steps, also those of the next half second, or it can see this far. Which way it looks now does not count, it may turn round any moment.
        static bool Notices(CharacterRoot r, ThreatAiEntity e, Vector3 p, Vector3 here, bool run)
        {
            float far = StepFar(run), across = p.x - here.x, on = Mathf.Min(run ? RunOn : WalkOn, Mathf.Max(0f, Mathf.Abs(across) - .5f)); var next = new Vector3(here.x + Mathf.Sign(across) * on, here.y, here.z);
            if ((p - next).sqrMagnitude <= far * far && (Hears(e, next, run) > 0f || Hears(e, here, run) > 0f)) return true;
            return Mathf.Abs(p.z - here.z) < 1f && Mathf.Abs(across) <= Senses(r).Far && !AlertName(e).Contains("Dormant") && InView(r);
        }
    }
}
