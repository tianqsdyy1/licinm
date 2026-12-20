namespace licinm.Models;

public sealed record DeviceItem(string Id, string Name);

public enum LinkState
{
    Released,
    Connecting,
    WaitingForSound,
    Playing,
    Repairing,
    Reconnecting,
    NeedsAttention,
    Cooldown
}

public sealed record LinkStatus(
    LinkState State,
    string Headline,
    string Detail,
    float Peak,
    bool Engaged,
    bool TransportOpen,
    bool LoopbackMuted,
    string? OutputName,
    DateTimeOffset UpdatedAt);
