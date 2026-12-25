namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigV2rayService
{
    /// <summary>Exports the exact resolved Xray candidate chain under its own tag namespace.</summary>
    public JsonObject GenerateSwitchGroupOutbounds(string baseTagName)
    {
        if (context.FullConfigTemplate is { Enabled: true })
            throw new NotSupportedException("Switch groups do not support full configuration templates.");
        _coreConfig = JsonUtils.Deserialize<V2rayConfig>(EmbedUtils.GetEmbedText(Global.V2raySampleClient))
            ?? throw new InvalidOperationException("Cannot initialize the Xray switch-group configuration.");
        _coreConfig.outbounds.Clear();
        _coreConfig.outbounds.AddRange(BuildAllProxyOutbounds(baseTagName));
        // DNS generation also applies the user's proxy target/dial address strategies.
        GenDns();
        if (_config.CoreBasicItem.EnableFragment) ApplyOutboundFragment();
        if (_config.CoreBasicItem.EnableFinalFragment) ApplyFinalFragment(baseTagName);
        ApplyOutboundBindInterface();
        ApplyOutboundSendThrough();
        return JsonNode.Parse(ApplyCustomOutboundReplace())!.AsObject();
    }
}
