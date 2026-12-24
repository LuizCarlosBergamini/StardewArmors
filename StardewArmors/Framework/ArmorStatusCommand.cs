using System.Globalization;
using StardewArmors.Integrations;
using StardewModdingAPI;
using StardewValley;

namespace StardewArmors.Framework
{
    /// <summary>The <c>stardewarmors_status</c> console command: shows the Armor slot item, its parsed stats and the active buff, and whether they match.</summary>
    /// <remarks>Available to everyone: testers, and players or pack authors adding their own armor, can check values without Lookup Anything or More Stats.</remarks>
    internal sealed class ArmorStatusCommand
    {
        /// <summary>The console command name.</summary>
        public const string Name = "stardewarmors_status";

        private readonly ISpaceCoreApi spaceCore;
        private readonly string slotId;
        private readonly string buffId;
        private readonly IMonitor monitor;
        private readonly ITranslationHelper translation;

        public ArmorStatusCommand(ISpaceCoreApi spaceCore, string slotId, string buffId, IMonitor monitor, ITranslationHelper translation)
        {
            this.spaceCore = spaceCore;
            this.slotId = slotId;
            this.buffId = buffId;
            this.monitor = monitor;
            this.translation = translation;
        }

        public void Execute(string command, string[] args)
        {
            if (!Context.IsWorldReady)
            {
                this.Print("command.status.not-ready");
                return;
            }

            // Slot contents.
            Item? item = this.spaceCore.GetItemInEquipmentSlot(Game1.player, this.slotId);
            ArmorStats? stats = null;
            if (item is null)
                this.Print("command.status.slot-empty", new { slot = this.slotId });
            else
            {
                this.Print("command.status.slot-item", new { slot = this.slotId, name = item.DisplayName, id = item.QualifiedItemId });
                if (ArmorStats.IsArmor(item))
                    stats = ArmorStats.Read(item, this.monitor, this.translation);
                else
                    this.Print("command.status.not-armor", new { tag = ArmorStats.ContextTag });
            }

            // Applied buff.
            Buff? buff = Game1.player.buffs.AppliedBuffs.TryGetValue(this.buffId, out Buff? applied) ? applied : null;
            this.Print(buff is null ? "command.status.buff-missing" : "command.status.buff-active", new { buff = this.buffId });

            // Per-stat comparison.
            List<StatComparison> rows = ArmorStats.Compare(stats, buff?.effects).ToList();
            if (rows.Count == 0)
                this.Print("command.status.no-stats");

            foreach (StatComparison row in rows)
            {
                this.Print("command.status.stat-line", new
                {
                    stat = row.Key,
                    armor = Format(row.ArmorValue),
                    buff = Format(row.BuffValue),
                    result = this.translation.Get(row.Matches ? "command.status.ok" : "command.status.mismatch")
                });
            }

            this.Print(rows.All(row => row.Matches) ? "command.status.summary-ok" : "command.status.summary-mismatch");
        }

        private void Print(string key, object? tokens = null)
        {
            this.monitor.Log(this.translation.Get(key, tokens), LogLevel.Info);
        }

        private static string Format(float value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
