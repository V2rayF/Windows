namespace ServiceLib.Services;

/// <summary>
/// Builds the ordered, decorated server rows shown in the main list: the profiles of a
/// subscription plus their latest test results, traffic statistics and saved sort order.
/// Other windows that must list servers exactly like the main list use the same code.
/// </summary>
public static class ProfileModelSource
{
    public static async Task<List<ProfileItemModel>> LoadAsync(Config config, string subId, string filter)
    {
        var models = await AppManager.Instance.ProfileModels(subId, filter) ?? [];
        return await DecorateAsync(config, models);
    }

    public static async Task<List<ProfileItemModel>> DecorateAsync(Config config, List<ProfileItemModel> models)
    {
        var lstServerStat = (config.GuiItem.EnableStatistics ? StatisticsManager.Instance.ServerStat : null) ?? [];
        var lstProfileExs = await ProfileExManager.Instance.GetProfileExs();
        return (from t in models
                join t2 in lstServerStat on t.IndexId equals t2.IndexId into t2b
                from t22 in t2b.DefaultIfEmpty()
                join t3 in lstProfileExs on t.IndexId equals t3.IndexId into t3b
                from t33 in t3b.DefaultIfEmpty()
                select new ProfileItemModel
                {
                    IndexId = t.IndexId,
                    ConfigType = t.ConfigType,
                    Remarks = t.Remarks,
                    Address = t.Address,
                    Port = t.Port,
                    //Security = t.Security,
                    Network = t.Network,
                    StreamSecurity = t.StreamSecurity,
                    Subid = t.Subid,
                    SubRemarks = t.SubRemarks,
                    IsActive = t.IndexId == config.IndexId,
                    Sort = t33?.Sort ?? 0,
                    Delay = t33?.Delay ?? 0,
                    Speed = t33?.Speed ?? 0,
                    DelayVal = t33?.Delay != 0 ? $"{t33?.Delay}" : string.Empty,
                    SpeedVal = t33?.Speed > 0 ? $"{t33?.Speed}" : t33?.Message ?? string.Empty,
                    IpInfo = t33?.IpInfo ?? string.Empty,
                    TodayDown = t22 == null ? "" : Utils.HumanFy(t22.TodayDown),
                    TodayUp = t22 == null ? "" : Utils.HumanFy(t22.TodayUp),
                    TotalDown = t22 == null ? "" : Utils.HumanFy(t22.TotalDown),
                    TotalUp = t22 == null ? "" : Utils.HumanFy(t22.TotalUp)
                }).OrderBy(t => t.Sort).ToList();
    }
}
