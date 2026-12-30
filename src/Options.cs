using System;
using System.Collections.Generic;
using System.Linq;
using ITDShared;

namespace ITDFriend
{
    /// The Companion tab of the settings popup.
    static class Options
    {
        static bool added;
        internal static void Update() { if (!added) { added = true; OtherPage.Watch(Set.FollowerTimes.Category, () => { Friend.TellNumbers(); }); Panel.Add("Companion", 1, Rows); } OtherPage.Update(); Panel.Update(); }

        static List<object[]> Rows()
        {
            void Changed() { if (Set.HelpMost.Value < Set.HelpLeast.Value) Set.HelpMost.Value = Set.HelpLeast.Value; Friend.TellNumbers(); }
            string Percent(float v) => $"{v:0}%"; string Number(float v) => $"{v:0}"; string OrOff(float v) => v == 0f ? "Off" : $"{v:0}"; string Times(float v) => $"{v:0.#}x";
            return new()
            {
                Panel.Head("On the way"),
                Panel.Tick(Set.CloseDoors, "Close doors behind you", "When you are both through a door that one of you opened. Not in a fight, and doors that were open before stay open."),
                Panel.Tick(Set.Bubbles, "Speech bubbles", "They say what they are doing. Zombies don't hear it. In co-op each player can turn it off for themselves."),
                Panel.Head("Searching"),
                Panel.Tick(Set.AutoLoot, "Search boxes by themselves", "When they come past a box that nobody has looked into, and no threat is near. Also while you sneak."),
                Panel.Tick(Set.AutoTools, "Also use up lockpicks and bolt cutters", "For locked boxes they search by themselves. When you click a locked box they always use a tool from their bag."),
                Panel.Tick(Set.BringTools, "Bring a lockpick and a bolt cutter", "One of each on every trip, if your storage has them. They open locked things with them. What they don't use comes back home."),
                Panel.Ticks("What they take", "Only what is ticked goes into their bag, the rest stays in the box. Mission items are always left for you.", LootKinds.Names.Prepend("All").ToArray(), k => k == "All" ? "All" : Friend.KindName(k), k => k == "All" ? LootKinds.All : LootKinds.Has(k), LootKinds.Flip),
                Panel.Head("Fighting"),
                Panel.Num(Set.Crowd, "Zombies before the gun is used", "They take the gun when at least this many zombies are after one of you.", 1f, 10f, 1f, Number, Changed),
                Panel.Num(Set.Rounds, "Rounds taken along", "The least a companion with a gun takes from the storage.", 5f, 50f, 5f, Number, Changed),
                Panel.Num(Set.Bricks, "Bricks taken along", "How many they take from the storage for every trip. A brick knocks a zombie down and makes little noise, then they run in and finish it. At 0 they only throw bricks they find on the way.", 0f, 10f, 1f, Number, Changed),
                Panel.Head("When somebody goes down"),
                Panel.Num(Set.FollowerTimes, "Companion: temporary health", "How many times the full health they have while they lie on the ground.", 1f, 6f, .5f, Times, Changed),
                Panel.Num(Set.YouTimes, "You: temporary health", "How many times your full health you have while you lie on the ground.", 1f, 6f, .5f, Times, Changed),
                Panel.Num(Set.Loss, "Lost per second", "How fast the temporary health runs out.", .5f, 5f, .5f, v => $"{v:0.#}", Changed),
                Panel.Num(Set.HelpSeconds, "Seconds to help up", "How long it takes to help somebody up.", 1f, 10f, 1f, Number, Changed),
                Panel.Num(Set.HelpLeast, "Health after help, least", "Who gets up again has at least this much of the full health.", 10f, 100f, 5f, Percent, Changed),
                Panel.Num(Set.HelpMost, "Health after help, most", "Who gets up again has at most this much of the full health.", 10f, 100f, 5f, Percent, Changed),
                Panel.Head("Healing on a trip"),
                Panel.Num(Set.HealSeconds, "Seconds to use an item", "How long the key has to be held to use medicine or food.", 1f, 10f, 1f, Number, Changed),
                Panel.Num(Set.FoodMost, "Health from the best food", "Food heals 1 health per second. Less filling food gives less.", 0f, 100f, 5f, OrOff, Changed),
                Panel.Num(Set.HealEvery, "Slow healing: seconds for 1 health", "On a trip you and your companion slowly heal.", 0f, 15f, 1f, OrOff, Changed),
                Panel.Num(Set.HealPerFood, "Slow healing: health for 1 hunger", "How much slow healing one point of the hunger bar pays for.", 5f, 50f, 5f, Number, Changed),
                Panel.Num(Set.HungerKept, "Slow healing stops at hunger", "Below this nobody heals by themselves, so you don't come home starving.", 1f, 9f, 1f, Number, Changed),
                Panel.Head("Keys"),
                Panel.Key(Set.TradeKey, "Ask to follow, trade", "Hold it next to somebody in the shelter to ask them along, on a trip to trade."), Panel.Key(Set.HelpKey, "Help up", "Hold it next to your companion when they are down."), Panel.Key(Set.HealKey, "Use medicine or food", "Hold it to use what is in the third box."),
                Panel.Reset(Set.All, Changed)
            };
        }
    }
}
