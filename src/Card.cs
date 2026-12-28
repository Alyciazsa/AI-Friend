using System;
using UnityEngine;
using UnityEngine.UI;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Presentation.UI.Character;
using Il2CppDRS.Presentation.UI.Screens;
using Il2CppPikPok.UI;
using ITDShared;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// The follower's picture, name and health above the game's own card at the bottom left. With Dead Together the other player's card stands there, so this one goes above it.
    static unsafe partial class Friend
    {
        const float FaceWide = 140f, FaceHigh = 84f, FaceScale = FaceHigh / 110f, BarWide = 150f, AboveCard = 40f, AboveOther = FaceHigh + 8f;

        static RectTransform card, cardFill, cardName; static Image cardFillImage; static CanvasGroup cardFade; static ASmartText cardText, cardCount;
        static ScavengeHudScreen hud; static RectTransform hudName, face; static SpriteAsyncImage faceImage; static SerializableGuid faceOf; static float nextHud;

        static void ShowCard()
        {
            var name = Here && who != null && Me != null && Alive(out float part, out bool down) && Il2CppPikPok.TreeFlowManager.FlowManager.Instance?.ActiveState?.name == "ScavengeHud" ? HudName() : null;
            if (name == null) { if (card != null) card.gameObject.SetActive(false); return; }
            Alive(out part, out down); if (canvas == null) Build(); if (card == null) BuildCard(); if (cardText == null) { cardText = CopyText(card); if (cardText == null) return; Settle(cardText); }
            string n = NameOf(who); if (cardText.text != n) { cardText.text = n; cardText.fontSize = n.Length > 11 ? 19 : 24; }
            bool pictured = ShowFace(name); float left = pictured ? FaceWide : 0f; if (face != null) face.gameObject.SetActive(pictured);
            cardName = cardText.transform.Cast<RectTransform>(); cardName.anchoredPosition = new Vector2(left + 10f, -17f); cardFill.parent.Cast<RectTransform>().anchoredPosition = new Vector2(left + 10f, 22f);
            if (cardCount == null) { cardCount = CopyText(card); if (cardCount != null) { Settle(cardCount); cardCount.color = new Color(1f, .42f, .36f); } }
            float count = 0f; if (cardCount != null) // down: the temporary health that is left, as a number behind the name
            {
                cardCount.gameObject.SetActive(down); if (down && (hers ?? far) is { } f) { string told = Mathf.CeilToInt(f.Left).ToString(); if (cardCount.text != told) cardCount.text = told; cardCount.fontSize = cardText.fontSize; count = cardCount.preferredWidth + 12f; cardCount.transform.Cast<RectTransform>().anchoredPosition = cardName.anchoredPosition + new Vector2(cardText.preferredWidth + 12f, 0f); }
            }
            card.sizeDelta = new Vector2(left + Mathf.Max(BarWide, cardText.preferredWidth + count) + 20f, pictured ? FaceHigh : 70f);
            var corners = new Il2CppStructArray<Vector3>(4); name.GetWorldCorners(corners); var its = name.GetComponentInParent(Il2CppType.Of<Canvas>())?.TryCast<Canvas>()?.rootCanvas;
            Vector2 p = its != null && its.renderMode != RenderMode.ScreenSpaceOverlay ? RectTransformUtility.WorldToScreenPoint(its.worldCamera, corners[1]) : corners[1]; float unit = 1f / canvas.scaleFactor;
            card.anchoredPosition = new Vector2(p.x * unit - 10f - left, p.y * unit + AboveCard + (Coop ? AboveOther : 0f));
            cardFade.alpha = Seen(name); cardFill.anchorMax = new Vector2(part, 1f);
            cardFillImage.color = down ? new Color(.72f, .1f, .1f) : part > .5f ? new Color(.78f, .88f, .2f) : part > .25f ? new Color(.9f, .62f, .2f) : new Color(.85f, .22f, .18f); card.gameObject.SetActive(true);
        }

        /// How much of the bar is filled. Down: what is left of the time to help, in red.
        static bool Alive(out float part, out bool down)
        {
            var f = hers ?? far; down = f != null; if (f != null) { part = f.Full > 0f ? Mathf.Clamp01(f.Left / f.Full) : 0f; return true; }
            var h = Leads ? who?.m_model?.m_health : status?.m_model?.m_health; part = h != null && h.MaxValue > 0f ? Mathf.Clamp01(h.Value / h.MaxValue) : 0f; return part > 0f;
        }

        static void BuildCard()
        {
            card = Picture(canvas.transform, null, 10f, out var back); card.name = "Follower"; card.pivot = Vector2.zero; back.color = new Color(.1f, .09f, .1f, .72f); cardFade = card.gameObject.AddComponent(Il2CppType.Of<CanvasGroup>()).Cast<CanvasGroup>(); cardFade.blocksRaycasts = false;
            var bar = Picture(card, null, 10f, out var dark); bar.pivot = Vector2.zero; bar.sizeDelta = new Vector2(BarWide, 11f); dark.color = new Color(0f, 0f, 0f, .7f);
            cardFill = Picture(bar, null, 10f, out cardFillImage); cardFill.anchorMin = Vector2.zero; cardFill.anchorMax = Vector2.one; cardFill.offsetMin = new Vector2(1.5f, 1.5f); cardFill.offsetMax = new Vector2(-1.5f, -1.5f);
        }

        static void Settle(ASmartText t)
        {
            t.alignment = TextAnchor.MiddleLeft; t.color = Color.white; var r = t.transform.Cast<RectTransform>(); r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f); r.sizeDelta = new Vector2(300f, 30f);
        }

        /// The survivor's name on the game's card: this card stands above it.
        static RectTransform HudName()
        {
            if (hudName != null && hudName.gameObject.activeInHierarchy) return hudName; if (Time.unscaledTime < nextHud) return null; nextHud = Time.unscaledTime + .25f;
            if (hud == null) hud = UnityEngine.Object.FindAnyObjectByType(Il2CppType.Of<ScavengeHudScreen>())?.TryCast<ScavengeHudScreen>(); hudName = null;
            if (hud?.m_statusUI is { } own) foreach (var r in own.GetComponentsInChildren(Il2CppType.Of<RectTransform>(), false)) if (r.name == "CharacterName") { hudName = r.Cast<RectTransform>(); break; }
            return hudName;
        }

        static float Seen(Transform t)
        {
            float a = 1f; for (; t != null; t = t.parent) if (t.GetComponent(Il2CppType.Of<CanvasGroup>())?.TryCast<CanvasGroup>() is { } g) { a *= g.alpha; if (g.ignoreParentGroups) break; } return a;
        }

        /// A small copy of the picture on the game's own card, with the follower in it.
        static bool ShowFace(RectTransform name)
        {
            var id = who.m_guid; if (id.IsEmpty()) return false;
            try
            {
                var ui = hud?.m_statusUI?.m_nameAndPortraitUi; if (ui == null) return false;
                if (face == null)
                {
                    var big = ui.m_portraitAsync; var around = big?.transform.parent?.GetComponent(Il2CppType.Of<Image>())?.TryCast<Image>(); if (around == null) return false;
                    var box = Picture(card, around.sprite, 10f, out var shape); shape.color = around.color; shape.type = around.type; shape.material = around.material; shape.pixelsPerUnitMultiplier = around.pixelsPerUnitMultiplier;
                    box.gameObject.AddComponent(Il2CppType.Of<Mask>()).Cast<Mask>().showMaskGraphic = around.GetComponent(Il2CppType.Of<Mask>())?.TryCast<Mask>()?.showMaskGraphic ?? false;
                    box.pivot = Vector2.zero; box.sizeDelta = new Vector2(FaceWide, FaceHigh) / FaceScale; box.localScale = new Vector3(FaceScale, FaceScale, 1f); box.anchoredPosition = Vector2.zero;
                    faceImage = UnityEngine.Object.Instantiate(big.gameObject.Cast<UnityEngine.Object>(), box, false).Cast<GameObject>().GetComponent(Il2CppType.Of<SpriteAsyncImage>()).Cast<SpriteAsyncImage>();
                    faceImage.transform.Cast<RectTransform>().anchoredPosition += new Vector2(46f, 0f); faceOf = default; face = box;
                }
                if (!Same(faceOf, id))
                {
                    if (!game.m_visualsData.SurvivorsPresentationDatabase.TryGetValue(id, out var p) || p == null) return false; faceOf = id;
                    faceImage.LoadSprite(CharacterNameAndPortraitUiBase.ResolvePortrait(p.Cast<Il2CppDRS.Database.Visuals.Character.ICharacterNameAndPortrait>(), ui.m_portraitType), false);
                }
                return true;
            }
            catch (Exception e) { FriendMod.Complain("The picture of the follower: " + e); return false; }
        }
    }
}
