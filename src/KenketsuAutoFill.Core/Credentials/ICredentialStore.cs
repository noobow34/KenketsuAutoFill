namespace KenketsuAutoFill.Credentials;

/// <summary>ラブラッドのログイン情報。ToString() で中身を出さない。</summary>
public sealed record LoginCredential(string DonorId, string Password)
{
    /// <summary>ログ表示用。先頭2桁・末尾2桁以外を伏せる。</summary>
    public string MaskedId =>
        DonorId.Length <= 4 ? new string('*', DonorId.Length)
                            : DonorId[..2] + new string('*', DonorId.Length - 4) + DonorId[^2..];

    public override string ToString() => $"LoginCredential(Id={MaskedId}, Password=***)";
}

/// <summary>ログイン情報の保存先。OS ごとに実装を差し替える。</summary>
public interface ICredentialStore
{
    /// <summary>この環境で永続保存できるか。</summary>
    bool CanPersist { get; }

    string Description { get; }

    LoginCredential? Load();

    void Save(LoginCredential credential);

    /// <summary>削除した場合 true。もともと無ければ false。</summary>
    bool Delete();
}

/// <summary>保存しない（毎回入力）。共有 PC や Windows 以外向け。</summary>
public sealed class NoPersistCredentialStore : ICredentialStore
{
    public bool CanPersist => false;
    public string Description => "保存しない（毎回入力）";
    public LoginCredential? Load() => null;
    public void Save(LoginCredential credential) { }
    public bool Delete() => false;
}

public static class CredentialStoreFactory
{
    public static ICredentialStore Create(bool noSave)
    {
        if (noSave)
        {
            return new NoPersistCredentialStore();
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentialStore();
        }

        // TODO: macOS Keychain / Linux libsecret
        return new NoPersistCredentialStore();
    }
}
