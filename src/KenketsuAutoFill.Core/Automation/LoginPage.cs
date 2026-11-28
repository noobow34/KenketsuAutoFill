using KenketsuAutoFill.Credentials;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace KenketsuAutoFill.Automation;

public enum LoginStatus
{
    Success,
    Failed,
    Unknown,
}

public sealed record LoginResult(LoginStatus Status, string Url, IReadOnlyList<string> Messages);

/// <summary>
/// ラブラッドのログイン画面の操作。
/// name/id は Visualforce の自動生成値（Login:j_id78:j_id80 等）で変わり得るため使わず、
/// 「パスワード欄 → それを含む form → form 内の要素」という構造で特定する。
/// </summary>
public sealed class LoginPage(IWebDriver driver, AppSettings settings, SubmitGuard guard)
{
    private readonly SelectorSettings _sel = settings.Selectors;
    private TimeSpan Timeout => TimeSpan.FromSeconds(settings.TimeoutSeconds);

    public LoginResult Login(LoginCredential credential)
    {
        driver.Navigate().GoToUrl(settings.LoginUrl);

        var wait = new WebDriverWait(driver, Timeout);
        wait.IgnoreExceptionTypes(typeof(NoSuchElementException), typeof(StaleElementReferenceException));

        IWebElement password;
        try
        {
            password = wait.Until(d => d.FindElements(By.CssSelector(_sel.PasswordInput)).FirstOrDefault(e => e.Displayed));
        }
        catch (WebDriverTimeoutException)
        {
            throw new InvalidOperationException("ログインフォームが見つかりません。メンテナンス中か、画面構成が変わった可能性があります。");
        }

        var form = password.FindElement(By.XPath("./ancestor::form[1]"));
        var idInput = FindIdInput(form)
            ?? throw new InvalidOperationException("ID 入力欄が見つかりません。画面構成が変わった可能性があります。");
        var button = FindLoginButton(form)
            ?? throw new InvalidOperationException("ログインボタンが見つかりません。画面構成が変わった可能性があります。");

        Fill(idInput, credential.DonorId);
        Fill(password, credential.Password);

        // 入力値の読み戻し確認（パスワードは長さだけ）
        if (idInput.GetDomProperty("value") != credential.DonorId)
        {
            throw new InvalidOperationException("ID が正しく入力できませんでした。");
        }
        if ((password.GetDomProperty("value") ?? string.Empty).Length != credential.Password.Length)
        {
            throw new InvalidOperationException("パスワードが正しく入力できませんでした。");
        }

        guard.SafeClick(button);

        return WaitForResult(password);
    }

    private IWebElement? FindIdInput(IWebElement form)
    {
        return form.FindElements(By.CssSelector(_sel.IdInputPreferred)).FirstOrDefault(e => e.Displayed)
            ?? form.FindElements(By.CssSelector(_sel.IdInputFallback)).FirstOrDefault(e => e.Displayed);
    }

    private IWebElement? FindLoginButton(IWebElement form)
    {
        return form.FindElements(By.CssSelector("a, button, input[type='submit'], input[type='button']"))
            .FirstOrDefault(e => e.Displayed && SubmitGuard.GetLabel(e) == _sel.LoginButtonText);
    }

    private static void Fill(IWebElement input, string value)
    {
        input.Clear();
        input.SendKeys(value);
    }

    private LoginResult WaitForResult(IWebElement oldPasswordInput)
    {
        // 「ログイン画面から離れた」か「同じ画面が再描画された（= エラー表示の可能性）」まで待つ
        var wait = new WebDriverWait(driver, Timeout);
        try
        {
            wait.Until(d => !IsOnLoginPage() || IsStale(oldPasswordInput));
        }
        catch (WebDriverTimeoutException)
        {
            return new LoginResult(LoginStatus.Unknown, driver.Url, ["ログイン後の画面遷移を確認できませんでした。ブラウザの画面を確認してください。"]);
        }

        WaitForDocumentReady();

        if (!IsOnLoginPage())
        {
            return new LoginResult(LoginStatus.Success, driver.Url, []);
        }

        var messages = CollectErrorMessages();
        return messages.Count > 0
            ? new LoginResult(LoginStatus.Failed, driver.Url, messages)
            : new LoginResult(LoginStatus.Unknown, driver.Url, ["ログイン画面のままです。ブラウザの画面を確認してください。"]);
    }

    private bool IsOnLoginPage()
    {
        if (!Uri.TryCreate(driver.Url, UriKind.Absolute, out var uri))
        {
            return true;
        }
        return uri.AbsolutePath.StartsWith(_sel.LoginPathFragment, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStale(IWebElement element)
    {
        try
        {
            _ = element.Enabled;
            return false;
        }
        catch (StaleElementReferenceException)
        {
            return true;
        }
    }

    private void WaitForDocumentReady()
    {
        try
        {
            new WebDriverWait(driver, Timeout).Until(d =>
                ((IJavaScriptExecutor)d).ExecuteScript("return document.readyState") as string == "complete");
        }
        catch (WebDriverTimeoutException)
        {
            // 判定は続ける
        }
    }

    /// <summary>エラーらしき表示を拾う。画面の正確なクラス名は不明なので広めに見る。</summary>
    private List<string> CollectErrorMessages()
    {
        const string selector =
            "[role='alert'], [class*='error'], [class*='Error'], [class*='message'], [class*='Message'], .messageText";
        return driver.FindElements(By.CssSelector(selector))
            .Where(e => { try { return e.Displayed; } catch (StaleElementReferenceException) { return false; } })
            .Select(e => e.Text.Trim())
            .Where(t => t.Length is > 0 and < 300)
            .Distinct()
            .Take(5)
            .ToList();
    }
}
