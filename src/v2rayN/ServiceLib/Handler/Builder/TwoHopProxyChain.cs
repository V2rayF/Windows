namespace ServiceLib.Handler.Builder;

public enum TwoHopProxyChainError
{
    None,
    MissingMember,
    UnsupportedMember,
    SameMember,
    UdpThroughHttp,
    NoCompatibleCore,
}

public record TwoHopProxyChainValidation(
    TwoHopProxyChainError Error,
    ECoreType? CoreType,
    IReadOnlyList<string> Details,
    IReadOnlyList<string> Warnings)
{
    public bool Success => Error == TwoHopProxyChainError.None;
}

/// <summary>Builds an ordinary two-server chain in device → entry → exit order.</summary>
public static class TwoHopProxyChain
{
    public static bool IsOrdinaryMember(ProfileItem? item)
    {
        return item != null
            && Enum.IsDefined(item.ConfigType)
            && item.ConfigType is not (EConfigType.Custom or EConfigType.Outbound)
            && !item.ConfigType.IsGroupType();
    }

    public static TwoHopProxyChainValidation Validate(ProfileItem? entry, ProfileItem? exit)
    {
        if (entry == null || exit == null || entry.IndexId.IsNullOrEmpty() || exit.IndexId.IsNullOrEmpty())
        {
            return Failure(TwoHopProxyChainError.MissingMember);
        }
        if (!IsOrdinaryMember(entry) || !IsOrdinaryMember(exit))
        {
            return Failure(TwoHopProxyChainError.UnsupportedMember);
        }
        if (entry.IndexId == exit.IndexId)
        {
            return Failure(TwoHopProxyChainError.SameMember);
        }
        if (entry.ConfigType == EConfigType.HTTP && RequiresUdpDial(exit))
        {
            return Failure(TwoHopProxyChainError.UdpThroughHttp);
        }

        var details = new List<string>();
        foreach (var coreType in new[] { ECoreType.Xray, ECoreType.sing_box })
        {
            var entryValidation = NodeValidator.Validate(entry, coreType);
            var exitValidation = NodeValidator.Validate(exit, coreType);
            if (entryValidation.Success && exitValidation.Success)
            {
                return new(TwoHopProxyChainError.None, coreType, [],
                    entryValidation.Warnings.Concat(exitValidation.Warnings).Distinct().ToList());
            }
            details.AddRange(entryValidation.Errors.Select(error => $"{coreType} · {entry.Remarks}: {error}"));
            details.AddRange(exitValidation.Errors.Select(error => $"{coreType} · {exit.Remarks}: {error}"));
        }

        return new(TwoHopProxyChainError.NoCompatibleCore, null, details, []);
    }

    public static ProfileItem Create(ProfileItem entry, ProfileItem exit, string name)
    {
        var validation = Validate(entry, exit);
        if (!validation.Success)
        {
            throw new ArgumentException($"Invalid two-hop proxy chain: {validation.Error}.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var chain = new ProfileItem
        {
            ConfigType = EConfigType.ProxyChain,
            CoreType = validation.CoreType,
            Remarks = name.Trim(),
            // An independent manual profile avoids inheriting a subscription's extra proxy hops.
            Subid = string.Empty,
            IsSub = false,
        };
        chain.SetProtocolExtra(new ProtocolExtraItem
        {
            GroupType = nameof(EConfigType.ProxyChain),
            ChildItems = Utils.List2String([entry.IndexId, exit.IndexId]),
        });
        return chain;
    }

    internal static bool RequiresUdpDial(ProfileItem exit)
    {
        return exit.ConfigType is EConfigType.Hysteria2 or EConfigType.TUIC or EConfigType.WireGuard or EConfigType.MASQUE
            // Inspect the stored transport before GetNetwork normalizes legacy values such as quic.
            || exit.Network is nameof(ETransport.kcp) or nameof(ETransport.quic)
            || (exit.ConfigType == EConfigType.Naive && exit.GetProtocolExtra().NaiveQuic == true);
    }

    private static TwoHopProxyChainValidation Failure(TwoHopProxyChainError error) => new(error, null, [], []);
}
