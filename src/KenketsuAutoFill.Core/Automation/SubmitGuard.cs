using System.Text.RegularExpressions;
using OpenQA.Selenium;

namespace KenketsuAutoFill.Automation;

public sealed class SubmitBlockedException(string message) : Exception(message);

/// <summary>
/// その操作の段階で押してよいボタンの条件。
/// ExactLabels は設定で人が明示した文言なので禁止語より優先する。
/// Matcher（あいまい判定）は禁止語チェックを通ったものにだけ使う。
/// </summary>
public sealed record ClickPermission(IReadOnlyCollection<string> ExactLabels, Func<string, bool>? Matcher = null)
{
    public static readonly ClickPermission None = new([]);
}

/// <summary>
/// ツールが押してよいボタンを制限する。最後の送信を絶対に自動で押さないための安全装置。
/// クリック操作はすべてこのクラスを経由させること（IWebElement.Click() を直接呼ばない）。
/// </summary>
public sealed partial class SubmitGuard(SubmitGuardSettings settings)
{
    public void SafeClick(IWebElement element) => SafeClick(element, ClickPermission.None);

    public void SafeClick(IWebElement element, ClickPermission permission)
    {
        var label = GetLabel(element);

        // 最終送信ボタンは何があっても押さない（設定ファイルが空でも既定で「確認」を止める）
        if (settings.ForbiddenExactTexts.Append("確認").Contains(label, StringComparer.Ordinal))
        {
            throw new SubmitBlockedException($"「{label}」は最終送信ボタンのため、自動では押しません。");
        }

        if (permission.ExactLabels.Contains(label, StringComparer.Ordinal))
        {
            element.Click();
            return;
        }

        var forbidden = settings.ForbiddenButtonWords.FirstOrDefault(w => label.Contains(w, StringComparison.Ordinal));
        if (forbidden is not null)
        {
            throw new SubmitBlockedException($"「{label}」は送信系のボタン（禁止語: {forbidden}）のため、自動では押しません。");
        }

        if (permission.Matcher?.Invoke(label) == true
            || settings.AllowedButtonTexts.Contains(label, StringComparer.Ordinal))
        {
            element.Click();
            return;
        }

        throw new SubmitBlockedException($"「{label}」は許可リストにないため、自動では押しません。");
    }

    public static string GetLabel(IWebElement element)
    {
        var text = element.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            text = element.GetDomProperty("value") ?? element.GetAttribute("aria-label") ?? string.Empty;
        }
        return Whitespace().Replace(text, " ").Trim();
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
