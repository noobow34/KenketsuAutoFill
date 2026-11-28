using System.Text;
using System.Text.RegularExpressions;

namespace KenketsuAutoFill;

/// <summary>
/// 本番画面を保存した HTML（PageCapture）から、テスト用の模擬サイトを作る。
/// - 問診 7 ページ: 「入力前」の HTML を使い、外部スクリプト・CSS・送信用の隠し値を除き、日付と長い数字を置き換える
/// - マイページと確認画面: 個人情報（献血者コード・回答内容）を含むため、保存した HTML は使わず tests/mock-assets の模擬画面を使う
/// - 画面の動き（「次へ」の有効化と遷移、「確認」の検知）は mock.js で再現する
/// </summary>
public static partial class MockSite
{
    /// <summary>(保存ファイル名に含まれるタイトル, 模擬サイトのファイル名)</summary>
    private static readonly (string Title, string File)[] Pages =
    [
        ("献血の同意-入力前", "01.html"),
        ("質問事項の回答に関して-入力前", "02.html"),
        ("食事と睡眠-入力前", "03.html"),
        ("回答1ページ目-入力前", "04.html"),
        ("回答2ページ目-入力前", "05.html"),
        ("回答3ページ目-入力前", "06.html"),
        ("回答4ページ目-入力前", "07.html"),
    ];

    public static void Build(string captureDir, string assetsDir, string outDir)
    {
        Directory.CreateDirectory(outDir);
        for (var i = 0; i < Pages.Length; i++)
        {
            var (title, file) = Pages[i];
            var source = Directory.GetFiles(captureDir, $"*-{title}.html").FirstOrDefault()
                ?? throw new FileNotFoundException($"保存した HTML が見つかりません: *-{title}.html（{captureDir}）");
            var next = i + 1 < Pages.Length ? Pages[i + 1].File : "08-confirm.html";
            var html = Sanitize(File.ReadAllText(source, Encoding.UTF8), next);
            File.WriteAllText(Path.Combine(outDir, file), html, new UTF8Encoding(false));
            Console.WriteLine($"  {file} ← {Path.GetFileName(source)}");
        }

        foreach (var asset in new[] { "mock.js", "00-mypage.html", "08-confirm.html", "submitted.html" })
        {
            File.Copy(Path.Combine(assetsDir, asset), Path.Combine(outDir, asset), overwrite: true);
        }

        // 国・地域の選択ウィンドウを本番のスクリプトのまま動かすためのライブラリ（jQuery 3.6.0 / Modaal 0.4.4、MIT）
        var vendorOut = Path.Combine(outDir, "vendor");
        Directory.CreateDirectory(vendorOut);
        foreach (var file in Directory.GetFiles(Path.Combine(assetsDir, "vendor")))
        {
            File.Copy(file, Path.Combine(vendorOut, Path.GetFileName(file)), overwrite: true);
        }

        // 2 回目以降の献血者（前回 15 で渡航歴あり）を再現した 2 ページ目。前回の国があらかじめ並んだ状態でウィンドウが開く
        var page2 = File.ReadAllText(Path.Combine(outDir, "05.html"), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "05-repeat.html"), MakeRepeatDonorVariant(page2), new UTF8Encoding(false));
        Console.WriteLine("  05-repeat.html ← 05.html（前回 15 で「タイ 00年02ヵ月00日」と答えた想定）");
        File.WriteAllText(Path.Combine(outDir, "README.txt"),
            "テスト用の模擬サイト（本番画面を保存した HTML を加工したもの）。\r\n" +
            "日本赤十字社のサイトの HTML を含むため、公開リポジトリには含めないこと。\r\n", new UTF8Encoding(false));
    }

    private static string Sanitize(string html, string next)
    {
        html = CaptureComment().Replace(html, "");
        html = ExternalScript().Replace(html, "");
        html = TrackingScript().Replace(html, "");
        html = LinkTag().Replace(html, "");
        html = IFrame().Replace(html, "");
        html = NoScript().Replace(html, "");
        html = HiddenValue1().Replace(html, "$1$2");
        html = HiddenValue2().Replace(html, "$1$2");
        html = PrefilledAnswer().Replace(html, "if(''$1"); // 前回の回答などサーバーが埋め込んだ値を消す
        html = PrefilledKiato().Replace(html, "\"\"$1");      // 前回・今回の渡航歴の有無
        html = PrefilledHistory().Replace(html, "$1(\"\")");   // 前回・今回の渡航先と期間
        html = JapaneseDate().Replace(html, "2000年01月01日");
        html = LongDigits().Replace(html, m => new string('0', m.Length));
        html = html.Replace("is-disabled", ""); // 「次へ」の有効・無効は mock.js が決める

        // 本番のページ内スクリプトより先に jQuery と Modaal を読み込む
        var vendor = "<link rel=\"stylesheet\" href=\"vendor/modaal.min.css\">\n" +
                     "<script src=\"vendor/jquery-3.6.0.min.js\"></script>\n<script src=\"vendor/modaal.min.js\"></script>\n";
        var head = HeadOpen().Match(html);
        html = head.Success ? html.Insert(head.Index + head.Length, "\n" + vendor) : vendor + html;

        var inject = $"<script>window.MOCK_NEXT = \"{next}\";</script>\n<script src=\"mock.js\"></script>\n";
        var end = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return end >= 0 ? html.Insert(end, inject) : html + inject;
    }

    /// <summary>前回 15 で渡航歴「はい」（タイに 2ヵ月）と答えた人の 2 ページ目にする。</summary>
    private static string MakeRepeatDonorVariant(string html)
    {
        const string marker = "isLastQ15Kiato = \"\" === 'はい';";
        var i = html.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0)
        {
            throw new InvalidOperationException("2 ページ目に前回の渡航歴（15）の埋め込みが見つかりません。");
        }
        html = html.Remove(i, marker.Length).Insert(i, "isLastQ15Kiato = true;");
        const string name = "countryNames.push(\"\")";
        var n = html.IndexOf(name, i, StringComparison.Ordinal);
        html = html.Remove(n, name.Length).Insert(n, "countryNames.push(\"タイ\")");
        const string stay = "lengthOfStays.push(\"\")";
        var s = html.IndexOf(stay, i, StringComparison.Ordinal);
        return html.Remove(s, stay.Length).Insert(s, "lengthOfStays.push(\"000200\")");
    }

    [GeneratedRegex(@"<head\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HeadOpen();

    [GeneratedRegex(@"""(?:[^""]{1,20})""(\s*(?:===|!==)\s*'(?:はい)?')")]
    private static partial Regex PrefilledKiato();

    [GeneratedRegex(@"\b(countryNames\.push|lengthOfStays\.push)\(""[^""]*""\)")]
    private static partial Regex PrefilledHistory();

    [GeneratedRegex(@"^<!--\s*captured.*?-->\s*", RegexOptions.Singleline)]
    private static partial Regex CaptureComment();

    [GeneratedRegex(@"<script\b[^>]*\bsrc\s*=[^>]*>\s*</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ExternalScript();

    [GeneratedRegex(@"<script\b[^>]*>(?:(?!</script>).)*?(googletagmanager|gtag\(|dataLayer)(?:(?!</script>).)*</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TrackingScript();

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"<iframe\b.*?</iframe>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex IFrame();

    [GeneratedRegex(@"<noscript\b.*?</noscript>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex NoScript();

    [GeneratedRegex(@"(<input\b[^>]*\btype=""hidden""[^>]*\bvalue="")[^""]*("")", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenValue1();

    [GeneratedRegex(@"(<input\b[^>]*\bvalue="")[^""]*(""[^>]*\btype=""hidden"")", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenValue2();

    [GeneratedRegex(@"if\('(?:はい|いいえ|不明|true|false|[^']{1,20})'(\s*==)")]
    private static partial Regex PrefilledAnswer();

    [GeneratedRegex(@"\d{4}年\d{1,2}月\d{1,2}日")]
    private static partial Regex JapaneseDate();

    [GeneratedRegex(@"\d{8,}")]
    private static partial Regex LongDigits();
}
