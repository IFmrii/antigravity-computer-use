using System.Runtime.InteropServices;

namespace DeepSeek.Cua.Windows;

// Native permission query failures return null, which is treated as insufficient permission.
internal static class ProcessIntegrity
{
    internal const uint MediumIntegrityLevel = 0x2000;

    internal const string LowIntegrityGuidance =
        "The CUA helper is running at Low Integrity or below. " +
        "The executable may have inherited a Low Mandatory Label from its installation directory. " +
        "Check the installation directory, reinstall from a trusted package, or restore Medium Integrity labels on the bundled executables. " +
        "Restart Antigravity after repair.";

    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private const int ErrorInsufficientBuffer = 122;

    internal static bool IsCurrentBelowMedium() =>
        Read(Win32.GetCurrentProcess()) is uint level && level < MediumIntegrityLevel;

    internal static uint? ReadProcess(uint processId)
    {
        var process = Win32.OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == 0) return null;
        try { return Read(process); }
        finally { Win32.CloseHandle(process); }
    }

    internal static uint? Read(nint process)
    {
        if (!Win32.OpenProcessToken(process, TokenQuery, out var token)) return null;
        try
        {
            Win32.GetTokenInformation(token, TokenIntegrityLevel, 0, 0, out var size);
            if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer) return null;
            var buffer = Marshal.AllocHGlobal(checked((int)size));
            try
            {
                if (!Win32.GetTokenInformation(token, TokenIntegrityLevel, buffer, size, out _)) return null;
                var sid = Marshal.ReadIntPtr(buffer);
                var count = Marshal.ReadByte(Win32.GetSidSubAuthorityCount(sid));
                if (count == 0) return null;
                return unchecked((uint)Marshal.ReadInt32(Win32.GetSidSubAuthority(sid, (uint)(count - 1))));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { Win32.CloseHandle(token); }
    }
}
