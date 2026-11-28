using KenketsuAutoFill.Answers;
using KenketsuAutoFill.Automation;
using OpenQA.Selenium;

namespace KenketsuAutoFill;

/// <summary>
/// 模擬サイトの作成とテスト（本番に送信せずに何度でも試すため）。
///   mock-build [保存フォルダ]   … 保存した本番画面の HTML から tests/mock-site を作る（省略時は最新の保存）
///   mock-test [--saved] [--headed]
///       … 組み込みのテスト回答（または --saved で保存済みの回答）で模擬サイトを最後まで入力し、
///         「入力内容確認」で止まること・「確認」を押さないことを確かめる
/// </summary>
public static class MockCommands
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "KenketsuAutoFill.slnx")))
            {
                return dir.FullName;
            }
        }
        throw new InvalidOperationException("リポジトリのフォルダが見つかりません。");
    }

    private static string SiteDir => Path.Combine(RepoRoot(), "tests", "mock-site");

    public static int Build(string[] args)
    {
        var captureDir = args.Skip(1).FirstOrDefault(a => !a.StartsWith("--"));
        if (captureDir is null)
        {
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KenketsuAutoFill", "captures");
            captureDir = Directory.Exists(root) ? Directory.GetDirectories(root).OrderBy(d => d).LastOrDefault() : null;
            if (captureDir is null)
            {
                Console.WriteLine("保存した画面がありません。GUI で「テスト用に各画面の HTML を保存する」を有効にして実行してください。");
                return 1;
            }
        }

        Console.WriteLine($"保存した画面: {captureDir}");
        MockSite.Build(captureDir, Path.Combine(RepoRoot(), "tests", "mock-assets"), SiteDir);
        Console.WriteLine($"模擬サイトを作成しました: {SiteDir}");
        return 0;
    }

    public static int Test(string[] args, AppSettings settings)
    {
        var start = Path.Combine(SiteDir, "00-mypage.html");
        if (!File.Exists(start))
        {
            Console.WriteLine("模擬サイトがありません。先に mock-build を実行してください。");
            return 1;
        }

        var scenarios = new List<(string Name, AnswerData Data)>();
        if (args.Contains("--saved"))
        {
            var saved = (OperatingSystem.IsWindows() ? AnswerStore.Load() : null) ?? throw new InvalidOperationException("保存した回答がありません。");
            scenarios.Add(("保存済みの回答", saved));
        }
        else
        {
            scenarios.Add(("ほぼ「いいえ」", MostlyNo()));
            scenarios.Add(("「はい」で詳細・追加質問が出る", ManyYes()));
        }

        var headless = !args.Contains("--headed");
        var failed = 0;
        foreach (var (name, data) in scenarios)
        {
            Console.WriteLine($"\n=== {name} ===");
            failed += RunScenario(settings, start, data, headless) ? 0 : 1;
        }

        if (!args.Contains("--saved"))
        {
            var repeat = Path.Combine(SiteDir, "05-repeat.html");
            Console.WriteLine("\n=== 2回目以降の献血者: 前回の国（タイ 2ヵ月）と同じ ===");
            failed += RunScenario(settings, repeat, RepeatDonor(Stay("タイ", 0, 2, 0)), headless, fromQuestionnaire: true) ? 0 : 1;
            Console.WriteLine("\n=== 2回目以降の献血者: 前回と違う国（ベトナム 10日）→ 前回分を削除して入れ直す ===");
            failed += RunScenario(settings, repeat, RepeatDonor(Stay("ベトナム", 0, 0, 10)), headless, fromQuestionnaire: true) ? 0 : 1;

            // 模擬サイトが何でも通してしまわないことの確認: 詳細を選ばずに「はい」→「次へ」が押せずに止まるはず
            Console.WriteLine("\n=== 止まるべきケース（3 が「はい」なのに詳細なし） ===");
            var bad = MostlyNo();
            Set(bad, "回答1ページ目", "3", "はい");
            var stopped = !RunScenario(settings, start, bad, headless, quiet: true);
            Console.WriteLine(stopped ? "  ✔ 期待どおり途中で止まりました" : "  ✘ 止まらずに最後まで進みました");
            failed += stopped ? 0 : 1;
        }

        Console.WriteLine(failed == 0 ? "\nすべて成功しました。" : $"\n{failed} 件失敗しました。");
        return failed == 0 ? 0 : 1;
    }

    private static bool RunScenario(AppSettings settings, string start, AnswerData data, bool headless, bool quiet = false,
        bool fromQuestionnaire = false)
    {
        using var driver = BrowserFactory.Create(settings.Browser, headless);
        try
        {
            driver.Navigate().GoToUrl(new Uri(start).AbsoluteUri);
            var guard = new SubmitGuard(settings.SubmitGuard);

            if (!fromQuestionnaire)
            {
                var startResult = new QuestionnaireStartPage(driver, settings, guard).Start();
                Check(startResult.Status == StartStatus.Started, $"開始ボタン: {startResult.Status}（{startResult.ClickedLabel}）");
            }

            var problems = data.CountryProblems();
            Check(problems.Count == 0, "テスト回答の国・地域に不備がないこと" + string.Concat(problems.Select(p => $" {p.Question.Key}:{p.Reason}")));

            var run = new QuestionnaireRunner(driver, settings, guard, new AnswerSet(data),
                new RuntimeAnswers(data.MealHourDefault ?? 7, data.SleepHoursDefault ?? 7), msg => Console.WriteLine("  " + msg)).Run();
            Check(run.Status == RunStatus.ReachedConfirmation, $"結果: {run.Status}（{run.PageTitle}）");
            Check(driver.Title == "入力内容確認", $"止まった画面: {driver.Title}");

            // 確認画面の「確認」を SubmitGuard 経由で押そうとしても止まること
            var confirm = driver.FindElements(By.CssSelector("a")).First(a => SubmitGuard.GetLabel(a) == "確認");
            var inView = (bool)((IJavaScriptExecutor)driver).ExecuteScript(
                "var r = arguments[0].getBoundingClientRect(); return r.top >= 0 && r.bottom <= window.innerHeight;", confirm)!;
            Check(inView, "「確認」ボタンまでスクロールされていること");
            var blocked = false;
            try
            {
                guard.SafeClick(confirm, new ClickPermission(["確認"]));
            }
            catch (SubmitBlockedException)
            {
                blocked = true;
            }
            Check(blocked, "「確認」（最終送信）は許可設定があっても押せないこと");
            Check(!driver.Url.EndsWith("submitted.html", StringComparison.Ordinal), "最終送信されていないこと");
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"  {(quiet ? "・" : "✘ 失敗:")} {ex.Message}");
            Console.WriteLine($"    止まった画面: {driver.Title}");
            return false;
        }
    }

    private static void Check(bool ok, string what)
    {
        if (!ok)
        {
            throw new Exception(what);
        }
        Console.WriteLine($"  ✔ {what}");
    }

    // ------------------------------------------------------------------
    // 組み込みのテスト回答
    // ------------------------------------------------------------------

    private static AnswerData Base()
    {
        var d = new AnswerData { MealHourDefault = 7, SleepHoursDefault = 6 };
        foreach (var q in QuestionCatalog.All)
        {
            d.Entries[q.Id] = new AnswerEntry
            {
                Answer = q.Kind switch
                {
                    QuestionKind.Check => "チェックする",
                    QuestionKind.Date => "",
                    _ => q.Choices[0] == "同意します" ? "同意します" : "いいえ",
                },
            };
        }
        return d;
    }

    private static void Set(AnswerData d, string page, string key, string answer, params string[] details) =>
        d.Entries[$"{page}|{key}"] = new AnswerEntry { Answer = answer, Details = [.. details] };

    private static CountryStay Stay(string country, int years = 0, int months = 0, int days = 0) =>
        new() { Country = country, Years = years, Months = months, Days = days };

    private static void SetCountries(AnswerData d, string key, params CountryStay[] stays) =>
        d.Entries[$"回答2ページ目|{key}"] = new AnswerEntry { Answer = "はい", Countries = [.. stays] };

    /// <summary>海外経験「はい」で 15 だけ「はい」（国を指定）。前回の国が並んだ 2 ページ目の確認用。</summary>
    private static AnswerData RepeatDonor(params CountryStay[] q15)
    {
        var d = MostlyNo();
        Set(d, "回答2ページ目", QuestionCatalog.UnnumberedKey, "はい");
        foreach (var k in new[] { "14", "16", "17", "18" })
        {
            Set(d, "回答2ページ目", k, "いいえ");
        }
        SetCountries(d, "15", q15);
        return d;
    }

    private static AnswerData MostlyNo()
    {
        var d = Base();
        Set(d, "回答1ページ目", "1", "はい");
        return d;
    }

    private static AnswerData ManyYes()
    {
        var d = MostlyNo();
        Set(d, "回答1ページ目", "3", "はい", "服薬", "注射", "かぜ薬", "解熱鎮痛剤");
        Set(d, "回答1ページ目", "7", "はい", "はしか", "狂犬病");
        Set(d, "回答2ページ目", "8", "はい", "1ヵ月以内－発熱を伴う下痢");
        Set(d, "回答2ページ目", "10", "はい", "③肝炎ウイルスの持続感染者（キャリア）と性的接触等親密な接触があった。");
        Set(d, "回答2ページ目", QuestionCatalog.UnnumberedKey, "はい");
        foreach (var k in new[] { "14", "16", "17" })
        {
            Set(d, "回答2ページ目", k, "いいえ");
        }
        SetCountries(d, "15", Stay("タイ", 0, 2, 0), Stay("インド", 0, 0, 10));
        SetCountries(d, "16", Stay("ネパール", 1, 3, 0));
        SetCountries(d, "18", Stay("英国"), Stay("フランス"));
        Set(d, "回答3ページ目", "21", "はい", "輸血");
        Set(d, "回答4ページ目", "24-2", "はい");
        Set(d, "回答4ページ目", "24-3", $"{DateTime.Today.Year}/07/??");
        return d;
    }
}
