using System;
using System.Linq;
using HarmonyLib;
using Il2CppDRS.Database.Character.CharacterData.ShelterCharacter.Traits.TraitDefinitions;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Public;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Static;
using Il2CppInterop.Runtime;
using Il2CppDRS.Input.Glyph.KeyboardGlyphGenerator;
using ITDShared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ITDFriend
{
    /// <summary>
    /// Nobody dies at once. At no health a survivor goes down with temporary health that runs out by 1 per second; hits take from it too.
    /// Until it is gone the other one can help them up: hold the interact button next to them. Your follower does the same for you.
    /// </summary>
    static unsafe partial class Friend
    {
        const float HelpNear = 1.7f;
        const int HoldKey = 0x5; // the interact button, held

        sealed class Fallen
        {
            public Survivor Who; public CharacterRoot Body; public float Left, Full, Helped; public bool You, Lay;
        }
        static Fallen hers, mine;

        static void PatchDown(HarmonyLib.Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(Survivor), nameof(Survivor.AlterHealth)), null, new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(HealthPostfix))));
            h.Patch(AccessTools.Method(typeof(Survivor), nameof(Survivor.DRS_Game_Damage_IDamageReceiver_Damage)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(YouHurtPrefix))));
        }

        /// Everything that takes health from a survivor ends here.
        static void HealthPostfix(Survivor __instance)
        {
            try
            {
                if (!Leads || !OnTrip || !Here || who == null || __instance?.m_model is not { m_health: { } life } model || life.Value > Low * 1.5f || life.m_minValue < Low) return;
                bool her = model.Guid.Equals(who.m_model.Guid);
                if (her && hers == null) { hers = GoDown(__instance, root, false, life); Speak(Talk.Down, 5f); if (mine != null) hers.Left = mine.Left = 0f; else if (SomeoneStands) SayDown(__instance); } // nobody is left to help: both die
                else if (!her && !Coop && mine == null && Me != null) { mine = GoDown(__instance, Me, true, life); if (hers != null) hers.Left = mine.Left = 0f; }
            }
            catch (Exception e) { FriendMod.Complain("Going down: " + e); }
        }

        const float Low = Falling.Low;
        static void KeepLast()
        {
            bool can = Leads && OnTrip && Here && who is { m_model: { m_health: { Value: > 0f } } };
            if (!can) { Falling.LetGoAll(); return; }
            Falling.Keep(who.m_model.m_health); if (!Coop && Me != null && game.m_survivorManager.TryGetSurvivorFromCharacterRoot(Me, out var i)) Falling.Keep(i.m_model.m_health);
        }

        static bool YouHurtPrefix(Survivor __instance, Il2CppDRS.Game.Damage.Damage __0)
        {
            if (mine == null || __0 == null || mine.Who.Pointer != __instance.Pointer) return true;
            HitWhileDown(mine, __0.m_damageAmount); return false;
        }

        static void HitWhileDown(Fallen f, float amount)
        {
            f.Left -= Falling.Amount(f.Who, amount); f.Helped = otherHelp = 0f; hits++; nextDown = 0f;
        }

        static Fallen GoDown(Survivor s, CharacterRoot body, bool you, Il2CppDRS.Model.ClampedObservableFloat life)
        {
            life.Value = Low; float full = life.MaxValue * N(you ? Set.YouTimes : Set.FollowerTimes);
            FriendMod.Log.Msg($"{NameOf(s)} is down, temporary health {full:0}");
            LowerGun(); Falling.Knock(body); if (you) Give(Order.Follow);
            return new Fallen { Who = s, Body = body, Left = full, Full = full, You = you };
        }

        static void UpdateDown()
        {
            KeepLast(); if (Coop && !Leads) { FarDown(); return; } far = null;
            if (hers != null && (!Here || hers.Body.Pointer != root.Pointer)) Forget(ref hers);
            if (mine != null && (mine.Body.m_isDisposed || !OnTrip)) Forget(ref mine);
            RedLook.Show(mine != null); if (hers == null && mine == null) { downSign.Hide(); return; } if (Time.timeScale == 0f) return;
            float dt = Time.deltaTime; if (mine != null && who is { m_model: { IsDead: true } }) mine.Left = 0f; // nobody is left to help
            if (hers != null) LieThere(hers, dt); if (mine != null) LieThere(mine, dt);
            if (hers != null && Coop && !SomeoneStands) hers.Left = 0f; // nobody is left to help
            if (hers != null) HelpUp(hers, Helping(hers), dt, TheirHelp);
            if (hers is { Left: <= 0f }) { var f = hers; if (mine != null) mine.Left = 0f; Forget(ref hers); Dies(f); }
            if (mine is { Left: <= 0f }) { var f = mine; Forget(ref mine); Dies(f); }
            if (mine != null) downSign.Show(Me, Pictures.Kit, mine.Helped / N(Set.HelpSeconds), Mathf.CeilToInt(mine.Left), Mathf.RoundToInt(mine.Full)); else downSign.Hide();
        }

        static void Forget(ref Fallen f) => f = null;

        static void LieThere(Fallen f, float dt)
        {
            f.Left -= dt * N(Set.Loss); f.Lay = Falling.StayDown(f.Body);
        }

        /// You hold the interact button next to the follower and stand still.
        static bool Helping(Fallen f)
        {
            if (Me == null || Watching || IAmDown || !f.Lay || Cursor.visible || Speed(Me) > .3f || Apart(root, Me) > HelpNear) return false;
            if (Moves(Me).Contains("Struggle")) return false; var pad = Players.m_playerInputs; // the game's own button counts too as long as nobody changed the key
            if (!Set.Held(Set.HelpKey) && !(Set.KeyOf(Set.HelpKey) == Key.E && pad != null && *((byte*)pad.Pointer + 0x10 + HoldKey) != 0)) return false;
            KeySign(root, Set.HelpKey, f.Helped / N(Set.HelpSeconds), Mathf.CeilToInt(f.Left), Mathf.RoundToInt(f.Full)); return true;
        }

        static bool HelpUp(Fallen f, bool helping, float dt, float others = 0f)
        {
            f.Helped = Mathf.Max(helping ? f.Helped + dt : 0f, others * N(Set.HelpSeconds)); if (f.Helped < N(Set.HelpSeconds)) return false;
            if (f.You) mine = null; else hers = null;
            float share = Mathf.Clamp01(f.Left / f.Full); var life = f.Who.m_model.m_health; life.Value = life.MaxValue * UnityEngine.Random.Range(Mathf.Min(N(Set.HelpLeast), N(Set.HelpMost)), N(Set.HelpMost)) / 100f;
            Falling.GetUp(f.Body);
            FriendMod.Log.Msg($"{NameOf(f.Who)} is up again with {life.Value:0} health, {share:P0} of the temporary health was left. Injury: {Falling.Injure(f.Who, share)}");
            return true;
        }

        /// When the follower helps you: first the zombies next to you, then you.
        static bool HelpYou(Vector3 my, Vector3 you, float dt)
        {
            if (Coop) return cDown != null && HelpThem(my, dt);
            if (mine == null) return false;
            if (Apart(my, you) > 1.1f) { mine.Helped = 0f; why = "comes to help"; WalkTo(Me, you, .7f, .9f, Apart(my, you) > 3f, false); return true; }
            StopWalking(); Speak(Talk.HelpingUp, 8f); why = "helps you up"; HelpUp(mine, mine.Lay && Time.time - hitAt > .5f, dt); return true;
        }

        static void Dies(Fallen f)
        {
            FriendMod.Log.Msg($"{NameOf(f.Who)} is dead."); var his = f.Who.m_model.m_health; Falling.LetGo(his); his.Value = 0f;
            if (!f.You && status?.m_model?.m_health is { } life) life.Value = 0f;
            if (!f.You) { FollowerDied(f.Who); if (Coop) TellState(); }
        }

    }
}
