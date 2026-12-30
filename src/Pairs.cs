using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppDRS.Game.Survivor;
using Il2CppInterop.Runtime;
using SerializableGuid = Il2CppDRS.SerializableGuid.SerializableGuid;

namespace ITDFriend
{
    /// Who invited whom. A follower only goes with the survivor who asked. The saved game has no place for that, so it stands in UserData\AIFriendPairs.txt: the number of the follower's job at the map table (new with every asking, and in the saved game) and the inviter.
    static unsafe partial class Friend
    {
        const int LinesKept = 200;
        static string PairFile => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "AIFriendPairs.txt");
        static List<string> pairLines;

        static List<string> PairLines()
        {
            if (pairLines != null) return pairLines;
            try { pairLines = File.Exists(PairFile) ? File.ReadAllLines(PairFile).Where(l => l.Split(' ').Length == 2).ToList() : new(); } catch (Exception e) { pairLines = new(); FriendMod.Complain("Reading the pairs: " + e); }
            return pairLines;
        }

        /// Once the follower has the job.
        static void WritePair(Survivor follower, Survivor inviter)
        {
            if (inviter == null || follower.m_model.m_operationId.IsEmpty()) return; var all = PairLines(); all.Add($"{G(follower.m_model.m_operationId):N} {G(inviter.m_guid):N}");
            if (all.Count > LinesKept) all.RemoveRange(0, all.Count - LinesKept);
            try { File.WriteAllLines(PairFile, all); } catch (Exception e) { FriendMod.Complain("Writing the pairs: " + e); }
        }

        /// Who asked this follower. null = not known (a trip that was planned with an older version).
        static Survivor InviterOf(Survivor follower)
        {
            string start = $"{G(follower.m_model.m_operationId):N} "; var line = PairLines().LastOrDefault(l => l.StartsWith(start)); if (line == null || !Guid.TryParse(line[start.Length..], out var g)) return null;
            foreach (var s in game.m_survivorManager.m_idToCharacter) if (G(s.Key) == g && s.Value.m_model.m_health.Value > 0f) return s.Value;
            return null;
        }

        static Survivor MySurvivor => Me?.m_model is { } m && game.m_survivorManager.GetSurvivorById(m.Guid) is { } s ? s : null;

        /// Everybody who scavenges with their follower. A follower whose inviter stays at home goes with somebody who has none.
        static List<(Survivor Boss, Survivor Follower)> Pairs()
        {
            var pairs = new List<(Survivor Boss, Survivor Follower)>(); var free = new List<Survivor>(); var trips = new List<Survivor>(); var ids = Senders;
            for (int i = 0; ids != null && i < ids.Count; i++) if (game.m_survivorManager.GetSurvivorById(ids[i]) is { } s) trips.Add(s);
            if (Coop && Host && MySurvivor is { } me && trips.FirstOrDefault(x => Same(x.m_guid, me.m_guid)) is { } mine) { trips.Remove(mine); trips.Insert(0, mine); }
            foreach (var f in Followers())
                if (InviterOf(f) is { } b && trips.FirstOrDefault(x => Same(x.m_guid, b.m_guid)) is { } boss) { pairs.Add((boss, f)); trips.Remove(boss); } else free.Add(f);
            foreach (var f in free) { if (trips.Count == 0) break; pairs.Add((trips[0], f)); trips.RemoveAt(0); }
            return pairs;
        }

        /// The one who comes with this survivor on the trip.
        static Survivor FollowerOf(Survivor boss) => boss == null ? null : Pairs().FirstOrDefault(p => Same(p.Boss.m_guid, boss.m_guid)).Follower;

    }
}
