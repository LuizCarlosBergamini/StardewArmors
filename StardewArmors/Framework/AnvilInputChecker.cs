using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Machines;
using SObject = StardewValley.Object;

namespace StardewArmors.Framework
{
    /// <summary>Checks what the player puts into an armor anvil before the game does, and says exactly what's wrong.</summary>
    /// <remarks>
    /// The game checks a machine's <see cref="MachineData.AdditionalConsumedItems"/> before its input, and only shows the
    /// first failing message. So a wrong item, or several missing materials, all read as the first material's message.
    /// This reads the anvil's own <c>Data/Machines</c> entry (no numbers in C#), blocks the click and shows one precise
    /// message when something is wrong, and otherwise lets the game place the item as usual. No Harmony.
    /// </remarks>
    internal sealed class AnvilInputChecker
    {
        /// <summary>The context tag which marks a big craftable as an armor anvil (part of the JSON contract).</summary>
        public const string ContextTag = "stardewarmors_anvil";

        private readonly IInputHelper input;
        private readonly ITranslationHelper translation;
        private readonly AnvilRefundTracker refunds;

        public AnvilInputChecker(IInputHelper input, ITranslationHelper translation, AnvilRefundTracker refunds)
        {
            this.input = input;
            this.translation = translation;
            this.refunds = refunds;
        }

        public void OnButtonPressed(ButtonPressedEventArgs e)
        {
            if (!Context.IsPlayerFree || !e.Button.IsActionButton())
                return;

            SObject? held = Game1.player.ActiveObject;
            if (held is null)
                return;

            // Only an idle anvil: if it's working or has output ready, the game handles the click.
            SObject? anvil = GetAnvilAt(e.Cursor.GrabTile);
            if (anvil is null || anvil.heldObject.Value is not null)
                return;

            MachineData? machine = anvil.GetMachineData();
            if (machine is null)
                return;

            string? problem = this.GetProblem(held, machine, out MachineOutputTriggerRule? matched);
            if (problem is null)
            {
                // Everything is in place, so let the game do the upgrade, and remember what it's about to consume.
                if (matched is not null)
                    this.refunds.OnInputAccepted(anvil, held, matched.RequiredCount, machine.AdditionalConsumedItems);
                return;
            }

            this.input.Suppress(e.Button);
            Game1.showRedMessage(problem);
        }

        /// <summary>Get the idle-or-busy anvil the player is interacting with, if any.</summary>
        private static SObject? GetAnvilAt(Vector2 tile)
        {
            GameLocation? location = Game1.currentLocation;
            if (location is null)
                return null;

            // A big craftable is two tiles tall, but it lives on the bottom tile; clicking the top half targets the tile above it.
            foreach (Vector2 candidate in new[] { tile, tile + new Vector2(0, 1) })
            {
                if (location.objects.TryGetValue(candidate, out SObject? obj)
                    && obj.bigCraftable.Value
                    && obj.HasContextTag(ContextTag)
                    && Utility.tileWithinRadiusOfPlayer((int)candidate.X, (int)candidate.Y, 1, Game1.player))
                    return obj;
            }

            return null;
        }

        /// <summary>Get the message to show for the held item, or <c>null</c> if the anvil can accept it.</summary>
        /// <param name="matched">The input trigger the held item satisfies, if any.</param>
        private string? GetProblem(Item held, MachineData machine, out MachineOutputTriggerRule? matched)
        {
            matched = null;

            List<MachineOutputTriggerRule> triggers = machine.OutputRules?
                .Where(rule => rule.Triggers is not null)
                .SelectMany(rule => rule.Triggers)
                .Where(trigger => trigger.Trigger.HasFlag(MachineOutputTrigger.ItemPlacedInMachine))
                .ToList() ?? new();

            List<string> inputNames = triggers
                .Select(trigger => trigger.RequiredItemId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => ItemRegistry.GetDataOrErrorItem(id).DisplayName)
                .Distinct()
                .ToList();

            // Without listed inputs there's nothing useful to say; leave it to the game's own messages.
            if (inputNames.Count == 0)
                return null;

            List<MachineItemAdditionalConsumedItems> materials = machine.AdditionalConsumedItems ?? new();

            matched = triggers.FirstOrDefault(trigger => Matches(trigger, held));
            if (matched is null)
            {
                return this.translation.Get("anvil.invalid-item", new
                {
                    item = held.DisplayName,
                    inputs = string.Join(this.translation.Get("anvil.list-or"), inputNames),
                    materials = this.FormatAmounts(materials.Select(m => (m.ItemId, m.RequiredCount)))
                });
            }

            List<(string ItemId, int Count)> missing = materials
                .Select(m => (m.ItemId, Count: m.RequiredCount - CountInInventory(m.ItemId)))
                .Where(m => m.Count > 0)
                .ToList();

            return missing.Count > 0
                ? this.translation.Get("anvil.missing-items", new { materials = this.FormatAmounts(missing) }).ToString()
                : null;
        }

        /// <summary>Get whether an item satisfies one of the anvil's input triggers (item ID, context tags and count).</summary>
        private static bool Matches(MachineOutputTriggerRule trigger, Item item)
        {
            if (trigger.RequiredItemId is not null && item.QualifiedItemId != ItemRegistry.QualifyItemId(trigger.RequiredItemId))
                return false;

            if (trigger.RequiredTags?.Any(tag => tag.StartsWith('!') ? item.HasContextTag(tag[1..]) : !item.HasContextTag(tag)) == true)
                return false;

            return item.Stack >= trigger.RequiredCount;
        }

        /// <summary>Count an item across the player's whole inventory.</summary>
        private static int CountInInventory(string itemId)
        {
            string? qualifiedId = ItemRegistry.QualifyItemId(itemId);
            return Game1.player.Items
                .Where(item => item is not null && item.QualifiedItemId == qualifiedId)
                .Sum(item => item.Stack);
        }

        /// <summary>Format amounts like "3× Galaxy Soul, 60× Cinder Shard".</summary>
        private string FormatAmounts(IEnumerable<(string ItemId, int Count)> amounts)
        {
            return string.Join(", ", amounts.Select(amount => this.translation.Get("anvil.item-amount", new
            {
                count = amount.Count,
                item = ItemRegistry.GetDataOrErrorItem(amount.ItemId).DisplayName
            }).ToString()));
        }
    }
}
