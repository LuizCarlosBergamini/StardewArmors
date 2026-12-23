using System.Globalization;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.GameData.Machines;
using SObject = StardewValley.Object;

namespace StardewArmors.Framework
{
    /// <summary>Drops the consumed armor and materials on the ground if an armor anvil is picked up before its upgrade finishes.</summary>
    /// <remarks>
    /// The game consumes a machine's inputs when it starts, and loses them if the machine is removed while working.
    /// When an upgrade starts, this writes what was consumed into the anvil's <c>modData</c> (saved and synced in
    /// multiplayer). The note is cleared once the output is ready, so a finished upgrade is never refunded. If a noted
    /// anvil is removed, the main player drops the items where it stood. No Harmony.
    /// </remarks>
    internal sealed class AnvilRefundTracker
    {
        /// <summary>How many ticks to wait for the game to start the upgrade after an accepted click.</summary>
        private const int PendingTicks = 30;

        private readonly string refundKey;
        private readonly IMonitor monitor;

        /// <summary>An accepted click whose upgrade hasn't been seen starting yet, for each split-screen player.</summary>
        private readonly PerScreen<PendingUpgrade?> pending = new();

        /// <param name="refundKey">The <c>modData</c> key, which includes the mod's unique ID.</param>
        public AnvilRefundTracker(string refundKey, IMonitor monitor)
        {
            this.refundKey = refundKey;
            this.monitor = monitor;
        }

        /// <summary>Remember what the game is about to consume, once the anvil accepted the held item.</summary>
        public void OnInputAccepted(SObject anvil, Item input, int inputCount, IEnumerable<MachineItemAdditionalConsumedItems>? materials)
        {
            List<string> parts = new() { FormatPart(input.QualifiedItemId, inputCount) };
            if (materials is not null)
                parts.AddRange(materials.Select(m => FormatPart(ItemRegistry.QualifyItemId(m.ItemId) ?? m.ItemId, m.RequiredCount)));

            this.pending.Value = new PendingUpgrade(anvil, string.Join("|", parts), PendingTicks);
        }

        /// <summary>Write the refund note once the game has actually started the upgrade.</summary>
        public void OnUpdateTicked()
        {
            if (this.pending.Value is not { } upgrade)
                return;

            if (upgrade.Anvil.heldObject.Value is not null && !upgrade.Anvil.readyForHarvest.Value)
            {
                upgrade.Anvil.modData[this.refundKey] = upgrade.Refund;
                this.pending.Value = null;
            }
            else if (upgrade.TicksLeft <= 1)
                this.pending.Value = null; // the game didn't start it (e.g. out of reach), so there's nothing to refund
            else
                this.pending.Value = upgrade with { TicksLeft = upgrade.TicksLeft - 1 };
        }

        /// <summary>Forget refunds for upgrades that finished, so the output and a refund can't both be had.</summary>
        public void OnTimeChanged()
        {
            this.ClearFinished();
        }

        public void OnDayStarted()
        {
            this.ClearFinished();
        }

        public void OnObjectListChanged(ObjectListChangedEventArgs e)
        {
            // Only the main player drops items, so they aren't duplicated on every client.
            if (!Context.IsMainPlayer)
                return;

            // An anvil placed again starts clean, even if its item still carries an old note.
            foreach ((_, SObject added) in e.Added)
            {
                if (added.heldObject.Value is null)
                    added.modData.Remove(this.refundKey);
            }

            foreach ((Vector2 tile, SObject removed) in e.Removed)
            {
                if (!removed.modData.TryGetValue(this.refundKey, out string? refund))
                    continue;
                removed.modData.Remove(this.refundKey);

                if (removed.readyForHarvest.Value)
                    continue;

                Vector2 origin = tile * Game1.tileSize + new Vector2(Game1.tileSize / 2f);
                foreach (Item item in ParseRefund(refund))
                    Game1.createItemDebris(item, origin, -1, e.Location);

                this.monitor.Log($"Armor anvil at {e.Location.NameOrUniqueName} {tile} was removed mid-upgrade; dropped {refund}.", LogLevel.Trace);
            }
        }

        private void ClearFinished()
        {
            if (!Context.IsMainPlayer)
                return;

            Utility.ForEachLocation(location =>
            {
                foreach (SObject obj in location.objects.Values)
                {
                    if (obj.modData.ContainsKey(this.refundKey) && (obj.heldObject.Value is null || obj.readyForHarvest.Value))
                        obj.modData.Remove(this.refundKey);
                }
                return true;
            });
        }

        private static string FormatPart(string qualifiedItemId, int count)
        {
            return $"{qualifiedItemId}:{count.ToString(CultureInfo.InvariantCulture)}";
        }

        private static IEnumerable<Item> ParseRefund(string refund)
        {
            foreach (string part in refund.Split('|', StringSplitOptions.RemoveEmptyEntries))
            {
                int split = part.LastIndexOf(':');
                if (split <= 0 || !int.TryParse(part[(split + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count <= 0)
                    continue;

                yield return ItemRegistry.Create(part[..split], count);
            }
        }

        /// <param name="Anvil">The anvil that accepted the item.</param>
        /// <param name="Refund">The items to drop if it's removed mid-upgrade, as <c>id:count|id:count</c>.</param>
        /// <param name="TicksLeft">How many more ticks to wait for the upgrade to start.</param>
        private sealed record PendingUpgrade(SObject Anvil, string Refund, int TicksLeft);
    }
}
