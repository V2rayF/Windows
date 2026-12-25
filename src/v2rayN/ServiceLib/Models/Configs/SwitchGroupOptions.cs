namespace ServiceLib.Models.Configs;

public sealed record SwitchGroupOptions
{
    public int HealthIntervalSeconds { get; init; } = 30;
    public bool CompareDownloadSpeed { get; init; } = true;
    public int SpeedIntervalMinutes { get; init; } = 5;
    public int MinimumGainPercent { get; init; } = 50;
    public int MinimumStayMinutes { get; init; } = 3;

    public SwitchGroupOptions Normalized() => this with
    {
        HealthIntervalSeconds = Math.Clamp(HealthIntervalSeconds, 5, 600),
        SpeedIntervalMinutes = Math.Clamp(SpeedIntervalMinutes, 1, 120),
        MinimumGainPercent = Math.Clamp(MinimumGainPercent, 10, 500),
        MinimumStayMinutes = Math.Clamp(MinimumStayMinutes, 1, 60)
    };
}
