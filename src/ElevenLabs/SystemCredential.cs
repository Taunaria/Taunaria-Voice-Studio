using System.Runtime.InteropServices;
using TVS.Application;

namespace TVS.ElevenLabs;

// Read existing entries only. The project UUID is a reference, never a secret.
internal static class SystemCredential
{
    private const string Service = "Taunaria.VoiceStudio.ElevenLabs";

    internal static string Read(Guid project)
    {
        string account = project.ToString("D");
        if (OperatingSystem.IsMacOS()) return Keychain.Read(account);
        if (OperatingSystem.IsWindows()) return Windows.Read($"{Service}/{account}");
        throw Unavailable();
    }

    private static ProviderException Unavailable() => new(ProviderError.CredentialUnavailable);

    private static class Windows
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Credential
        {
            public uint Flags, Type;
            public nint Target, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint Size;
            public nint Blob;
        }

        [DllImport("advapi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern bool CredReadW(string target, uint type, uint flags, out nint result);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(nint result);

        internal static string Read(string target)
        {
            const uint generic = 1;
            if (!CredReadW(target, generic, 0, out var item)) throw Unavailable();
            try
            {
                var value = Marshal.PtrToStructure<Credential>(item);
                if (value.Blob == 0 || value.Size is 0 or > 2560 || value.Size % 2 != 0) throw Unavailable();
                return Marshal.PtrToStringUni(value.Blob, (int)value.Size / 2);
            }
            finally { CredFree(item); }
        }
    }

    private static class Keychain
    {
        private const string Security = "/System/Library/Frameworks/Security.framework/Security";
        private const string Core = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

        [DllImport(Security)]
        private static extern int SecItemCopyMatching(nint query, out nint result);
        [DllImport(Core)]
        private static extern nint CFStringCreateWithCString(nint allocator,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);
        [DllImport(Core)]
        private static extern nint CFDictionaryCreate(nint allocator, nint[] keys, nint[] values,
            nint count, nint keyCallbacks, nint valueCallbacks);
        [DllImport(Core)]
        private static extern nint CFDataGetLength(nint data);
        [DllImport(Core)]
        private static extern nint CFDataGetBytePtr(nint data);
        [DllImport(Core)]
        private static extern void CFRelease(nint value);

        private static readonly nint SecurityLibrary = NativeLibrary.Load(Security);
        private static readonly nint CoreLibrary = NativeLibrary.Load(Core);
        private static nint Constant(string name, bool core = false) =>
            Marshal.ReadIntPtr(NativeLibrary.GetExport(core ? CoreLibrary : SecurityLibrary, name));

        internal static string Read(string account)
        {
            const uint utf8 = 0x08000100;
            nint service = 0, user = 0, query = 0, data = 0;
            try
            {
                service = CFStringCreateWithCString(0, Service, utf8);
                user = CFStringCreateWithCString(0, account, utf8);
                if (service == 0 || user == 0) throw Unavailable();
                nint[] keys = [Constant("kSecClass"), Constant("kSecAttrService"),
                    Constant("kSecAttrAccount"), Constant("kSecReturnData")];
                nint[] values = [Constant("kSecClassGenericPassword"), service, user,
                    Constant("kCFBooleanTrue", core: true)];
                // Borrow the constants and strings for the duration of this synchronous lookup.
                query = CFDictionaryCreate(0, keys, values, keys.Length, 0, 0);
                if (query == 0 || SecItemCopyMatching(query, out data) != 0 || data == 0) throw Unavailable();
                var length = CFDataGetLength(data);
                if (length is <= 0 or > 2560) throw Unavailable();
                return Marshal.PtrToStringUTF8(CFDataGetBytePtr(data), (int)length);
            }
            finally
            {
                if (data != 0) CFRelease(data);
                if (query != 0) CFRelease(query);
                if (user != 0) CFRelease(user);
                if (service != 0) CFRelease(service);
            }
        }
    }
}
