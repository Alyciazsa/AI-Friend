using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Il2CppDRS.SerializableGuid;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Environment.Traversal;
using Il2CppDRS.Database.AI.Pathfinding;
using Il2CppDRS.Database.Pathfinding;
using Il2CppDRS.Pathfinding.Web;
using Il2CppPikPok.UI;

namespace ITDFriend
{
    /// Telling the friend what to do: the middle mouse button and a pointer of our own, because the game hides the mouse pointer on trips.
    /// A click on a hiding spot = hide there, on a zombie = kill it quietly while it has noticed nobody, else fight it, anywhere else = wait there.
    /// Holding the button = come back to me. What was ordered rises as a word from the place that was clicked.
    static unsafe partial class Friend
    {
        const float HoldFor = 1f, PointerStays = 2.5f;

        static Vector2 pointer;
        static float pointerUntil, pressedAt = -1f, saidAt = -99f;
        static bool pressedSeen;
        static ACoverVolume[] spots = Array.Empty<ACoverVolume>();
        static PathfindingConnection[] floors = Array.Empty<PathfindingConnection>();

        static void NewMap()
        {
            spots = All<ACoverVolume>().Where(x => x.gameObject.scene.IsValid()).ToArray();
            var l = new List<PathfindingConnection>();
            foreach (var x in All<PathfindingWebInstance>())
                if (x.gameObject.scene.IsValid() && x.m_webAsset is { } w)
                    foreach (var c in w.m_connections) if (c?.m_traversableBy?.TryCast<TraversalFlagsAsset>() is { } f && ((int)f.m_flags & 1) != 0) l.Add(c);
            floors = l.ToArray(); ForgetWays(); FindDeep();
        }

        /// The floor below (or just above) a point, from the game's own net. Only the places in front count, not the stairs at the back.
        static bool Floor(Vector3 at, out Vector3 floor)
        {
            floor = default; float best = 99f;
            foreach (var c in floors)
            {
                Vector3 a = c.m_fromNode.m_position, b = c.m_toNode.m_position; if (Mathf.Abs(a.z) > .5f || Mathf.Abs(b.z) > .5f) continue;
                float x = Mathf.Clamp(at.x, Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x)), y = Mathf.Abs(b.x - a.x) < .01f ? a.y : Mathf.Lerp(a.y, b.y, (x - a.x) / (b.x - a.x));
                float down = at.y - y, off = Mathf.Abs(at.x - x) * 3f + (down >= -.4f ? Mathf.Abs(down) * .5f : -down * 4f);
                if (off < best) { best = off; floor = new Vector3(x, y, 0f); }
            }
            return best < 6f;
        }

        // ---------- the pointer ----------

        static Canvas canvas;
        static RectTransform dot, note; static CanvasGroup noteFade;
        static Image ring;
        static ASmartText words;
        static string said = ""; static Vector3 saidFrom; static bool saidByMe;

        static void Listen()
        {
            var me = Me; bool on = Here && me != null && !Watching && !Cursor.visible && Time.timeScale > 0f && status?.m_model.m_health.Value > 0f;
            float now = Time.realtimeSinceStartup; if (!on) { pressedAt = -1f; if (canvas != null) dot.gameObject.SetActive(false); DrawWords(now); return; }
             var mouse = Mouse.current; bool down = false;
            if (mouse != null)
            {
                var move = mouse.delta.ReadValue(); down = mouse.middleButton.isPressed;
                if (move.sqrMagnitude > 0f || down && !pressedSeen) Wake(me, now);
                pointer += move; pointer.x = Mathf.Clamp(pointer.x, 0f, Screen.width); pointer.y = Mathf.Clamp(pointer.y, 0f, Screen.height);
            }
            Press(down || testDown, now);
            Draw(now); DrawWords(now);
        }
        static bool testDown;

        static void Wake(CharacterRoot me, float now)
        {
            if (now > pointerUntil && Camera.main is { } cam) { var s = cam.WorldToScreenPoint(me.CharacterTransform.position + Vector3.up); pointer = new Vector2(s.x, s.y); }
            pointerUntil = now + PointerStays;
        }

        static void Press(bool down, float now)
        {
            if (down && !pressedSeen) pressedAt = now;
            else if (down && pressedAt >= 0f && now - pressedAt >= HoldFor) { pressedAt = -1f; ComeToMe(); }
            else if (!down && pressedAt >= 0f) { pressedAt = -1f; if (EnemyUnder() is { } e) Obey(e.CharacterTransform.position + Vector3.up); else if (PointAt(out var at)) Obey(at, BoxAt(at) != null); }
            pressedSeen = down;
        }

        static bool PointAt(out Vector3 at)
        {
            at = default; if (Camera.main is not { } cam) return false;
            var ray = cam.ScreenPointToRay(new Vector3(pointer.x, pointer.y, 0f)); if (Mathf.Abs(ray.direction.z) < .001f) return false;
            at = ray.origin + ray.direction * (-ray.origin.z / ray.direction.z); return true;
        }

        /// A word that rises and fades: from a place on the map, or above the survivor you play.
        static void Say(string what, Vector3 from) { said = Told(what); saidFrom = from; saidByMe = false; saidAt = Time.realtimeSinceStartup; saidFor = WordsStay; }
        static void Say(string what) { Say(what, default); saidByMe = true; }
        /// People and things come as [id], so that each player reads their names in the own language.
        static string Told(string what)
        {
            if (!what.Contains('[')) return ITDShared.Tongue.T(what);
            string Name(string id) { if (!Guid.TryParse(id, out var g)) return id; var s = *(SerializableGuid*)&g; return game.m_survivorManager.GetSurvivorById(s) is { } p ? NameOf(p) : NameOf(s); }
            return string.Join(", ", what.Split(new[] { ", " }, StringSplitOptions.None).Select(x => ITDShared.Tongue.T(System.Text.RegularExpressions.Regex.Replace(x, @"\[(.+?)]", m => Name(m.Groups[1].Value)))));
        }
        static string Id(SerializableGuid id) => $"[{G(id)}]";

        /// What a click on this point means; with go it is done. thing: you see no zombie there, also when one stands close by.
        static string Click(Vector3 at, bool go, bool thing = false)
        {
            if (DownedAt(at) is { } d) { if (go) HelpFirst(d); return "Help them up"; }
            if (!thing && ClickOnPlayer(at, go) is { } word) return word;
            if (!thing && EnemyAt(at) is { } e)
            {
                bool quiet = !Stirred(e); // front or back does not matter: it is calm = kill it quietly
                if (go) { toSearch.Clear(); target = e; Give(quiet ? Order.Sneak : Order.Attack); }
                return quiet ? "Kill it quietly" : "Attack";
            }
            ACoverVolume hide = null; foreach (var s in spots) if (hide == null && s != null && s.isActiveAndEnabled && InSpot(s, at)) hide = s;
            if (BoxAt(at) is { } b && (hide == null || Mathf.Abs(at.x - b.At.x) < Mathf.Abs(at.x - Middle(hide)) + .15f)) { if (go) Search(b, false); return "Search this"; }
            if (SpotAt(at, out var area) is { } way && (hide == null || HasLock(way))) { if (go) OpenSpot(way, area); return "Open this"; }
            if (hide != null) { if (go) { toSearch.Clear(); spot = hide; Give(Order.Hide); } return "Hide here"; }
            if (!Floor(at, out var f)) return "";
            if (go) { toSearch.Clear(); waitAt = f; Give(Order.Wait); Speak(Talk.Staying, 1f); }
            return "Wait here";
        }

        static float Middle(ACoverVolume s) => s.GetComponent(Il2CppType.Of<Collider>())?.TryCast<Collider>() is { } c ? c.bounds.center.x : s.transform.position.x;
        static bool InSpot(ACoverVolume s, Vector3 at)
        {
            var c = s.GetComponent(Il2CppType.Of<Collider>())?.TryCast<Collider>(); if (c == null) return false; var b = c.bounds;
            float wide = Mathf.Max(.1f, .5f - b.extents.x); return at.x > b.min.x - wide && at.x < b.max.x + wide && at.y > b.min.y - .2f && at.y < b.min.y + 1.9f;
        }

        /// The enemy you see under the pointer, also one that stands further back. All of the body counts.
        static CharacterRoot EnemyUnder()
        {
            if (Camera.main is not { } cam) return null; CharacterRoot best = null; float least = 1f;
            foreach (var (r, _) in Enemies())
            {
                Vector3 p = r.CharacterTransform.position, a = cam.WorldToScreenPoint(p), b = cam.WorldToScreenPoint(p + Vector3.up * 1.9f); if (a.z <= 0f) continue; float high = Mathf.Max(b.y - a.y, 1f);
                if (pointer.y < a.y - high * .15f || pointer.y > b.y + high * .15f) continue;
                float off = Mathf.Abs(pointer.x - a.x) / Mathf.Max(high * .4f, 14f); if (off < least) { least = off; best = r; }
            }
            return best;
        }

        static CharacterRoot EnemyAt(Vector3 at)
        {
            CharacterRoot best = null; float least = .85f;
            foreach (var (r, _) in Enemies())
            {
                var p = r.CharacterTransform.position; float x = Mathf.Abs(p.x - at.x);
                if (x < least && at.y > p.y - .3f && at.y < p.y + 2.2f) { least = x; best = r; }
            }
            return best;
        }

        static void Draw(float now)
        {
            if (now > pointerUntil) { if (canvas != null) dot.gameObject.SetActive(false); return; }
            if (canvas == null) Build();
            dot.gameObject.SetActive(true);
            float k = 1080f / Screen.height; var at = pointer * k; dot.anchoredPosition = at;
            bool holding = pressedAt >= 0f && now - pressedAt > .2f; ring.gameObject.SetActive(holding); ring.fillAmount = Mathf.Clamp01((now - pressedAt) / HoldFor);
        }

        const float WordsStay = 1.8f, WordsRise = 46f; static float saidFor = WordsStay;

        static void DrawWords(float now)
        {
            float t = (now - saidAt) / saidFor; if (said.Length == 0 || t >= 1f || Camera.main is not { } cam || Me is not { } me) { if (note != null) note.gameObject.SetActive(false); return; }
            if (canvas == null) Build(); if (words == null) MakeWords(); if (words == null) return;
            var at = cam.WorldToScreenPoint(saidByMe ? me.CharacterTransform.position + Vector3.up * 2.1f : saidFrom); note.gameObject.SetActive(at.z > 0f); float k = 1080f / Screen.height, half = words.preferredWidth / 2f + 12f;
            if (words.text != said) words.text = said; noteFade.alpha = Mathf.Clamp01(t / .06f) * Mathf.Clamp01((1f - t) / .35f);
            note.anchoredPosition = new Vector2(Mathf.Clamp(at.x * k, half, Mathf.Max(half, Screen.width * k - half)), Mathf.Clamp(Mathf.Min(at.y * k + 18f + WordsRise * (1f - (1f - t) * (1f - t)), UnderSpeech(at.x * k, half, k)), 24f, 1056f));
        }

        /// The words rise up to the speech bubble, never over it.
        static float UnderSpeech(float x, float half, float k)
        {
            if (speech == null || bubble == null || bubble.m_followTransform == null || Camera.main == null || !Edges(bubble, out float low, out float top) || corners == null) return 9999f; float mid = Camera.main.WorldToScreenPoint(bubble.m_followTransform.position).x * k;
            return Mathf.Abs(mid - x) < half + 110f ? low * k - 24f : 9999f;
        }

        static void Build()
        {
            var root = new GameObject("AI Friend pointer"); UnityEngine.Object.DontDestroyOnLoad(root);
            canvas = root.AddComponent(Il2CppType.Of<Canvas>()).Cast<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 28900;
            var scale = root.AddComponent(Il2CppType.Of<CanvasScaler>()).Cast<CanvasScaler>(); scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scale.referenceResolution = new Vector2(1920f, 1080f); scale.matchWidthOrHeight = 1f;
            dot = Picture(root.transform, Circle(64, .20f, .34f), 40f, out _);
            Picture(dot, Circle(64, 0f, .10f), 40f, out _).anchorMin = Vector2.one * .5f; var inner = dot.GetChild(0).Cast<RectTransform>(); inner.anchorMax = Vector2.one * .5f; inner.anchoredPosition = Vector2.zero;
            var r = Picture(dot, Circle(64, .38f, .49f), 56f, out ring); r.anchorMin = r.anchorMax = Vector2.one * .5f; r.anchoredPosition = Vector2.zero;
            ring.type = Image.Type.Filled; ring.fillMethod = Image.FillMethod.Radial360; ring.fillOrigin = 2;
        }

        static float nextWords;
        static void MakeWords()
        {
            if (CopyText(canvas.transform) is not { } w) return; var go = w.gameObject;
            try { Finish(w, go); } catch (Exception e) { UnityEngine.Object.DestroyImmediate(go); note = null; noteFade = null; nextWords = Time.realtimeSinceStartup + 2f; FriendMod.Complain("The words: " + e.Message); } // never a half finished one on the screen
        }
        static void Finish(ASmartText w, GameObject go)
        {
            w.alignment = TextAnchor.MiddleCenter; w.fontSize = 28; w.color = Color.white;
            note = go.transform.Cast<RectTransform>(); note.anchorMin = note.anchorMax = Vector2.zero; note.pivot = new Vector2(.5f, .5f); note.sizeDelta = new Vector2(400f, 36f);
            // the copied text may have brought its own: a second one can't be added, and the copy stayed on screen half finished
            noteFade = (go.GetComponent(Il2CppType.Of<CanvasGroup>()) is { } had ? had : go.AddComponent(Il2CppType.Of<CanvasGroup>())).Cast<CanvasGroup>(); noteFade.alpha = 0f; noteFade.blocksRaycasts = false; var edge = (go.GetComponent(Il2CppType.Of<Outline>()) is { } line ? line : go.AddComponent(Il2CppType.Of<Outline>())).Cast<Outline>(); edge.effectColor = new Color(0f, 0f, 0f, .75f); edge.effectDistance = new Vector2(1.5f, -1.5f); words = w;
        }

        /// A text in the game's own letters: a copy of one the game has on screen. Not every text can be copied, so it goes on to the next one. Null: none now, later again.
        static ASmartText CopyText(Transform parent)
        {
            if (Time.realtimeSinceStartup < nextWords) return null;
            foreach (var like in All<ASmartText>().Where(x => x != null &&
                x.gameObject.scene.IsValid() && x.gameObject.activeInHierarchy && x.name is not ("inlineImages" or "Words")).OrderBy(x => x.GetComponents(Il2CppType.Of<Component>()).Length + x.transform.childCount).Take(5))
            {
                GameObject go = null;
                try
                {
                    go = UnityEngine.Object.Instantiate(like.gameObject.Cast<UnityEngine.Object>(), parent, false).Cast<GameObject>(); go.name = "Words";
                    var w = go.GetComponent(Il2CppType.Of<ASmartText>())?.TryCast<ASmartText>(); if (w is null) { UnityEngine.Object.Destroy(go); FriendMod.Log.Msg("no words in a copy of " + like.name); continue; }
                    foreach (var c in go.GetComponents(Il2CppType.Of<MonoBehaviour>())) if (c is not null && c.Pointer != w.Pointer) UnityEngine.Object.DestroyImmediate(c);
                    for (int i = go.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(go.transform.GetChild(i).gameObject);
                    w.enabled = true; w.raycastTarget = false; if (w.TryCast<Il2CppPikPok.UI.SmartText>() is { } smart) smart.globalFont = "Heading-Super-Bold"; w.fontStyle = FontStyle.Normal; w.resizeTextForBestFit = false; // always the same letters, whatever text was there to copy // else it shows what the game wrote there, for example the date of a new day, until it says something itself
                    w.text = "";
                    w.horizontalOverflow = Il2CppPikPok.UI.HorizontalWrapMode.Overflow; w.verticalOverflow = UnityEngine.VerticalWrapMode.Overflow;
                    var r = go.transform.Cast<RectTransform>(); r.localScale = Vector3.one; go.SetActive(true);
                    return w;
                }
                catch (Exception e) { FriendMod.Complain($"A text to copy ({(like != null ? like.name + " " + string.Join(",", like.GetComponents(Il2CppType.Of<Component>()).Select(x => x?.GetIl2CppType().Name)) : "gone")} -> {(go != null ? string.Join(",", go.GetComponents(Il2CppType.Of<Component>()).Select(x => x?.GetIl2CppType().Name)) : "no copy")}): " + e); if (go != null) UnityEngine.Object.Destroy(go); }
            }
            nextWords = Time.realtimeSinceStartup + 2f; return null;
        }

        static RectTransform Picture(Transform parent, Sprite s, float size, out Image image)
        {
            var go = new GameObject("Picture"); var r = go.AddComponent(Il2CppType.Of<RectTransform>()).Cast<RectTransform>(); r.SetParent(parent, false);
            r.anchorMin = r.anchorMax = Vector2.zero; r.sizeDelta = new Vector2(size, size);
            image = go.AddComponent(Il2CppType.Of<Image>()).Cast<Image>(); image.sprite = s; image.raycastTarget = false; return r;
        }

        static Sprite Circle(int n, float from, float to)
        {
            var px = new Il2CppStructArray<Color32>(n * n);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2((x + .5f) / n - .5f, (y + .5f) / n - .5f).magnitude, soft = 1.5f / n;
                    float a = Mathf.Clamp01((d - from) / soft + .5f) * Mathf.Clamp01((to - d) / soft + .5f); if (from == 0f) a = Mathf.Clamp01((to - d) / soft + .5f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 235f));
                }
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave }; t.SetPixels32(px); t.Apply();
            var s = Sprite.Create(t, new Rect(0f, 0f, n, n), new Vector2(.5f, .5f)); s.hideFlags = HideFlags.HideAndDontSave; return s;
        }
    }
}
