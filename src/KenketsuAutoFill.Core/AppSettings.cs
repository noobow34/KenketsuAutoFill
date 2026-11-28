using System.Text.Json;

namespace KenketsuAutoFill;

/// <summary>公開してよい設定値のみを持つ。秘密情報はここに置かない。</summary>
public sealed class AppSettings
{
    public string LoginUrl { get; set; } = "https://www.kenketsu.jp/Login?startURL=%2F";
    public string Browser { get; set; } = "chrome";
    public int TimeoutSeconds { get; set; } = 20;
    public SelectorSettings Selectors { get; set; } = new();
    public QuestionnaireStartSettings QuestionnaireStart { get; set; } = new();
    public SubmitGuardSettings SubmitGuard { get; set; } = new();

    public static AppSettings Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        var json = File.ReadAllText(path);
        var settings = JsonSerializer.Deserialize<AppSettings>(json, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        return settings ?? new AppSettings();
    }
}

public sealed class SelectorSettings
{
    public string PasswordInput { get; set; } = "input[type='password']";
    public string IdInputPreferred { get; set; } = "input[type='text'][placeholder*='10桁']";
    public string IdInputFallback { get; set; } = "input[type='text']";
    public string LoginButtonText { get; set; } = "ログイン";
    public string LoginPathFragment { get; set; } = "/Login";
}

/// <summary>ログイン後の「事前問診を開始」ボタンの見つけ方。</summary>
public sealed class QuestionnaireStartSettings
{
    /// <summary>完全一致なら押してよい文言。送信ボタンの文言は入れないこと。</summary>
    public List<string> ExactTexts { get; set; } = ["事前問診回答の開始"]; // 2026-11-28 実画面で確認

    /// <summary>完全一致が無いときの予備判定: この語を含み…</summary>
    public string RequiredWord { get; set; } = "問診";

    /// <summary>…かつ、これらのどれかを含み…</summary>
    public List<string> AnyOfWords { get; set; } = ["開始", "はじめる", "始める"];

    /// <summary>…これらを含まないもの（お知らせのリンク等を除外）。</summary>
    public List<string> ExcludeWords { get; set; } = ["お知らせ", "について"];

    public bool IsExactMatch(string label) => ExactTexts.Contains(label, StringComparer.Ordinal);

    public bool IsLooseMatch(string label) =>
        label.Contains(RequiredWord, StringComparison.Ordinal)
        && AnyOfWords.Any(w => label.Contains(w, StringComparison.Ordinal))
        && !ExcludeWords.Any(w => label.Contains(w, StringComparison.Ordinal));
}

public sealed class SubmitGuardSettings
{
    /// <summary>最終送信ボタン（「入力内容確認」画面の「確認」）。完全一致で、どの許可よりも優先して押さない。</summary>
    public List<string> ForbiddenExactTexts { get; set; } = ["確認"];

    public List<string> AllowedButtonTexts { get; set; } = ["ログイン"];
    public List<string> ForbiddenButtonWords { get; set; } = ["送信", "回答する", "確定", "登録", "申し込む", "予約する", "完了"];
}
