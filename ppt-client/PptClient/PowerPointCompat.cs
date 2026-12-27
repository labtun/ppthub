using Microsoft.Win32;

namespace PptClient;

/// <summary>关闭 PowerPoint 的“上次启动失败，是否以安全模式启动”提示，保证无人值守时能直接进入放映。</summary>
public static class PowerPointCompat
{
    public static void DisableSafeModePrompt()
    {
        try
        {
            using var office = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office");
            if (office == null) return;
            foreach (var version in office.GetSubKeyNames())
            {
                if (!Version.TryParse(version, out _)) continue;
                using var ppt = office.OpenSubKey(version + @"\PowerPoint", true);
                if (ppt == null) continue;
                // 社区/实际环境中该开关在两处均被使用，统一写入以覆盖不同 Office 版本。
                SetDisableSafeMode(ppt, "Resiliency");
                SetDisableSafeMode(ppt, "Options");
            }
        }
        catch (Exception ex)
        {
            Logger.Error("设置 PowerPoint 安全模式选项失败", ex);
        }
    }

    private static void SetDisableSafeMode(RegistryKey pptKey, string subKeyName)
    {
        using var key = pptKey.CreateSubKey(subKeyName);
        key?.SetValue("DisableSafeMode", 1, RegistryValueKind.DWord);
    }
}
