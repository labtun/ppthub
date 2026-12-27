using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace PptClient;

/// <summary>根据本机硬件信息计算设备码。</summary>
public static class DeviceCode
{
    private static string? _cached;

    public static string Current => _cached ??= Compute();

    public static Dictionary<string, string> Components()
    {
        return new Dictionary<string, string>
        {
            ["MachineGuid"] = ReadMachineGuid(),
            ["SystemUuid"] = ReadWmi("SELECT UUID FROM Win32_ComputerSystemProduct", "UUID"),
            ["BaseBoard"] = ReadWmi("SELECT SerialNumber FROM Win32_BaseBoard", "SerialNumber"),
            ["Disk"] = ReadWmi("SELECT SerialNumber FROM Win32_DiskDrive", "SerialNumber"),
            ["DiskPnp"] = ReadWmi("SELECT PNPDeviceID FROM Win32_DiskDrive", "PNPDeviceID"),
            ["Volume"] = ReadVolumeSerial("C:\\"),
        };
    }

    public static string Compute()
    {
        try
        {
            var parts = Components().Values
                .Select(Normalize)
                .Where(v => v.Length > 0)
                .ToList();
            if (parts.Count == 0) parts.Add("FALLBACK");

            var raw = string.Join("|", parts);
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
            var hex = Convert.ToHexString(hash)[..16];
            return $"{hex[..4]}-{hex[4..8]}-{hex[8..12]}-{hex[12..16]}";
        }
        catch (Exception ex)
        {
            Logger.Error("计算设备码失败", ex);
            return "0000-0000-0000-0000";
        }
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
        foreach (var c in value.ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
        }
        var s = sb.ToString();
        return s is "NONE" or "N/A" or "NA" or "DEFAULTSTRING" ? "" : s;
    }

    private static string ReadMachineGuid()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            return key?.GetValue("MachineGuid")?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static string ReadWmi(string query, string property)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(query);
            foreach (ManagementObject obj in searcher.Get())
            {
                var value = obj[property]?.ToString();
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }
        catch (Exception ex)
        {
            Logger.Error("读取 WMI 硬件信息失败: " + query, ex);
        }
        return "";
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformation(
        string rootPathName,
        StringBuilder? volumeNameBuffer,
        int volumeNameSize,
        out uint volumeSerialNumber,
        out uint maximumComponentLength,
        out uint fileSystemFlags,
        StringBuilder? fileSystemNameBuffer,
        int fileSystemNameSize);

    private static string ReadVolumeSerial(string root)
    {
        try
        {
            if (GetVolumeInformation(root, null, 0, out var serial, out _, out _, null, 0))
            {
                return serial.ToString("X8");
            }
        }
        catch
        {
            // ignore
        }
        return "";
    }
}
