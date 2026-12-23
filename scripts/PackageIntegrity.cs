// Language-independent NTFS mandatory integrity level inspection and Medium-only repair for bundled executables.
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

public static class PackageIntegrity
{
    public const uint Medium = 0x2000;

    const uint LabelInfo = 0x10;
    const uint FileObject = 1;
    const uint ReadAccess = 0x00020080;
    const uint ReadDataAccess = 0x00020081;
    const uint WriteDeleteAccess = 0x40030080; // GENERIC_WRITE | DELETE | READ_CONTROL | FILE_READ_ATTRIBUTES
    const uint WriteOwner = 0x00080000;
    const uint ShareReadDelete = 0x00000005;
    const uint ShareReadOnly = 0x00000001;
    const uint CreateNew = 1;
    const uint OpenExisting = 3;
    const uint FileAttributeNormal = 0x00000080;
    const uint OpenReparsePoint = 0x00200000;
    const int FileRenameInfo = 3;
    const int FileDispositionInfo = 4;
    const int ErrorAccessDenied = 5;

    static readonly string[] Files = {
        @"runtime\node.exe",
        @"native\win-x64\dsh-cua-windows.exe",
        @"native\win-x64\cua-approval.exe",
        @"native\win-x64\cua-preview.exe",
        @"native\win-x64\cua-register.exe"
    };

    public static string[] Paths()
    {
        return (string[])Files.Clone();
    }

    [StructLayout(LayoutKind.Explicit, Size = 52)]
    struct FileInfoNative
    {
        [FieldOffset(0)] public uint Attributes;
        [FieldOffset(40)] public uint Links;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(
        string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileWithSecurity(
        string path, uint access, uint share, ref SecurityAttributes security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(
        SafeFileHandle file, byte[] buffer, uint bytesToRead, out uint bytesRead, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool WriteFile(
        SafeFileHandle file, byte[] buffer, uint bytesToWrite, out uint bytesWritten, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool FlushFileBuffers(SafeFileHandle file);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetFileInformationByHandle(
        SafeFileHandle file, int infoClass, IntPtr info, uint bufferSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(
        SafeFileHandle file, out FileInfoNative info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandle(
        SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(
        IntPtr token, int informationClass, IntPtr buffer, uint size, out uint needed);

    [DllImport("advapi32.dll")]
    static extern uint GetSecurityInfo(
        SafeFileHandle file, uint type, uint information,
        IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl, out IntPtr descriptor);

    [DllImport("advapi32.dll")]
    static extern uint SetSecurityInfo(
        SafeFileHandle file, uint type, uint information,
        IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string sddl, uint revision, out IntPtr descriptor, IntPtr size);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetSecurityDescriptorSacl(
        IntPtr descriptor, out bool present, out IntPtr sacl, out bool defaulted);

    [DllImport("advapi32.dll")]
    static extern bool IsValidAcl(IntPtr acl);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetAce(IntPtr acl, uint index, out IntPtr ace);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool InitializeAcl(IntPtr acl, uint size, uint revision);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AddMandatoryAce(
        IntPtr acl, uint revision, uint flags, uint policy, byte[] sid);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    static void Check(bool ok)
    {
        if (!ok)
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    static void CheckStatus(uint status)
    {
        if (status != 0)
            throw new Win32Exception((int)status);
    }

    static uint ReadRid(IntPtr sid)
    {
        if (sid == IntPtr.Zero ||
            Marshal.ReadByte(sid, 0) != 1 ||
            Marshal.ReadByte(sid, 1) != 1)
            throw new InvalidDataException("Invalid integrity SID.");

        for (int i = 2; i < 7; i++)
            if (Marshal.ReadByte(sid, i) != 0)
                throw new InvalidDataException("Unexpected integrity SID authority.");

        if (Marshal.ReadByte(sid, 7) != 16)
            throw new InvalidDataException("Expected mandatory label SID S-1-16.");

        return unchecked((uint)Marshal.ReadInt32(sid, 8));
    }

    public static uint CurrentLevel()
    {
        using (var identity = WindowsIdentity.GetCurrent())
        {
            uint needed;
            GetTokenInformation(identity.Token, 25, IntPtr.Zero, 0, out needed);

            if (Marshal.GetLastWin32Error() != 122 || needed == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            IntPtr buffer = Marshal.AllocHGlobal(checked((int)needed));
            try
            {
                Check(GetTokenInformation(identity.Token, 25, buffer, needed, out needed));
                return ReadRid(Marshal.ReadIntPtr(buffer));
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    static string ResolveAllowedPath(string root, string relative)
    {
        if (Array.IndexOf(Files, relative) < 0)
            throw new InvalidOperationException("Executable is outside the repair allowlist.");

        return Path.GetFullPath(Path.Combine(Path.GetFullPath(root), relative));
    }

    static SafeFileHandle Open(string root, string relative, uint access, uint share)
    {
        string path = ResolveAllowedPath(root, relative);

        var file = CreateFile(
            path,
            access,
            share,
            IntPtr.Zero,
            OpenExisting,
            OpenReparsePoint,
            IntPtr.Zero);

        if (file.IsInvalid)
            throw new Win32Exception(Marshal.GetLastWin32Error());

        try
        {
            FileInfoNative info;
            Check(GetFileInformationByHandle(file, out info));

            if ((info.Attributes & 0x410) != 0 || info.Links != 1)
                throw new InvalidOperationException("Refusing directory, reparse point or hard link.");

            var actual = new StringBuilder(32768);
            uint n = GetFinalPathNameByHandle(file, actual, (uint)actual.Capacity, 0);

            if (n == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error());

            if (n >= actual.Capacity ||
                !String.Equals(actual.ToString(), @"\\?\" + path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Refusing redirected executable path.");

            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    static uint? ReadLabel(SafeFileHandle file, out uint policy, out byte flags)
    {
        policy = 0;
        flags = 0;

        IntPtr sd;
        CheckStatus(GetSecurityInfo(
            file, FileObject, LabelInfo,
            IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out sd));

        try
        {
            bool present, defaulted;
            IntPtr acl;

            Check(GetSecurityDescriptorSacl(sd, out present, out acl, out defaulted));

            if (!present || acl == IntPtr.Zero)
                return null;

            if (!IsValidAcl(acl))
                throw new InvalidDataException("Invalid mandatory label ACL.");

            int count = (ushort)Marshal.ReadInt16(acl, 4);
            uint? result = null;

            for (int i = 0; i < count; i++)
            {
                IntPtr ace;
                Check(GetAce(acl, (uint)i, out ace));

                if (Marshal.ReadByte(ace, 0) != 0x11)
                    continue;

                if (result.HasValue || (ushort)Marshal.ReadInt16(ace, 2) != 20)
                    throw new InvalidDataException("Unexpected mandatory label ACE.");

                flags = Marshal.ReadByte(ace, 1);
                policy = unchecked((uint)Marshal.ReadInt32(ace, 4));
                result = ReadRid(IntPtr.Add(ace, 8));
            }

            return result;
        }
        finally
        {
            LocalFree(sd);
        }
    }

    static byte[] CopyAndHash(SafeFileHandle source, SafeFileHandle dest)
    {
        byte[] buffer = new byte[65536];
        using (var sha = SHA256.Create())
        {
            while (true)
            {
                uint read;
                Check(ReadFile(source, buffer, (uint)buffer.Length, out read, IntPtr.Zero));
                if (read == 0) break;

                sha.TransformBlock(buffer, 0, (int)read, null, 0);

                uint written;
                Check(WriteFile(dest, buffer, read, out written, IntPtr.Zero));
                if (written != read)
                    throw new IOException("Incomplete write while recreating executable.");
            }
            sha.TransformFinalBlock(buffer, 0, 0);
            Check(FlushFileBuffers(dest));
            return sha.Hash;
        }
    }

    static byte[] HashHandle(SafeFileHandle file)
    {
        byte[] buffer = new byte[65536];
        using (var sha = SHA256.Create())
        {
            while (true)
            {
                uint read;
                Check(ReadFile(file, buffer, (uint)buffer.Length, out read, IntPtr.Zero));
                if (read == 0) break;
                sha.TransformBlock(buffer, 0, (int)read, null, 0);
            }
            sha.TransformFinalBlock(buffer, 0, 0);
            return sha.Hash;
        }
    }

    static void MarkForDeleteByHandle(SafeFileHandle file)
    {
        IntPtr info = Marshal.AllocHGlobal(1);
        try
        {
            Marshal.WriteByte(info, 0, 1);
            SetFileInformationByHandle(file, FileDispositionInfo, info, 1);
        }
        finally
        {
            Marshal.FreeHGlobal(info);
        }
    }

    static void RenameByHandle(SafeFileHandle file, string targetPath)
    {
        byte[] nameBytes = Encoding.Unicode.GetBytes(targetPath);
        int rootOffset = IntPtr.Size;
        int lenOffset = IntPtr.Size * 2;
        int nameOffset = lenOffset + 4;
        int totalSize = nameOffset + nameBytes.Length + 2;

        IntPtr info = Marshal.AllocHGlobal(totalSize);
        try
        {
            for (int i = 0; i < totalSize; i++)
                Marshal.WriteByte(info, i, 0);
            Marshal.WriteByte(info, 0, 1); // ReplaceIfExists = TRUE
            Marshal.WriteIntPtr(info, rootOffset, IntPtr.Zero);
            Marshal.WriteInt32(info, lenOffset, nameBytes.Length);
            Marshal.Copy(nameBytes, 0, IntPtr.Add(info, nameOffset), nameBytes.Length);

            if (!SetFileInformationByHandle(file, FileRenameInfo, info, (uint)totalSize))
            {
                int err = Marshal.GetLastWin32Error();
                throw new Win32Exception(err,
                    "Could not replace executable (it may be currently in use; close Antigravity and retry).");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(info);
        }
    }

    public static uint? FileLevel(string root, string relative)
    {
        using (var file = Open(root, relative, ReadAccess, ShareReadDelete))
        {
            uint policy;
            byte flags;
            return ReadLabel(file, out policy, out flags);
        }
    }

    static bool TryRepairInPlace(string root, string relative)
    {
        SafeFileHandle file;
        try
        {
            file = Open(root, relative, ReadAccess | WriteOwner, ShareReadDelete);
        }
        catch (Win32Exception e)
        {
            if (e.NativeErrorCode == ErrorAccessDenied)
                return false;
            throw;
        }

        using (file)
        {
            uint policy;
            byte flags;
            uint? current = ReadLabel(file, out policy, out flags);

            if (!current.HasValue || current.Value >= Medium)
                return true;

            if ((policy & ~7u) != 0 || (flags & ~0x10) != 0)
                throw new InvalidDataException("Unsupported mandatory label policy or flags.");

            // Preserve NW, NR and NX. Always retain NO_WRITE_UP.
            uint requiredPolicy = policy | 1u;
            var sid = new SecurityIdentifier("S-1-16-8192");
            byte[] binary = new byte[sid.BinaryLength];
            sid.GetBinaryForm(binary, 0);

            IntPtr acl = Marshal.AllocHGlobal(64);
            try
            {
                Check(InitializeAcl(acl, 64, 2));
                Check(AddMandatoryAce(acl, 2, 0, requiredPolicy, binary));
                uint status = SetSecurityInfo(
                    file, FileObject, LabelInfo,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, acl);
                if (status == ErrorAccessDenied)
                    return false;
                CheckStatus(status);
            }
            finally
            {
                Marshal.FreeHGlobal(acl);
            }

            uint? after = ReadLabel(file, out policy, out flags);
            if (after != Medium || policy != requiredPolicy || flags != 0)
                throw new InvalidOperationException("Explicit Medium label verification failed.");

            return true;
        }
    }

    static void RecreateWithMediumLabel(string root, string relative)
    {
        string targetPath = ResolveAllowedPath(root, relative);
        string tempPath = targetPath + ".cua-il-" + Guid.NewGuid().ToString("N") + ".tmp";

        uint requiredPolicy;
        byte[] expectedHash;
        SafeFileHandle dest = null;
        bool renamed = false;

        try
        {
            // Open source without FILE_SHARE_DELETE to prevent replacement while copying, then close before handle rename.
            using (var source = Open(root, relative, ReadDataAccess, ShareReadOnly))
            {
                uint policy;
                byte flags;
                uint? current = ReadLabel(source, out policy, out flags);

                if (!current.HasValue || current.Value >= Medium)
                    return;

                if ((policy & ~7u) != 0 || (flags & ~0x10) != 0)
                    throw new InvalidDataException("Unsupported mandatory label policy or flags.");

                requiredPolicy = policy | 1u;
                string policyText = "NW"
                    + ((requiredPolicy & 2u) != 0 ? "NR" : "")
                    + ((requiredPolicy & 4u) != 0 ? "NX" : "");
                string sddl = "S:(ML;;" + policyText + ";;;ME)";

                IntPtr sd;
                Check(ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out sd, IntPtr.Zero));
                try
                {
                    var sa = new SecurityAttributes
                    {
                        Length = Marshal.SizeOf(typeof(SecurityAttributes)),
                        SecurityDescriptor = sd,
                        InheritHandle = 0
                    };

                    dest = CreateFileWithSecurity(
                        tempPath,
                        WriteDeleteAccess,
                        0,
                        ref sa,
                        CreateNew,
                        FileAttributeNormal | OpenReparsePoint,
                        IntPtr.Zero);

                    if (dest.IsInvalid)
                        throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                finally
                {
                    LocalFree(sd);
                }

                expectedHash = CopyAndHash(source, dest);

                uint afterPolicy;
                byte afterFlags;
                uint? after = ReadLabel(dest, out afterPolicy, out afterFlags);
                if (after != Medium || afterPolicy != requiredPolicy || afterFlags != 0)
                    throw new InvalidOperationException("Recreated Medium label verification failed.");
            }

            // Perform handle-based atomic replacement while retaining exclusive ownership of dest.
            RenameByHandle(dest, targetPath);
            renamed = true;
            dest.Dispose();
            dest = null;

            using (var verified = Open(root, relative, ReadDataAccess, ShareReadDelete))
            {
                uint finalPolicy;
                byte finalFlags;
                uint? finalLevel = ReadLabel(verified, out finalPolicy, out finalFlags);
                if (finalLevel != Medium || finalPolicy != requiredPolicy || finalFlags != 0)
                    throw new InvalidOperationException("Post-replace Medium label verification failed.");

                byte[] actualHash = HashHandle(verified);
                if (!expectedHash.SequenceEqual(actualHash))
                    throw new InvalidOperationException("Post-replace executable digest verification failed.");
            }
        }
        finally
        {
            if (dest != null)
            {
                if (!renamed && !dest.IsInvalid)
                {
                    try { MarkForDeleteByHandle(dest); }
                    catch { /* Best-effort handle-based temporary cleanup. */ }
                }
                dest.Dispose();
            }
        }
    }

    static void RepairOne(string root, string relative)
    {
        uint? before = FileLevel(root, relative);

        if (!before.HasValue || before.Value >= Medium)
            return;

        if (!TryRepairInPlace(root, relative))
            RecreateWithMediumLabel(root, relative);

        Console.Error.WriteLine("Restored Medium Integrity: " + relative);
    }

    public static void Repair(string root)
    {
        if (CurrentLevel() < Medium)
            throw new InvalidOperationException("Repair requires a trusted Medium Integrity process.");

        var failures = new StringBuilder();
        Exception firstError = null;
        foreach (string relative in Files)
        {
            try
            {
                RepairOne(root, relative);
            }
            catch (Exception e)
            {
                var native = e as Win32Exception;
                string code = native == null ? "" : " Win32=" + native.NativeErrorCode;
                if (failures.Length > 0) failures.Append("; ");
                failures.Append(relative).Append(" (").Append(code.Trim()).Append(code.Length > 0 ? " " : "").Append(e.Message).Append(")");
                if (firstError == null) firstError = e;
            }
        }
        if (firstError != null)
        {
            throw new InvalidOperationException(
                "Integrity repair failed for: " + failures.ToString() +
                ". Close running Antigravity/CUA processes or use a verified package in a normal user folder.",
                firstError);
        }
    }
}
