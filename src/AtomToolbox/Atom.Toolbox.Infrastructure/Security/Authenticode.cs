using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Atom.Toolbox.Infrastructure.Security;

public enum SignatureStatus
{
    /// <summary>Signed, and the signature chains to a trusted root and matches the file.</summary>
    Valid,

    /// <summary>The file carries no embedded signature (or is not a signable type).</summary>
    Unsigned,

    /// <summary>Signed, but the signature is broken, untrusted or explicitly distrusted.</summary>
    Invalid
}

public sealed record SignatureCheck(SignatureStatus Status, string? Signer, string Detail);

/// <summary>
/// Authenticode check with <c>WinVerifyTrust</c> (WINTRUST_ACTION_GENERIC_VERIFY_V2), no UI and
/// no online revocation lookup, so it is fast and works offline. Only embedded signatures are
/// checked; vendor installers carry those.
/// </summary>
public static class Authenticode
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    private const uint TrustNoSignature = 0x800B0100;
    private const uint TrustSubjectFormUnknown = 0x800B0003;
    private const uint TrustProviderUnknown = 0x800B0001;

    public static SignatureCheck Verify(string path)
    {
        var filePath = Marshal.StringToCoTaskMemUni(path);
        var fileInfo = new WintrustFileInfo
        {
            Size = (uint)Marshal.SizeOf<WintrustFileInfo>(),
            FilePath = filePath
        };
        var fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WintrustFileInfo>());
        Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

        var data = new WintrustData
        {
            Size = (uint)Marshal.SizeOf<WintrustData>(),
            UiChoice = 2,               // WTD_UI_NONE
            RevocationChecks = 0,       // WTD_REVOKE_NONE
            UnionChoice = 1,            // WTD_CHOICE_FILE
            File = fileInfoPtr,
            StateAction = 1,            // WTD_STATEACTION_VERIFY
            ProviderFlags = 0x10 | 0x1000 // WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL
        };

        try
        {
            var action = GenericVerifyV2;
            var result = unchecked((uint)WinVerifyTrust(new IntPtr(-1), ref action, ref data));

            data.StateAction = 2; // WTD_STATEACTION_CLOSE
            _ = WinVerifyTrust(new IntPtr(-1), ref action, ref data);

            return result switch
            {
                0 => new SignatureCheck(SignatureStatus.Valid, ReadSigner(path), "Valid signature"),
                TrustNoSignature or TrustSubjectFormUnknown or TrustProviderUnknown =>
                    new SignatureCheck(SignatureStatus.Unsigned, null, "The file is not digitally signed"),
                _ => new SignatureCheck(SignatureStatus.Invalid, ReadSigner(path),
                    $"The signature is not valid (0x{result:X8}). The file may have been changed after signing")
            };
        }
        finally
        {
            Marshal.FreeCoTaskMem(fileInfoPtr);
            Marshal.FreeCoTaskMem(filePath);
        }
    }

    private static string? ReadSigner(string path)
    {
        try
        {
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
            return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr FileHandle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref WintrustData data);
}
