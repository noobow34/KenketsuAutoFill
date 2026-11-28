using KenketsuAutoFill.Credentials;
using OpenQA.Selenium;

namespace KenketsuAutoFill.Automation;

/// <summary>
/// ブラウザ 1 つ分の操作をまとめる。GUI / CLI から共通で使う。
/// スレッドセーフではないので、同時に複数の操作を呼ばないこと。
/// </summary>
public sealed class BrowserSession(AppSettings settings) : IDisposable
{
    private IWebDriver? _driver;

    public bool IsOpen
    {
        get
        {
            if (_driver is null)
            {
                return false;
            }
            try
            {
                _ = _driver.WindowHandles; // 利用者がブラウザを手で閉じた場合は例外になる
                return true;
            }
            catch (WebDriverException)
            {
                return false;
            }
        }
    }

    public string? CurrentTitle => _driver?.Title;

    /// <summary>テスト用に各画面の HTML を保存する。null なら保存しない。</summary>
    public PageCapture? Capture { get; set; }

    public LoginResult Login(LoginCredential credential, Action<string>? log = null)
    {
        if (!IsOpen)
        {
            Close();
            log?.Invoke("ブラウザを起動しています...");
            _driver = BrowserFactory.Create(settings.Browser);
        }

        log?.Invoke("ログイン画面を開いて入力しています...");
        var guard = new SubmitGuard(settings.SubmitGuard);
        return new LoginPage(_driver!, settings, guard).Login(credential);
    }

    /// <summary>ログイン済みの画面で「事前問診を開始」を押す。問診画面に入ったら何もしない。</summary>
    public StartResult StartQuestionnaire(Action<string>? log = null)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("ブラウザが開いていません。先にログインしてください。");
        }

        log?.Invoke("「事前問診を開始」ボタンを探しています...");
        var guard = new SubmitGuard(settings.SubmitGuard);
        return new QuestionnaireStartPage(_driver!, settings, guard) { Capture = Capture }.Start();
    }

    /// <summary>問診の各ページを入力し、「入力内容確認」画面で止まる。最終送信はしない。</summary>
    public RunResult FillQuestionnaire(Answers.AnswerSet answers, RuntimeAnswers runtime, Action<string>? log = null)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("ブラウザが開いていません。先にログインしてください。");
        }

        var guard = new SubmitGuard(settings.SubmitGuard);
        return new QuestionnaireRunner(_driver!, settings, guard, answers, runtime, log) { Capture = Capture }.Run();
    }

    public void Close()
    {
        try
        {
            _driver?.Quit();
        }
        catch (WebDriverException)
        {
            // すでに閉じられている
        }
        finally
        {
            _driver?.Dispose();
            _driver = null;
        }
    }

    public void Dispose() => Close();
}
