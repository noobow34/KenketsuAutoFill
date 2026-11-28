using System.Text;
using System.Text.RegularExpressions;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace KenketsuAutoFill.Automation;

public enum StartStatus
{
    /// <summary>開始ボタンを押して画面が変わった。</summary>
    Started,

    /// <summary>開始ボタンが見つからない（当日でない・予約なし・文言変更など）。</summary>
    NotFound,

    /// <summary>押したが画面の変化を確認できなかった。</summary>
    Unknown,
}

public sealed record StartResult(
    StartStatus Status,
    string Url,
    string? ClickedLabel,
    IReadOnlyList<string> VisibleButtons,
    string? DiagnosticsFile);

/// <summary>
/// ログイン後の画面で「事前問診を開始」ボタンを探して押す。押した先の問診画面では何もしない。
/// </summary>
public sealed partial class QuestionnaireStartPage(IWebDriver driver, AppSettings settings, SubmitGuard guard)
{
    private const string ClickableSelector =
        "a, button, input[type='submit'], input[type='button'], [role='button']";

    private readonly QuestionnaireStartSettings _cfg = settings.QuestionnaireStart;
    private TimeSpan Timeout => TimeSpan.FromSeconds(settings.TimeoutSeconds);

    /// <summary>テスト用に画面の HTML を保存する。null なら保存しない。</summary>
    public PageCapture? Capture { get; init; }

    public StartResult Start()
    {
        WaitForDocumentReady();

        // ログイン直後は描画が遅れることがあるので、少し待ちながら探す
        IWebElement? button = null;
        try
        {
            button = new WebDriverWait(driver, TimeSpan.FromSeconds(Math.Min(settings.TimeoutSeconds, 10)))
                .Until(_ => FindStartButton());
        }
        catch (WebDriverTimeoutException)
        {
        }

        if (button is null)
        {
            var labels = VisibleLabels();
            var file = WriteDiagnostics(labels);
            return new StartResult(StartStatus.NotFound, driver.Url, null, labels, file);
        }

        Capture?.Save(driver, "ログイン後-" + driver.Title.Trim());
        var label = SubmitGuard.GetLabel(button);
        var urlBefore = driver.Url;
        var handlesBefore = driver.WindowHandles.ToHashSet();

        guard.SafeClick(button, new ClickPermission(_cfg.ExactTexts, _cfg.IsLooseMatch));

        // 新しいタブで開く場合はそちらへ切り替える
        var changed = WaitUntil(() =>
        {
            var newHandle = driver.WindowHandles.FirstOrDefault(h => !handlesBefore.Contains(h));
            if (newHandle is not null)
            {
                driver.SwitchTo().Window(newHandle);
                return true;
            }
            return driver.Url != urlBefore || IsStale(button);
        });

        WaitForDocumentReady();
        return new StartResult(changed ? StartStatus.Started : StartStatus.Unknown, driver.Url, label, [], null);
    }

    private IWebElement? FindStartButton()
    {
        var candidates = driver.FindElements(By.CssSelector(ClickableSelector))
            .Where(IsDisplayedSafe)
            .Select(e => (Element: e, Label: SubmitGuard.GetLabel(e)))
            .ToList();

        return candidates.FirstOrDefault(c => _cfg.IsExactMatch(c.Label)).Element
            ?? candidates.FirstOrDefault(c => _cfg.IsLooseMatch(c.Label)).Element;
    }

    /// <summary>見つからなかったときの手がかり。画面上のボタン・リンクの文言だけを集める（入力値は集めない）。</summary>
    private List<string> VisibleLabels()
    {
        return driver.FindElements(By.CssSelector(ClickableSelector))
            .Where(IsDisplayedSafe)
            .Select(e => MaskDigits(SubmitGuard.GetLabel(e)))
            .Where(t => t.Length is > 0 and <= 60)
            .Distinct()
            .Take(80)
            .ToList();
    }

    private string? WriteDiagnostics(IReadOnlyList<string> labels)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "KenketsuAutoFill", "diagnostics");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"start-button-not-found-{DateTime.Now:yyyyMMdd-HHmmss}.txt");

            var uri = new Uri(driver.Url);
            var sb = new StringBuilder();
            sb.AppendLine("「事前問診を開始」ボタンが見つからなかったときの画面情報");
            sb.AppendLine("（ボタン・リンクの文言のみ。4桁以上の数字は伏せ字。入力値は含みません）");
            sb.AppendLine($"日時: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"ページ: {uri.Host}{uri.AbsolutePath}");
            sb.AppendLine($"タイトル: {MaskDigits(driver.Title)}");
            sb.AppendLine();
            foreach (var l in labels)
            {
                sb.AppendLine($"- {l}");
            }
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool WaitUntil(Func<bool> condition)
    {
        try
        {
            new WebDriverWait(driver, Timeout).Until(_ => condition());
            return true;
        }
        catch (WebDriverTimeoutException)
        {
            return false;
        }
    }

    private void WaitForDocumentReady() => WaitUntil(() =>
        ((IJavaScriptExecutor)driver).ExecuteScript("return document.readyState") as string == "complete");

    private static bool IsDisplayedSafe(IWebElement e)
    {
        try
        {
            return e.Displayed;
        }
        catch (StaleElementReferenceException)
        {
            return false;
        }
    }

    private static bool IsStale(IWebElement e)
    {
        try
        {
            _ = e.Enabled;
            return false;
        }
        catch (StaleElementReferenceException)
        {
            return true;
        }
    }

    private static string MaskDigits(string s) => LongDigits().Replace(s, m => new string('*', m.Length));

    [GeneratedRegex(@"\d{4,}")]
    private static partial Regex LongDigits();
}
