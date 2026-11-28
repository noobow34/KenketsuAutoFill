using System.Text;
using System.Text.RegularExpressions;
using OpenQA.Selenium;

namespace KenketsuAutoFill.Automation;

/// <summary>
/// テスト用に、問診の各画面の HTML を入力前の状態で保存する。
/// 保存先はこの PC のローカルのみ（%LOCALAPPDATA%\KenketsuAutoFill\captures\日時\）。
/// 画面には氏名や回答などの個人情報が含まれ得るので、共有・公開する前に必ず匿名化すること。
/// </summary>
public sealed partial class PageCapture
{
    private readonly string _dir;
    private int _count;

    public PageCapture()
    {
        _dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "KenketsuAutoFill", "captures", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
    }

    public string Directory => _dir;

    /// <summary>今の画面を保存する。失敗しても自動入力は止めない。保存したパスを返す。</summary>
    public string? Save(IWebDriver driver, string label)
    {
        try
        {
            System.IO.Directory.CreateDirectory(_dir);
            _count++;
            var name = $"{_count:00}-{SafeName().Replace(label, "_")}.html";
            var path = Path.Combine(_dir, name);

            // PageSource は読み込み時の HTML ではなく、今の DOM（表示状態を含む）
            var html = ((IJavaScriptExecutor)driver).ExecuteScript("return document.documentElement.outerHTML;") as string
                ?? driver.PageSource;
            var uri = new Uri(driver.Url);
            var header = $"<!-- captured {DateTime.Now:yyyy-MM-dd HH:mm:ss} path={uri.AbsolutePath} title={driver.Title} -->\n";
            File.WriteAllText(path, header + "<!DOCTYPE html>\n" + html, Encoding.UTF8);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [GeneratedRegex(@"[\\/:*?""<>|\s]+")]
    private static partial Regex SafeName();
}
