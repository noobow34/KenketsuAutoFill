using OpenQA.Selenium;
using OpenQA.Selenium.Chrome;
using OpenQA.Selenium.Chromium;
using OpenQA.Selenium.Edge;

namespace KenketsuAutoFill.Automation;

public static class BrowserFactory
{
    /// <summary>
    /// ブラウザを起動する。プロファイルは Selenium が作る一時プロファイルで、
    /// 普段使いのブラウザの Cookie・保存パスワードには触れない。
    /// 最後の送信を人間が行うため、本番ではヘッドレスにしない（headless は模擬サイトのテスト専用）。
    /// </summary>
    public static IWebDriver Create(string browser, bool headless = false)
    {
        // ドライバーは Selenium Manager が自動で取得する
        return browser.Trim().ToLowerInvariant() switch
        {
            "edge" => new EdgeDriver(Configure(new EdgeOptions(), headless)),
            "chrome" => new ChromeDriver(Configure(new ChromeOptions(), headless)),
            _ => throw new ArgumentException($"未対応のブラウザです: {browser}（chrome / edge）"),
        };
    }

    private static T Configure<T>(T options, bool headless) where T : ChromiumOptions
    {
        options.AddArgument("--lang=ja");
        if (headless)
        {
            options.AddArgument("--headless=new");
            options.AddArgument("--window-size=1280,2000");
        }
        // ブラウザ自身の「パスワードを保存しますか？」を出さない
        options.AddUserProfilePreference("credentials_enable_service", false);
        options.AddUserProfilePreference("profile.password_manager_enabled", false);
        return options;
    }
}
