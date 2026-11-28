using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace KenketsuAutoFill.Credentials;

/// <summary>
/// Windows 資格情報マネージャー（汎用資格情報）に保存する。
/// 中身は Windows がログオンユーザー単位で暗号化（DPAPI）して保持する。
/// 「コントロールパネル → 資格情報マネージャー → Windows 資格情報」から確認・削除できる。
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsCredentialStore : ICredentialStore
{
    public const string TargetName = "KenketsuAutoFill:LoveBlood";

    public bool CanPersist => true;
    public string Description => $"Windows 資格情報マネージャー（{TargetName}）";

    public LoginCredential? Load()
    {
        if (!NativeMethods.CredRead(TargetName, NativeMethods.CRED_TYPE_GENERIC, 0, out var ptr))
        {
            var err = Marshal.GetLastWin32Error();
            if (err == NativeMethods.ERROR_NOT_FOUND)
            {
                return null;
            }
            throw new Win32Exception(err, "資格情報の読み込みに失敗しました。");
        }

        try
        {
            var cred = Marshal.PtrToStructure<NativeMethods.CREDENTIAL>(ptr);
            var userName = Marshal.PtrToStringUni(cred.UserName) ?? string.Empty;
            var password = cred.CredentialBlobSize > 0
                ? Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2)
                : string.Empty;
            return new LoginCredential(userName, password);
        }
        finally
        {
            NativeMethods.CredFree(ptr);
        }
    }

    public void Save(LoginCredential credential)
    {
        var blob = Encoding.Unicode.GetBytes(credential.Password);
        var blobPtr = Marshal.AllocHGlobal(blob.Length);
        var targetPtr = Marshal.StringToHGlobalUni(TargetName);
        var userPtr = Marshal.StringToHGlobalUni(credential.DonorId);
        var commentPtr = Marshal.StringToHGlobalUni("献血 事前問診 自動記入ツール用ログイン情報");
        try
        {
            Marshal.Copy(blob, 0, blobPtr, blob.Length);
            var cred = new NativeMethods.CREDENTIAL
            {
                Type = NativeMethods.CRED_TYPE_GENERIC,
                TargetName = targetPtr,
                UserName = userPtr,
                Comment = commentPtr,
                CredentialBlob = blobPtr,
                CredentialBlobSize = (uint)blob.Length,
                Persist = NativeMethods.CRED_PERSIST_LOCAL_MACHINE,
            };

            if (!NativeMethods.CredWrite(ref cred, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "資格情報の保存に失敗しました。");
            }
        }
        finally
        {
            // パスワードのコピーをメモリから消してから解放する
            Array.Clear(blob);
            for (var i = 0; i < blob.Length; i++)
            {
                Marshal.WriteByte(blobPtr, i, 0);
            }
            Marshal.FreeHGlobal(blobPtr);
            Marshal.FreeHGlobal(targetPtr);
            Marshal.FreeHGlobal(userPtr);
            Marshal.FreeHGlobal(commentPtr);
        }
    }

    public bool Delete()
    {
        if (NativeMethods.CredDelete(TargetName, NativeMethods.CRED_TYPE_GENERIC, 0))
        {
            return true;
        }

        var err = Marshal.GetLastWin32Error();
        if (err == NativeMethods.ERROR_NOT_FOUND)
        {
            return false;
        }
        throw new Win32Exception(err, "資格情報の削除に失敗しました。");
    }

    private static class NativeMethods
    {
        public const uint CRED_TYPE_GENERIC = 1;
        public const uint CRED_PERSIST_LOCAL_MACHINE = 2;
        public const int ERROR_NOT_FOUND = 1168;

        [StructLayout(LayoutKind.Sequential)]
        public struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public IntPtr TargetName;
            public IntPtr Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public IntPtr TargetAlias;
            public IntPtr UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredRead(string target, uint type, uint reservedFlag, out IntPtr credential);

        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CredDelete(string target, uint type, uint flags);

        [DllImport("advapi32.dll", SetLastError = false)]
        public static extern void CredFree(IntPtr buffer);
    }
}
