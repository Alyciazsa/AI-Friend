using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Game.Dialogue.Bark;
using Il2CppDRS.Game.Public;
using Il2CppDRS.Presentation.Bark;
using Il2CppDRS.SerializableGuid;
using UnityEngine;

namespace ITDFriend
{
    /// What the follower says, in the game's own speech bubble. Zombies do not hear it. Each player sees it in their own language.
    static unsafe partial class Friend
    {
        internal enum Talk : byte { Waiting, GoingIn, KillDone, Risky, Seen, Hiding, Searching, Found, Empty, Full, Locked, Treating, NoMedicine, Hurt, Down, HelpingUp, Coming, Staying, Watched, NoWay }

        static readonly Dictionary<Talk, string[]> English = new()
        {
            [Talk.Waiting] = new[] { "Wait...", "Not yet.", "It's turning.", "Almost..." },
            [Talk.GoingIn] = new[] { "Now!", "Going in.", "My turn." },
            [Talk.KillDone] = new[] { "Got it.", "It's down.", "Done.", "Clear." },
            [Talk.Risky] = new[] { "Too risky.", "Too many.", "Not safe.", "I can't." },
            [Talk.Seen] = new[] { "It saw me!", "Oh no!", "Run!", "Fight!" },
            [Talk.Hiding] = new[] { "Hiding.", "Shh...", "Stay low." },
            [Talk.Searching] = new[] { "Let me look.", "Searching.", "What's here?", "One moment." },
            [Talk.Found] = new[] { "Found some!", "Nice.", "Good stuff." },
            [Talk.Empty] = new[] { "Nothing.", "Empty.", "No luck." },
            [Talk.Full] = new[] { "Bag is full.", "No space.", "Too heavy." },
            [Talk.Locked] = new[] { "It's locked.", "Need a tool.", "Can't open it." },
            [Talk.Treating] = new[] { "Hold still.", "Let me help.", "Almost done." },
            [Talk.NoMedicine] = new[] { "No medicine.", "I have nothing.", "Sorry, none left." },
            [Talk.Hurt] = new[] { "That hurts.", "I'm hurt.", "Need medicine." },
            [Talk.Down] = new[] { "Help me!", "I'm down!", "Over here!" },
            [Talk.HelpingUp] = new[] { "Get up!", "I got you.", "Hold on!" },
            [Talk.Coming] = new[] { "Coming!", "On my way.", "OK." },
            [Talk.Staying] = new[] { "I'll wait.", "OK, here.", "Staying." },
            [Talk.Watched] = new[] { "Too risky. It's facing the door.", "Too risky. It would see me." }, // a zombie stands still and looks at the door
            [Talk.NoWay] = new[] { "I can't get there.", "There's no way through." }, // no way leads to it
        };

        /// The lines for whoever speaks, in the language of this PC. A translation can have its own lines for every way to talk, for men and women, or the same for everybody. Who comes from another mod gets a way to talk by sex and age, as the game knows them.
        static string[] LinesFor(Talk what) { int k = Style(who); return ITDShared.Tongue.Said(what.ToString(), Ways[k], k <= 4 ? "man" : "woman") ?? English[what]; }
        static readonly string[] Ways = { "", "tough man", "polite man", "joker", "older man", "tough woman", "gentle woman", "lively woman", "older woman" };

        static readonly Dictionary<string, int> StyleOf = new() { ["Sebastian"] = 1, ["Norman"] = 1, ["Kirk"] = 1, ["Bowman"] = 1, ["Frank"] = 1, ["Hao"] = 1, ["Rahul"] = 2, ["Otto"] = 2, ["Joe"] = 2, ["Issac"] = 2, ["Hector"] = 2, ["Charlie"] = 2, ["Miguel"] = 2, ["Wayne"] = 3, ["Vince"] = 3, ["Robbie"] = 3, ["Lester"] = 3, ["Leo"] = 3, ["Jett"] = 3, ["Hudson"] = 3, ["Cooper"] = 3, ["Isaiah"] = 4, ["Darrel"] = 4, ["Taylor"] = 5, ["Penny"] = 5, ["Julie"] = 5, ["Eva"] = 5, ["Aubrey"] = 5, ["Tracy"] = 6, ["Michelle"] = 6, ["Mei"] = 6, ["Isabel"] = 6, ["Daphne"] = 6, ["Candy"] = 6, ["Kayla"] = 7, ["Dianne"] = 7, ["Christine"] = 8, ["Barb"] = 8 };

        static int Style(Survivor s)
        {
            if (s?.m_data is not { } d) return 2; if (StyleOf.TryGetValue(ITDShared.Tools.RawName(s).Split(' ')[0], out int k)) return k;
            bool woman = d.m_genderType is var g && !g.IsEmpty() && All<Il2CppDRS.Database.Relationship.CharacterGenderType>().Any(x => Same(x.Guid, g) && x.name == "Female"), old = d.m_characterAge >= 55; return woman ? old ? 8 : 6 : old ? 4 : 2;
        }

        static readonly Dictionary<Talk, float> spokeAt = new(); static readonly Dictionary<Talk, string> lastLine = new();
        static BarkPresenter bubbles; static BarkHandler speech; static BarkBubble bubble; static string speechText; static float speechUntil, speechLift; static SerializableGuid speechLook; static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> corners;
        const float SpeakTime = 2.8f;

        /// Says something for this, once: the same kind of thing not again within so many seconds.
        static void Speak(Talk what, float again = 20f)
        {
            if (!Leads || root == null || root.m_isDisposed) return; float now = Time.time; if (spokeAt.TryGetValue(what, out var t) && now >= t && now - t < again) return; spokeAt[what] = now;
            byte n = (byte)UnityEngine.Random.Range(0, 240); Utter(what, n); Send(Mail.Speak, w => { w.Write((byte)what); w.Write(n); });
        }

        static void Utter(Talk what, byte n)
        {
            if (!Set.Bubbles.Value || !English.ContainsKey(what)) return; var l = LinesFor(what); int i = n % l.Length; if (l.Length > 1 && lastLine.TryGetValue(what, out var last) && last == l[i]) i = (i + 1) % l.Length; lastLine[what] = l[i]; ShowSpeech(l[i]);
        }

        static void ShowSpeech(string text)
        {
            EndSpeech(); if (root == null || root.m_isDisposed) return;
            if (bubbles == null || bubbles.m_barkProviderContext == null) bubbles = UnityEngine.Object.FindFirstObjectByType<BarkPresenter>(); if (bubbles == null) return;
            bool before = Copying(true);
            try
            {
                var s = new BarkHandler(); s.InitialiseSequence(SpeechLook(), new Il2CppDRS.Utils.ContextData.ContextData()); s.AddBarkParticipant(root.m_model.Guid, root.Cast<IBarkParticipant>()); bubbles.BarkSequenceStarted(s.Cast<IBarkSequence>());
                if (!bubbles.m_sequenceBubbles.TryGetValue(s.Cast<IBarkSequence>(), out var ui) || ui == null) return;
                speech = s; bubble = ui; speechText = text; speechUntil = Time.realtimeSinceStartup + SpeakTime; speechLift = 0f; ui.m_followTransform = root.Cast<IBarkParticipant>().FollowTransform; ui.SetVisible(true); KeepSpeech();
            }
            catch (Exception e) { FriendMod.Complain("A speech bubble: " + e); }
            finally { Copying(before); }
        }

        /// Dead Together shares the bubbles of the game between the PCs. Not this one: both PCs make their own.
        static bool Copying(bool on) { if (cCopying == null) return false; bool before = cCopying(); cCopying() = on; return before; }

        /// The game only shows a bubble for one of its own conversations, so one of these lends its look.
        static SerializableGuid SpeechLook()
        {
            if (!speechLook.IsEmpty()) return speechLook;
            foreach (var all in new[] { bubbles.m_barkPresentationDatabase, bubbles.m_barkProviderContext?.BarkPresentationDatabase })
                if (all != null && all.m_barkSequencePresentationDatas?.m_dict is { Count: > 0 } known) foreach (var kv in known) return speechLook = kv.Key;
            return speechLook;
        }

        /// The game would look the words up in its own texts, so they are put in again. With another bubble in the same place this one goes above it.
        static void KeepSpeech()
        {
            if (speech == null) return; if (bubble == null || root == null || root.m_isDisposed || Time.realtimeSinceStartup > speechUntil) { EndSpeech(); return; }
            if (bubble.m_text?.m_text is { } t && t.text != speechText) t.text = speechText; float lift = 0f;
            if (bubbles != null && Camera.main is { } cam && bubble.m_followTransform is { } mine && mine != null && Edges(bubble, out float low, out _))
                foreach (var kv in bubbles.m_sequenceBubbles)
                {
                    var o = kv.Value; if (o == null || o.Pointer == bubble.Pointer || o.m_bubble == null || !o.m_bubble.activeSelf || o.m_followTransform is not { } its || its == null || Mathf.Abs(its.position.x - mine.position.x) > 2.5f || Mathf.Abs(its.position.y - mine.position.y) > 1f || !Edges(o, out float oLow, out float oTop)) continue;
                    float metre = cam.WorldToScreenPoint(mine.position + Vector3.up).y - cam.WorldToScreenPoint(mine.position).y; if (metre >= 1f) lift = Mathf.Max(lift, Mathf.Clamp(speechLift + (oTop + (oTop - oLow) * .25f - low) / metre, 0f, 3f)); else lift = speechLift;
                }
            if (Mathf.Abs(lift - speechLift) < .01f) return; bubble.m_worldOffset += new Vector3(0f, lift - speechLift, 0f); speechLift = lift;
        }

        static bool Edges(BarkBubble x, out float low, out float top)
        {
            low = top = 0f; if (x == null || x.m_bubbleRect == null) return false; x.m_bubbleRect.GetWorldCorners(corners ??= new(4)); var canvas = x.m_bubbleRect.GetComponentInParent<Canvas>()?.rootCanvas; var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            low = RectTransformUtility.WorldToScreenPoint(cam, corners[0]).y; top = RectTransformUtility.WorldToScreenPoint(cam, corners[1]).y; return true;
        }

        static void EndSpeech()
        {
            var s = speech; speech = null; if (s == null) return; if (speechLift != 0f && bubble != null) bubble.m_worldOffset -= new Vector3(0f, speechLift, 0f); speechLift = 0f; bubble = null; if (bubbles == null) return; bool before = Copying(true);
            try { bubbles.BarkSequenceEnded(s.Cast<IBarkSequence>()); } catch (Exception e) { FriendMod.Complain("A speech bubble: " + e); } finally { Copying(before); }
        }
    }
}
