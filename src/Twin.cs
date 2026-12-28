using System;
using System.Collections.Generic;
using UnityEngine;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppDRS.Presentation.UI.Screens.NpcInteraction;

namespace ITDFriend
{
    /// <summary>
    /// A quest can put one of the group on a map, whoever really is there: Daphne waits for Penny at the butcher shop. With Daphne as the follower
    /// there were two of her. The quest's one can't be seen while the follower is near. In the talk with it, it is shown and the follower is not:
    /// it stands in the right place and has the moves for it.
    /// </summary>
    static unsafe partial class Friend
    {
        sealed class Twin { public Transform At; public Il2CppArrayBase<Renderer> Looks; public bool Hidden; }

        static readonly List<Twin> twins = new List<Twin>();
        static readonly List<Renderer> followerOff = new List<Renderer>();
        static IntPtr twinsOf; static int twinLooks; static float nextTwin, nextTwinSearch;

        static void UpdateTwins()
        {
            float now = Time.unscaledTime; if (now < nextTwin) return; nextTwin = now + .1f;
            if (!Here || who == null) { if (twins.Count > 0 || followerOff.Count > 0) { foreach (var t in twins) Show(t, true); twins.Clear(); FollowerSeen(true); } twinsOf = default; return; }
            if (twinsOf != root.Pointer) { twinsOf = root.Pointer; twinLooks = 0; nextTwinSearch = 0f; twins.Clear(); followerOff.Clear(); }
            if (now >= nextTwinSearch) { nextTwinSearch = now + (++twinLooks < 5 ? 2f : 15f); FindTwins(); } // a quest can go on while one is on the map
            if (twins.Count == 0) return;

            Twin talks = null; var my = root.CharacterTransform.position;
            foreach (var t in twins)
            {
                if (t.At == null || !t.At.gameObject.activeInHierarchy) continue;
                var at = Place(t); if (talks == null && Talking() && (By(Me, at, 4f) || By(Other, at, 4f))) talks = t;
                Show(t, t == talks || Vector3.Distance(my, at) > (t.Hidden ? 18f : 16f));
            }
            FollowerSeen(talks == null || Vector3.Distance(my, Place(talks)) > 6f);
        }

        static bool By(Il2CppDRS.Game.Character.CharacterRoot r, Vector3 at, float far) => r != null && Vector3.Distance(r.CharacterTransform.position, at) < far;

        /// The window of a talk with somebody. The other player's game shows it too.
        static bool Talking() => UnityEngine.Object.FindAnyObjectByType(Il2CppType.Of<NpcInteractionScreen>()) != null;

        static Vector3 Place(Twin t)
        {
            foreach (var r in t.Looks) if (r != null && r.TryCast<SkinnedMeshRenderer>() != null) { var b = r.bounds; return new Vector3(b.center.x, b.min.y, 0f); }
            return t.At.position;
        }

        static void Show(Twin t, bool seen)
        {
            if (t.Hidden != seen || t.At == null) return;
            foreach (var r in t.Looks) if (r != null) r.forceRenderingOff = !seen;
            t.Hidden = !seen; FriendMod.Log.Msg($"{t.At.name} of a quest is {(seen ? "shown" : "hidden, the follower is here")}.");
        }

        static void FollowerSeen(bool seen)
        {
            if (seen) { foreach (var r in followerOff) if (r != null) r.forceRenderingOff = false; followerOff.Clear(); return; }
            if (followerOff.Count > 0) return;
            foreach (var r in root.CharacterTransform.GetComponentsInChildren<Renderer>(true)) if (r != null && !r.forceRenderingOff) { r.forceRenderingOff = true; followerOff.Add(r); }
        }

        /// A figure of a quest is the follower when it has the same body, "DaphneVisual". Who is only in the quest of the follower, like Brooks in the one of Sebastian, is somebody else.
        static void FindTwins()
        {
            twins.RemoveAll(t => t.At == null); string body = null;
            foreach (var a in root.CharacterTransform.GetComponentsInChildren<Animator>(true)) if (a.name.EndsWith("Visual(Clone)")) { body = a.name[..^7]; break; }
            if (body == null) return;
            foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<Animator>(), FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var a = o.Cast<Animator>(); if (!a.name.StartsWith(body) || a.name.EndsWith("(Clone)") || !a.gameObject.scene.IsValid() || twins.Exists(t => t.At.Pointer == a.transform.Pointer)) continue; // the game's living people are clones
                if (a.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) twins.Add(new Twin { At = a.transform, Looks = a.GetComponentsInChildren<Renderer>(true) });
            }
        }
    }
}
