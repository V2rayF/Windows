namespace ServiceLib.Services.CoreConfig;

public partial class CoreConfigSingboxService
{
    /// <summary>
    /// Generates the complete resolved candidate chain without adding a competing
    /// urltest/selector policy. The caller gives every candidate a distinct namespace.
    /// </summary>
    public JsonObject GenerateSwitchGroupOutbounds(string baseTagName)
    {
        if (context.FullConfigTemplate is { Enabled: true })
        {
            throw new NotSupportedException("Switch groups do not support full configuration templates.");
        }
        _coreConfig = JsonUtils.Deserialize<SingboxConfig>(EmbedUtils.GetEmbedText(Global.SingboxSampleClient))
            ?? throw new InvalidOperationException("Cannot initialize the switch-group configuration.");
        _coreConfig.outbounds.Clear();
        _coreConfig.endpoints = [];
        FillRangeProxy(BuildAllProxyOutbounds(baseTagName, false), _coreConfig, true);
        ApplyOutboundBindInterface();
        ApplyOutboundSendThrough();
        return JsonNode.Parse(ApplyCustomOutboundReplace())!.AsObject();
    }
}
