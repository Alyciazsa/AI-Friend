using UnityEngine.InputSystem;
using Il2CppDRS.Database.Visuals.Inventory;
using Il2CppDRS.Database.Character.Equipment.Weaponry;
using Il2CppDRS.Database.Character.Equipment.Weaponry.Components;
using Il2CppDRS.FlowContext;
using Il2CppDRS.Game.Location;
using Il2CppDRS.Game.Inventory;
using Il2CppDRS.Model;
using Il2CppDRS.Model.Inventory;
using Il2CppDRS.Model.Item;
using Il2CppDRS.Model.ShelterCharacter;
using Il2CppDRS.Presentation.UI.Screens;
using Il2CppPikPok.UI;
using FlowManager = Il2CppPikPok.TreeFlowManager.FlowManager;
using System;
using System.Linq;
using System.Text;
using HarmonyLib;
using MelonLoader;
using UnityEngine;
using Il2CppInterop.Runtime;
using Il2CppDRS.Database.AI.Wrappers;
using Il2CppDRS.Database.Levels.NpcSpawning;
using Il2CppDRS.Game;
using Il2CppDRS.Game.AI;
using Il2CppDRS.Game.AI.AIEntities;
using Il2CppDRS.Game.AI.Buddy;
using Il2CppDRS.Game.Character;
using Il2CppDRS.Game.Character.Status;
using Il2CppDRS.Game.Input;
using Il2CppDRS.Game.Survivor;
using Il2CppDRS.Model.Location.NpcSpawning;
using Il2CppDRS.Model.NPC;
using Il2CppDRS.Static;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

[assembly: MelonInfo(typeof(ITDFriend.FriendMod), "AI Friend", "1.0.4", "AlyciaX")]
[assembly: MelonGame("PikPok", "IntoTheDeadOurDarkestDays")]
[assembly: HarmonyDontPatchAll]
[assembly: System.Reflection.AssemblyMetadata("DeadTogether", "own")] // it keeps the two PCs the same by itself

namespace ITDFriend
{
    /// <summary>
    /// A human friend who comes along on scavenging trips. The body, the fighting and the way finding are the game's own
    /// (a friendly scavenger that the game has but never uses). This mod gives it a leader: the survivor you play.
    /// </summary>
    public sealed class FriendMod : MelonMod
    {
        internal static MelonLogger.Instance Log;
        static float nextError;

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance; ITDShared.Tools.Log = s => Log.Msg(s); ITDShared.Tools.Complain = Complain;
            ITDShared.Tongue.Start(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.ModsDirectory, "AI Friend"));
            Set.Load(); Friend.Patch(HarmonyInstance);
            Log.Msg("AI Friend 1.0.4");
        }

        public override void OnUpdate() { try { Options.Update(); Friend.Update(); } catch (Exception e) { Complain("Update: " + e); } }

        public override void OnLateUpdate()
        {
            try { Friend.ShareView(Time.time); } catch (Exception e) { Complain("View: " + e.Message); }
        }

        internal static void Complain(string what)
        {
            if (Time.realtimeSinceStartup < nextError) return;
            nextError = Time.realtimeSinceStartup + 5f; Log.Error(what);
        }
    }

    static unsafe partial class Friend
    {
        const string Brain = "HumanThreat_Static_EquipMelee_Follower_VMC", Side = "HumanThreat_Friendly_AnchorPoint_Patrol_Scavenger_BaseballBat", LooksLike = "Scavenger_BaseballBat";
        static string Kind;

        static GameMain game;
        static SerializableGuid id;
        static bool wanted;
        static CharacterRoot root;
        static ThreatAiEntity ai;
        static CharacterInputsRef inputs;
        static NpcStatus status;
        static AiBuddySystem buddy;

        static PlayableCharacterManager Players => game == null ? null : game.m_playableCharacterManager;
        static CharacterRoot Me => Players?.m_selectedCharacterRootCache is { m_isDisposed: false } r ? r : null;
        static bool Here => root != null && !root.m_isDisposed;

        internal static void Patch(HarmonyLib.Harmony h)
        {
            PatchBag(h); PatchGuns(h); PatchLegs(h); PatchNoise(h); PatchDown(h); PatchDeath(h); PatchHeal(h);
            PatchPress(h); PatchBond(h); PatchWalk(h);
            h.Patch(AccessTools.Method(typeof(AiBuddySystem), nameof(AiBuddySystem.LeaderIsValid)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(LeaderPrefix))));
            h.Patch(AccessTools.Method(typeof(AiEntityManager), nameof(AiEntityManager.Simulate)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(BeforeThinking))), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(AfterThinking))));
            h.Patch(AccessTools.Method(typeof(NonPlayableCharacterManager), nameof(NonPlayableCharacterManager.SpawnNpc)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(AppearsPrefix))));
            h.Patch(AccessTools.Method(typeof(NpcStatus), nameof(NpcStatus.DRS_Game_Damage_IDamageReceiver_Damage)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(HurtPrefix))), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(HurtPostfix))));
            h.Patch(AccessTools.Method(typeof(NpcSpawnLayoutModel), nameof(NpcSpawnLayoutModel.AddNpc)), new HarmonyMethod(AccessTools.Method(typeof(Friend), nameof(AddNpcPrefix))));
            harmony = h; PatchMind(h); PatchFollower(h);
        }

        /// The game only lets its militia follow their own people. Our friend may follow the survivor you play.
        static bool LeaderPrefix(AiBuddySystem __instance, CharacterRoot __0, ref bool __result)
        {
            if (buddy == null || __instance.Pointer != buddy.Pointer) return true;
            __result = __0 != null && Boss is { } me && me.Pointer == __0.Pointer; return false;
        }

        /// All commands and what they do right now, for the tests.
        static string Mood() => $"{order} {why} fighting={fighting} enemy={(enemy == null || enemy.m_isDisposed ? "-" : At(enemy.CharacterTransform.position))} alert={AlertName(ai)}";

        static void BeforeThinking() { try { Lead(); } catch (Exception e) { FriendMod.Complain("Leading: " + e); } }
        static void AfterThinking() { try { HoldTableWalk(); HoldKeys(); } catch (Exception e) { FriendMod.Complain("Keys: " + e); } }

        static float nextBody;

        internal static void Update()
        {
            if (game == null) { if (Time.frameCount % 60 == 0) game = UnityEngine.Object.FindAnyObjectByType(Il2CppType.Of<GameMain>())?.TryCast<GameMain>(); return; }
            if (!lookedForCoop) FindCoop(harmony);
            UpdateCoop();
            if (wanted && !Here) Find();
            if (Time.unscaledTime >= nextLook) { nextLook = Time.unscaledTime + (!Here && !AtHome && Me != null ? .1f : .5f); ComeAlong(); if (AtHome || OnTrip) ITDShared.Kits.Halve(game?.m_survivorManager); }
            if (Here) SameHealth(); else if (hears != null && !OnTrip) Listening(false);
            if (Here && Time.unscaledTime >= nextBody) { nextBody = Time.unscaledTime + .2f; SameBody(); Legs(); JumpLikeYou(); }
            UpdateDown(); UpdateDeath(); Popup.Update(); Listen(); HoldToTrade(); Feed(Time.deltaTime); CarryBag(); KeepSpeech(); UpdateSigns(); ShowCard(); WatchPlaces(); TellCloser(); UpdateTwins();
        }

        static float nextLook, tripSince; static Il2CppDRS.Pathfinding.Web.PathfindingWebInstance webNow;
        static IntPtr cameTo; static CharacterRoot homeBody; // whom you played at home. The trip begins for the game while that one still stands in the shelter
        static bool auto; // tests: a stranger comes along

        /// On every trip the friend comes along, once per map: two seconds after you can walk.
        static void ComeAlong()
        {
            if (AtHome && Me is { } atHome) homeBody = atHome;
            bool trip = Me is { } now && now.Pointer != homeBody?.Pointer && !Cursor.visible && Time.timeScale > 0f && game.m_gameCycleManager?.m_currentCycle?.m_currentPhase is { } p && NameOf(p) == "GamePhaseScavenge";
            if (trip && !(webNow != null && webNow.gameObject.scene.IsValid() && webNow.m_webAsset != null)) webNow = All<Il2CppDRS.Pathfinding.Web.PathfindingWebInstance>().FirstOrDefault(x => x.gameObject.scene.IsValid() && x.m_webAsset != null);
            var web = trip ? webNow : null;
            if (web == null) { tripSince = 0f; if (Me == null) return; if (game.m_gameCycleManager?.m_currentCycle?.m_currentPhase is { } home && NameOf(home) == "GamePhaseShelterTask") { coming.Clear(); coopTrip = false; } return; }
            if (web.Pointer == cameTo) return;
            coopTrip |= Coop;
            if (!Leads) { cameTo = web.Pointer; return; } // the friend of the PC that was here first comes to this one too
            var along = Guest ? null : FollowerOf(MySurvivor); if (along == null && !auto) return; // on different maps the follower is with the host
            if (tripSince == 0f) tripSince = Time.time;
            if (Coop && Time.time - tripSince < 2f) return;
            cameTo = web.Pointer; walksIn = true; wentOut = (MySurvivor, along); var said = Spawn(along); if (!said.StartsWith("ok")) FriendMod.Log.Warning("The friend could not come: " + said);
        }

        /// A step behind you when the floor goes on there, else where you stand. Two people on one spot can't start sneaking.
        static Vector3 Beside(CharacterRoot me)
        {
            NewMap(); var at = me.CharacterTransform.position; float back = -Facing(me) * 1.3f;
            foreach (var x in new[] { back, -back }) if (Floor(at + new Vector3(x, .2f, 0f), out var f) && Mathf.Abs(f.x - at.x - x) < .1f && Mathf.Abs(f.y - at.y) < .25f) return f;
            return at;
        }

        static bool walksIn; static Vector3? walkInTo; static float walkInBy;
        /// You come into a map with a few steps. So does the follower: it starts some metres behind you, while the picture is still dark, and walks up to its place.
        static Vector3 FurtherBack(CharacterRoot me, Vector3 place)
        {
            var from = me.CharacterTransform.position; float way = Mathf.Sign(place.x - from.x); if (Mathf.Abs(place.x - from.x) < .5f) return place;
            foreach (var far in new[] { 4.5f, 3.5f, 2.6f })
            {
                bool ok = true; var last = place; for (float x = 1.6f; ok && x <= far + .01f; x += .3f) { ok = Floor(new Vector3(from.x + way * x, last.y + .2f, from.z), out var f) && Mathf.Abs(f.x - from.x - way * x) < .1f && Mathf.Abs(f.y - last.y) < .2f && Clear(last + Vector3.up * .5f, f + Vector3.up * .5f) && Clear(last + Vector3.up * 1.3f, f + Vector3.up * 1.3f); if (ok) last = f; }
                if (ok) return last;
            }
            return place;
        }

        static T[] All<T>() where T : Il2CppSystem.Object => Resources.FindObjectsOfTypeAll(Il2CppType.Of<T>()).Select(x => x.TryCast<T>()).Where(x => x != null).ToArray();
        static bool Same(SerializableGuid a, SerializableGuid b) => *(Guid*)&a == *(Guid*)&b;
        static HarmonyLib.Harmony harmony;

        /// A new number for a friend. All friends end the same way, so both PCs know one when they see it.
        static SerializableGuid NewId() { var g = Guid.NewGuid(); var s = *(SerializableGuid*)&g; ((ulong*)&s)[1] = Mark; return s; }
        static bool IsFriend(SerializableGuid g) => ((ulong*)&g)[1] == Mark;
        const ulong Mark = 0x646E656972464941; // "AIFriend"
        static SerializableGuid KindId() { SerializableGuid s; ((ulong*)&s)[0] = 1; ((ulong*)&s)[1] = Mark; return s; }

        /// Militia only cross doors, vaults, ledges, fences and gaps while they are alert. The friend always may (the game's own set "HumanPassable_AllButDangerous").
        const int Passes = (int)(ObstacleTypeFlags.NoiseObstacle | ObstacleTypeFlags.Door | ObstacleTypeFlags.Vaultable | ObstacleTypeFlags.Ledge | ObstacleTypeFlags.Fence | ObstacleTypeFlags.SwingDoor
            | ObstacleTypeFlags.Boundary | ObstacleTypeFlags.GapJump | ObstacleTypeFlags.LedgeJump | ObstacleTypeFlags.VaultUnder);

        static NpcTypeConfigData own;

        /// The kind of person our friend is: a copy of the game's data, the original stays as it is. Body, way finding and "follow the leader"
        /// come from a militia follower, the side it is on from the friendly scavenger.
        static NpcTypeConfigData OwnKind(NpcTypeConfigData[] kinds)
        {
            var known = game?.m_npcSpawnPopulator?.m_npcTypeConfigDatabase?.m_guidToDefinition; if (known == null) return null;
            if (own != null && own.m_characterPhysics != null) { if (!known.ContainsKey(own.m_guid)) known[own.m_guid] = own; return own; } // the game unloads its body between two trips
            kinds ??= All<NpcTypeConfigData>();
            var brain = kinds.FirstOrDefault(k => k.name == Brain); var side = FactionOf(kinds.FirstOrDefault(k => k.name == Side)?.m_aiData);
            if (brain == null || side == null || brain.m_characterPhysics == null) return null;
            if (own != null) { UnityEngine.Object.Destroy(own.m_aiData); UnityEngine.Object.Destroy(own); own = null; }
            var data = UnityEngine.Object.Instantiate(brain.m_aiData); data.hideFlags = HideFlags.HideAndDontSave; data.name = "AiEntity_Friend";
            if (data.TryCast<HumanAiEntityDataVariant>() is { } v) v.m_overrideFaction = side; else if (data.TryCast<AThreatAiEntityData>() is { } t) t.m_faction = side; else return null;
            own = UnityEngine.Object.Instantiate(brain); own.hideFlags = HideFlags.HideAndDontSave; own.name = "Friend"; own.m_guid = KindId(); own.m_aiData = data;
            known[own.m_guid] = own;
            return own;
        }

        static Il2CppDRS.Database.Faction.Faction FactionOf(AAiEntityData d) => d == null ? null : d.TryCast<HumanAiEntityDataVariant>() is { } v ? v.m_overrideFaction ?? v.m_baseData?.m_faction : d.TryCast<AThreatAiEntityData>()?.m_faction;

        /// Lets the game make the person the way it makes everybody on a map, next to you. It is in no list of the map, so nothing of it is saved.
        static string Spawn(Survivor along = null)
        {
            var me = Me; if (me == null) return "nobody is played";
            var kinds = All<NpcTypeConfigData>(); var kind = Kind != null ? kinds.FirstOrDefault(k => k.name == Kind) : OwnKind(kinds); if (kind == null) return "the game has no " + (Kind ?? Brain);
            SpawnableNpcData like = null;
            foreach (var list in All<SpawnableNpcDataList>())
                foreach (var p in list.m_guidToDefinition ?? new())
                {
                    var name = kinds.FirstOrDefault(k => Same(k.Guid, p.Value.ConfigGuid))?.name;
                    if (like == null && name != null && name.EndsWith(LooksLike)) like = p.Value;
                }
            if (like == null) return "nobody looks like a scavenger";
            var at = Beside(me); walkInTo = null; if (walksIn) { walksIn = false; walkInTo = at; at = FurtherBack(me, at); if (at == walkInTo) walkInTo = null; }
            id = along == null ? NewId() : BodyOf(along);
            var born = new Il2CppSystem.Collections.Generic.List<NpcModel>();
            var point = new NpcSpawnPointData { m_npcGuid = like.m_guid, m_position = at, m_rotation = me.CharacterTransform.rotation };
            var spawn = game.m_npcSpawnPopulator.CreateNewSpawnFromSpawnData(like.TagRequest, like, point, id, true, born);
            if (spawn == null || born.Count == 0) return $"the game made nobody (spawn={spawn != null}, models={born.Count})";
            spawn.m_npcTypeConfigGuid = kind.Guid; spawn.m_spawnPosition = at; id = spawn.m_npcGuid;
            making = game.m_nonPlayableCharacterManager.SpawnNpc(spawn, born[0], true); madeAt = Time.unscaledTime;
            root = null; wanted = true;
            return "ok, health " + born[0].m_health.Value;
        }


        static Il2CppCysharp.Threading.Tasks.UniTask making; static float madeAt;
        /// Tells why the game could not make the body. Without this the reason would be lost.
        static void WhyNot()
        {
            if (madeAt == 0f || Time.unscaledTime < madeAt + 5f) return;
            madeAt = 0f; FriendMod.Log.Warning("The body is not there after 5 seconds: " + making.Status);
            try { making.GetAwaiter().GetResult(); } catch (Exception e) { FriendMod.Log.Warning(e.ToString()); }
        }

        static void Find()
        {
            WhyNot();
            var m = game.m_nonPlayableCharacterManager; if (m == null) return; // at home
            if (!m.m_npcIdToCharacterRoots.TryGetValue(id, out var r) || r == null || r.m_isDisposed) return;
            if (!m.m_aiManager.m_characterRootToAiInputProviders.TryGetValue(r, out var input) || input?.m_aiInputRef == null) return;
            if (!m.m_aiManager.m_characterRootToAiEntity.TryGetValue(r, out var e)) return;
            // While a trip still loads, the body can be there before its health is, or before the survivor's. Then in the next frame.
            if (!m.m_npcStatuses.TryGetValue(r, out var body) || body?.m_model?.m_health == null || OwnerOf(id) is { } o && o.m_model?.m_health == null) return; status = body;
            madeAt = 0f; root = r; inputs = input.m_aiInputRef; ai = e.TryCast<ThreatAiEntity>(); buddy = ai?.m_buddySystem?.TryCast<AiBuddySystem>();
            FriendMod.Log.Msg($"The friend is here. own way finding={ai?.m_pathfindingSystem != null}, can follow={buddy != null}");
            Embody(); NewMind(); NewBag();
        }

        static void Lead()
        {
            if (!Here || !Leads || buddy == null || Boss is not { } me) return;
            if (buddy.m_currentLeader == null || buddy.m_currentLeader.Pointer != me.Pointer) buddy.m_currentLeader = me;
            if (ai?.m_pathfindingSystem?.PathfindingEntity is { } p && p.PassableObstacleFlags != Passes) p.PassableObstacleFlags = Passes;
        }

        // ---------- test commands ----------

        static string At(Vector3 p) => FormattableString.Invariant($"{p.x:0.00},{p.y:0.00},{p.z:0.00}");
        static string NameOf(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase o) => o == null ? "-" : System.Runtime.InteropServices.Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(IL2CPP.il2cpp_object_get_class(o.Pointer)));

        static string Moves(CharacterRoot r)
        {
            var o = new StringBuilder(); var x = r.m_stateMachine?.m_topLevelContainer?.TryCast<Il2CppDRS.Game.Character.States.ACharacterState>();
            for (int i = 0; x != null && i < 8; i++) { o.Append('/' + NameOf(x).Replace("State", "")); x = x.m_currentChildState?.TryCast<Il2CppDRS.Game.Character.States.ACharacterState>(); }
            return o.ToString();
        }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        public static string Command(string[] a)
        {
            switch (a.Length > 1 ? a[1] : "")
            {
                case "spawn": Kind = a.Length > 2 ? a[2] : null; return Spawn();
                case "say":
                    if (!Here) return $"no friend, wanted={wanted}";
                    return $"friend at {At(root.CharacterTransform.position)} hp={status?.m_model.m_health.Value:0} {Mood()} keys={Held()} axis={*(float*)((byte*)inputs.Pointer + 0x10):0.0} path={ai?.m_pathfindingSystem?.TraversalHandler?.CurrentState} {Moves(root)} | me {(Me == null ? "-" : At(Me.CharacterTransform.position) + " " + Moves(Me))}";
                case "click": Obey(new Vector3(F(a[2]), F(a[3]), 0f)); return said; // click x y: as with the middle mouse button on this place
                case "look": return Click(new Vector3(F(a[2]), F(a[3]), 0f), false);
                case "closedoors": Set.CloseDoors.Value = a[2] == "on"; return "ok"; case "bricks": Set.Bricks.Value = int.Parse(a[2]); return "bricks " + Set.Bricks.Value;
                case "bringtools": Set.BringTools.Value = a[2] == "on"; return "ok"; case "autoloot": Set.AutoLoot.Value = a[2] == "on"; return "ok"; case "lootkinds": Set.LootKinds.Value = string.Join(" ", a.Skip(2)); return Set.LootKinds.Value;
                case "come": ComeToMe(); return "ok";
                case "search": { var at = new Vector3(F(a[2]), F(a[3]), 0f); Obey(at, BoxAt(at) != null); return said; } // search x y: as with the middle mouse button on what you see there
                case "spots": return string.Join("\n", spots.Where(x => x != null).Select(x => $"{x.GetIl2CppType().Name} {At(x.GetComponent(Il2CppType.Of<Collider>()).Cast<Collider>().bounds.center)} way {At(x.GetClosestPointOnWeb())} front={x.IsFrontPlaneCover}"));
                case "press": testDown = a[2] == "on"; return "ok";
                case "aim": // aim <its x> <metres to the side> <height> <its y>: the pointer on what you see of it
                {
                    foreach (var (r, e) in Enemies()) if (Mathf.Abs(r.CharacterTransform.position.x - F(a[2])) < 1.5f && Mathf.Abs(r.CharacterTransform.position.y - F(a[5])) < 1f)
                    { var v = Camera.main.WorldToScreenPoint(r.CharacterTransform.position + new Vector3(F(a[3]), F(a[4]), 0f)); pointer = new Vector2(v.x, v.y); pointerUntil = Time.realtimeSinceStartup + 30f; return $"pointer {v.x:0},{v.y:0} depth {v.z:0.0} {AlertName(e)} faces {Facing(r)}"; }
                    return "nobody: " + string.Join(" | ", Enemies().Select(x => At(x.Item1.CharacterTransform.position) + " " + AlertName(x.Item2) + " " + Facing(x.Item1)));
                }
                case "point": pointer = new Vector2(F(a[2]), F(a[3])); pointerUntil = Time.realtimeSinceStartup + 30f; return "ok";
                default: return "spawn, say, click x y, look x y, come, spots, press on|off, point x y";
            }
        }
    }
}
