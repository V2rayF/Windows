using System.Reflection;
using System.Runtime.InteropServices;

namespace v2rayN.Desktop.Common;

public static class AppBranding
{
    public static string Name { get; } = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? Global.AppName;

    public static string SettingsTitle => ResUI.TbSettingsN.Replace(Global.AppName, Name, StringComparison.OrdinalIgnoreCase);

#if V2RAYF_BETA
    public static string Version => $"{Name} {typeof(AppBranding).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}";
#else
    public static string Version => $"{Name} - V{Utils.GetVersionInfo()} - {RuntimeInformation.ProcessArchitecture}";
#endif

    public static string TrayToolTipFormat => $"{Name}{Environment.NewLine}{{0}}";
}
