using System;
using System.Linq;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Public;
using Il2CppDRS.Input.Glyph.KeyboardGlyphGenerator;
using Il2CppDRS.Static;
using MelonLoader;
using UnityEngine;
using ITDShared;

namespace ITDFriend
{
    static unsafe partial class Friend
    {
        static readonly Sign keySign = new(), downSign = new(), herSign = new();
        static float signUntil;

        /// While you hold a key: the key in a ring that fills, above the one it is about.
        static void KeySign(CharacterRoot at, MelonPreferences_Entry<string> key, float filled, int left = -1, int full = 0)
        { signUntil = Time.unscaledTime + .1f; keySign.Show(at, Pictures.Of(Set.KeyOf(key)), filled, left, full); }

        static void UpdateSigns()
        {
            bool key = Time.unscaledTime <= signUntil; if (keySign.Shown && !key) keySign.Hide(); TreatSign();
            // Whoever still stands sees how much time is left for the follower. The key takes its place while it is held.
            if (Here && !key && (hers ?? far) is { Full: > 0f } f && f.Body != null && !f.Body.m_isDisposed) herSign.Show(f.Body, Pictures.Kit, hers != null ? f.Helped / N(Set.HelpSeconds) : farTold <= 0f ? 0f : Mathf.Clamp01(farTold + Mathf.Min(Time.time - farAt, .4f) / N(Set.HelpSeconds)), Mathf.CeilToInt(f.Left), Mathf.RoundToInt(f.Full)); else herSign.Hide();
        }


    }
}
