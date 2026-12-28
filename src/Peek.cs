using System;
using System.Linq;
using Il2CppDRS.Game;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.States.ConcreteStates.DoorPeeking;
using Il2CppDRS.Presentation.Camera;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace ITDFriend
{
    /// When the follower looks through a door, you see into the room as well, as if you looked yourself.
    static unsafe partial class Friend
    {
        static bool viewOver; static float yourMove; static Vector3 yourPlace;
        static Il2CppSystem.Type[] peekTypes; static Il2CppSystem.Type[] peekStates => peekTypes ??= new[] { Il2CppType.Of<DoorPeekingParentState>(), Il2CppType.Of<DoorPeekingIdleState>() };

        static bool PeeksForYou(float now) => root != null && !root.m_isDisposed && Me is { m_isDisposed: false } me && Peeking && Boss?.Pointer == me.Pointer
            && me.CharacterTransform.position is var you && root.CharacterTransform.position is var my && Mathf.Abs(you.y - my.y) < 1.5f && Mathf.Abs(you.x - my.x) < 10f && ShutBetween(you, my) == null && Clear(you + Vector3.up * 1.3f, my + Vector3.up * 1.3f);

        /// Camera and sight belong to the one the game's camera follows. For the look through the door that is the follower, with the camera the game has for your own look. As soon as you move they are yours again.
        internal static void ShareView(float now)
        {
            if (Me is not { m_isDisposed: false } me) { viewOver = false; gapWide = 0f; return; }
            var here = me.CharacterTransform.position; if ((here - yourPlace).sqrMagnitude > .0004f) { yourPlace = here; yourMove = now; }
            bool on = now - yourMove > .4f && PeeksForYou(now); if (on && viewOver) { OpenPlates(true); return; } if (on == viewOver) { if (gapWide > 0f) OpenPlates(false); return; }
            if (!on) { ViewBack(); return; }
            var rig = GameCameraRig.Instance; if (rig == null) return;
            viewOver = true; rig.DRS_Game_Public_Camera_ICameraRig_FollowTransform(root.CharacterTransform, Il2CppDRS.Static.CameraType.Character);
            foreach (var t in peekStates) rig.DRS_Game_Public_Camera_ICameraRig_TryPushCharacterCamera(t, false);
        }

        /// Every door has two plates that block the sight, one above the other. For your own look the game moves them apart, so that you see through between them. For the follower it leaves them shut.
        static readonly (Transform It, Vector3 Was, float Way)[] plates = new (Transform, Vector3, float)[2]; static float gapWide;

        static System.Collections.Generic.IEnumerable<Transform> PlatesOf(DoorBehind d)
        {
            // from the door upwards until the plates are below it
            for (var up = d.It.m_interactableObject.transform; up != null; up = up.parent)
            {
                var all = up.GetComponentsInChildren<MeshRenderer>(true).Where(x => x.gameObject.layer == 9 && x.name.Contains("_los_occluder") && Mathf.Abs(x.bounds.center.x - d.At.x) < 1f && Mathf.Abs(x.bounds.center.y - d.At.y) < 3f).Select(x => x.transform).ToList();
                if (all.Count >= 2) return all; if (up.childCount > 60) break;
            }
            return Array.Empty<Transform>();
        }

        static void OpenPlates(bool open)
        {
            if (open && gapWide == 0f)
            {
                plates[0] = plates[1] = default; var at = root.CharacterTransform.position; DoorBehind d = null;
                foreach (var x in doorsHere) if (x.It.m_model != null && x.Look.IsPeeking && Mathf.Abs(x.At.x - at.x) < 1.3f && Mathf.Abs(x.At.y - at.y) < 1.5f) d = x; if (d == null) return;
                foreach (var t in PlatesOf(d))
                    if (t.name.StartsWith("top_los_occluder")) plates[0] = (t, t.localPosition, .35f); else if (t.name.StartsWith("bottom_los_occluder")) plates[1] = (t, t.localPosition, -.15f);
            }
            float to = open ? 1f : 0f; gapWide = Mathf.MoveTowards(gapWide, to, Time.unscaledDeltaTime / .5f);
            // every frame, because the door puts them back itself
            foreach (var p in plates) if (p.It != null) p.It.localPosition = p.Was + (p.It.parent != null ? p.It.parent.InverseTransformVector(Vector3.up * (p.Way * gapWide)) : Vector3.up * (p.Way * gapWide));
        }

        internal static void ViewBack()
        {
            if (!viewOver) return; viewOver = false;
            try
            {
                var rig = GameCameraRig.Instance; if (rig == null || Me is not { m_isDisposed: false } me) return;
                foreach (var t in peekStates) rig.DRS_Game_Public_Camera_ICameraRig_TryPopCharacterCamera(t);
                rig.DRS_Game_Public_Camera_ICameraRig_FollowTransform(me.CharacterTransform, Il2CppDRS.Static.CameraType.Character);
            }
            catch (Exception e) { FriendMod.Complain("View: " + e.Message); }
        }

    }
}
