// Additional attributes are used only by Host consent matching, never by native window association.
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DeepSeek.Cua.Windows;

internal sealed record ApplicationAuthorization(string Id, string Name, string IconPath, Dictionary<string, string[]> Attributes)
{
    private static readonly HashSet<string> RestrictedExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "powershell.exe", "powershell_ise.exe", "pwsh.exe", "cmd.exe", "conhost.exe", "WindowsTerminal.exe",
        "wt.exe", "wscript.exe", "cscript.exe", "mshta.exe", "regedit.exe", "taskmgr.exe", "CredentialUIBroker.exe",
        "1Password.exe", "KeePass.exe", "KeePassXC.exe", "Bitwarden.exe", "LastPass.exe",
        "Antigravity.exe",
    };

    internal static bool Internal(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        var file = value!.Substring(1 + Math.Max(value.LastIndexOf('/'), value.LastIndexOf('\\')));
        return file.Equals("cua-approval.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("cua-preview.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal void RequireDesktopTarget()
    {
        var paths = Attributes.TryGetValue("windows.executablePath", out var executables) ? executables : [];
        var ids = Attributes.TryGetValue("windows.aumid", out var appIds) ? appIds : [];
        if (paths.Any(Internal) || ids.Any(Internal) ||
            paths.Any(path => RestrictedExecutables.Contains(Path.GetFileName(path))) ||
            ids.Any(id => id.StartsWith("Microsoft.WindowsTerminal", StringComparison.OrdinalIgnoreCase) ||
                          id.StartsWith("Microsoft.Windows.PowerShell", StringComparison.OrdinalIgnoreCase)))
            throw new DeepSeek.Cua.Protocol.NativeFailure("APP_ACCESS_DENIED", "The selected application is excluded by local Computer Use policy");
    }

    internal static ApplicationAuthorization Create(string appId, string name, string iconPath,
        IEnumerable<string?>? aumids = null, IEnumerable<string?>? executablePaths = null)
    {
        var ids = new List<string>();
        var paths = new List<string>();
        if (Path.IsPathFullyQualified(appId)) AddPath(paths, appId);
        else AddId(ids, appId);
        if (aumids is not null) foreach (var aumid in aumids) AddId(ids, aumid);
        if (executablePaths is not null) foreach (var path in executablePaths) AddPath(paths, path);
        var attributes = new Dictionary<string, string[]>();
        if (ids.Count != 0) attributes.Add("windows.aumid", ids.ToArray());
        if (paths.Count != 0) attributes.Add("windows.executablePath", paths.ToArray());
        return new(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("windows-aumid\0" + appId))),
            name, iconPath, attributes);
    }

    // List<string>.Contains uses ordinal equality: AUMIDs stay case-sensitive; paths compare by their upper-case form.
    private static void AddId(List<string> ids, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (ids.Contains(value!)) return;
        ids.Add(value!);
    }

    private static void AddPath(List<string> paths, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        var normalized = value!.ToUpperInvariant();
        if (paths.Contains(normalized)) return;
        paths.Add(normalized);
    }
}
