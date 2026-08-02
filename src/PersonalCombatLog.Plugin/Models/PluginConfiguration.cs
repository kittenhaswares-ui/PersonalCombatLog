using Dalamud.Configuration;
using Dalamud.Plugin;
using PersonalCombatLog.Core;

namespace PersonalCombatLog.Plugin.Models;

[Serializable]
internal sealed class PluginConfiguration : IPluginConfiguration
{
    public const int CurrentVersion = 1;

    [NonSerialized]
    private IDalamudPluginInterface? pluginInterface;

    public int Version { get; set; } = CurrentVersion;
    public int TickWindowMilliseconds { get; set; } = 750;
    public bool ShowDamageDone { get; set; } = true;
    public bool ShowDamageReceived { get; set; } = true;
    public bool ShowHealingDone { get; set; } = true;
    public bool ShowHealingReceived { get; set; } = true;
    public bool IncludeOwnedEntities { get; set; } = true;
    public bool ShowStatusDescriptions { get; set; } = true;

    public void Initialize(IDalamudPluginInterface value)
    {
        pluginInterface = value;
        Normalize();
    }

    public void Normalize()
    {
        TickWindowMilliseconds = Math.Clamp(
            TickWindowMilliseconds,
            PersonalEventStore.MinimumTickWindowMilliseconds,
            PersonalEventStore.MaximumTickWindowMilliseconds);
        if (Version <= 0) Version = CurrentVersion;
    }

    public void Save()
    {
        Normalize();
        pluginInterface?.SavePluginConfig(this);
    }
}
