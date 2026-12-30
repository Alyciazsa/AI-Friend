using System;
using MelonLoader;
using UnityEngine.InputSystem;

namespace ITDFriend
{
    /// All numbers and keys of the mod. They are in UserData\MelonPreferences.cfg and in the settings window.
    static class Set
    {
        internal static MelonPreferences_Entry<float> FollowerTimes, YouTimes, Loss, HelpLeast, HelpMost, HelpSeconds, HealSeconds, Crowd, Rounds, FoodMost, HealEvery, HealPerFood, HungerKept, Bricks;
        internal static MelonPreferences_Entry<string> TradeKey, HelpKey, HealKey, LootKinds; internal static MelonPreferences_Entry<bool> AutoLoot, AutoTools, BringTools, CloseDoors, Bubbles;

        internal static System.Collections.Generic.IEnumerable<MelonPreferences_Entry> All => new MelonPreferences_Entry[] { FollowerTimes, YouTimes, Loss, HelpLeast, HelpMost, HelpSeconds, HealSeconds, Crowd, Rounds, Bricks, FoodMost, HealEvery, HealPerFood, HungerKept, TradeKey, HelpKey, HealKey, LootKinds, AutoLoot, AutoTools, BringTools, CloseDoors, Bubbles };

        internal static void Load()
        {
            var c = MelonPreferences.CreateCategory("AI_Friend", "AI Friend");
            FollowerTimes = c.CreateEntry("FollowerTemporaryHealth", 3f, "Follower: temporary health", "How many times the full health a follower has as temporary health after going down.", validator: new ITDShared.Steps(1f, 6f, .5f));
            YouTimes = c.CreateEntry("YourTemporaryHealth", 2f, "You: temporary health", "How many times your full health you have as temporary health after going down.", validator: new ITDShared.Steps(1f, 6f, .5f));
            Loss = c.CreateEntry("TemporaryHealthLoss", 1f, "Temporary health lost per second", validator: new ITDShared.Steps(.5f, 5f, .5f));
            HelpLeast = c.CreateEntry("HealthAfterHelpLeast", 30f, "Health after help: least", "Percent of the full health.", validator: new ITDShared.Steps(10f, 100f, 5f));
            HelpMost = c.CreateEntry("HealthAfterHelpMost", 60f, "Health after help: most", "Percent of the full health.", validator: new ITDShared.Steps(10f, 100f, 5f));
            HelpSeconds = c.CreateEntry("HelpSeconds", 3f, "Seconds to help somebody up", validator: new ITDShared.Steps(1f, 10f, 1f));
            HealSeconds = c.CreateEntry("HealSeconds", 5f, "Seconds to heal somebody with a kit", validator: new ITDShared.Steps(1f, 10f, 1f));
            Crowd = c.CreateEntry("ZombiesBeforeShooting", 4f, "Zombies before shooting", "The follower takes the gun when at least this many zombies are after one of you.", validator: new ITDShared.Steps(1f, 10f, 1f));
            Rounds = c.CreateEntry("RoundsTaken", 10f, "Rounds taken along", "The least a follower with a gun takes from the storage.", validator: new ITDShared.Steps(5f, 50f, 5f));
            Bricks = c.CreateEntry("BricksTaken", 2f, "Bricks taken along", "How many bricks a follower takes from the storage. 0 = only those found on the trip.", validator: new ITDShared.Steps(0f, 10f, 1f));
            FoodMost = c.CreateEntry("FoodHealsMost", 40f, "Health from the most filling food", "On a trip food heals too, 1 health per second. Other food gives less, by how filling it is. 0 = food does not heal.", validator: new ITDShared.Steps(0f, 100f, 5f));
            HealEvery = c.CreateEntry("SecondsPerHealth", 3f, "Seconds for 1 health", "On a trip you and the follower slowly heal. 0 = no slow healing.", validator: new ITDShared.Steps(0f, 15f, 1f));
            HealPerFood = c.CreateEntry("HealthPerHunger", 30f, "Health for 1 hunger", "How much slow healing one point of the hunger bar (it has 10) pays for.", validator: new ITDShared.Steps(5f, 50f, 5f));
            HungerKept = c.CreateEntry("HungerKept", 4f, "Slow healing stops at this hunger", "Whoever comes home with an empty hunger bar is dead before they can eat. At 3 and less they starve.", validator: new ITDShared.Steps(1f, 9f, 1f));
            LootKinds = c.CreateEntry("Loot", "All", "What the follower takes", "All, or some kinds with a comma between them: " + string.Join(", ", ITDFriend.LootKinds.Names));
            AutoLoot = c.CreateEntry("AutoLoot", false, "Search boxes by itself", "When the follower comes past a box that nobody has looked into and no threat is near.");
            AutoTools = c.CreateEntry("AutoTools", false, "Use lockpicks and bolt cutters by itself", "On locked boxes it comes past. On a click it always uses them.");
            BringTools = c.CreateEntry("BringTools", true, "Bring a lockpick and a bolt cutter", "One of each from the storage, if there is one. What is not used up comes back.");
            CloseDoors = c.CreateEntry("CloseDoors", true, "Close doors behind you", "When you have opened a door and are both through, the follower closes it.");
            Bubbles = c.CreateEntry("SpeechBubbles", true, "Speech bubbles", "The follower says what they are doing.");
            TradeKey = c.CreateEntry("KeyTrade", "T", "Key: trade, and ask somebody to follow you"); HelpKey = c.CreateEntry("KeyHelp", "E", "Key: help up"); HealKey = c.CreateEntry("KeyHeal", "H", "Key: heal");
        }

        internal static Key KeyOf(MelonPreferences_Entry<string> e) => ITDShared.Tools.KeyOf(e);
        internal static bool Held(MelonPreferences_Entry<string> e)
        {
            return !ITDShared.Tools.Typing && Keyboard.current is { } b && b[KeyOf(e)].isPressed;
        }
    }
}
