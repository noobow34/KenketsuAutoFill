using System.Text.RegularExpressions;
using KenketsuAutoFill.Answers;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace KenketsuAutoFill.Automation;

/// <summary>当日 GUI で決める値。</summary>
public sealed record RuntimeAnswers(int MealHour, int SleepHours);

public enum RunStatus
{
    /// <summary>「入力内容確認」画面に到達して停止した（正常）。</summary>
    ReachedConfirmation,

    /// <summary>当日ではない（「献血当日より前の問診」）。</summary>
    NotToday,
}

public sealed record RunResult(RunStatus Status, string PageTitle);

public sealed class QuestionnaireException(string message) : Exception(message);

/// <summary>
/// 事前問診の各ページを設定画面で保存した回答で埋め、「次へ」で進み、「入力内容確認」で止まる。
/// 「確認」（最終送信）は押さない。
/// ページの判定は URL ではなくタイトルで行う（同じ URL で別ページになることがあるため）。
/// </summary>
public sealed partial class QuestionnaireRunner(
    IWebDriver driver, AppSettings settings, SubmitGuard guard, AnswerSet answers, RuntimeAnswers runtime, Action<string>? log)
{
    private const string ConfirmTitle = "入力内容確認";
    private const string NextLabel = "次へ";
    private static readonly ClickPermission NextPermission = new([NextLabel]);

    private TimeSpan Timeout => TimeSpan.FromSeconds(settings.TimeoutSeconds);

    /// <summary>テスト用に各画面の HTML を保存する（入力前・入力後）。null なら保存しない。</summary>
    public PageCapture? Capture { get; init; }

    /// <summary>このクラスが扱う問診の画面か（途中から再開できるかの判定用）。</summary>
    public static bool IsQuestionnaireTitle(string? title)
    {
        title = title?.Trim() ?? "";
        return title is "献血の同意" or "質問事項の回答に関して" or "食事と睡眠" or ConfirmTitle
               || AnswerPageTitle().IsMatch(title);
    }

    public RunResult Run()
    {
        for (var step = 0; step < 15; step++)
        {
            WaitForDocumentReady();
            var title = driver.Title.Trim();

            if (title == ConfirmTitle)
            {
                Capture?.Save(driver, title);
                ScrollToConfirmButton();
                return new RunResult(RunStatus.ReachedConfirmation, title);
            }
            if (title.Contains("当日より前", StringComparison.Ordinal))
            {
                return new RunResult(RunStatus.NotToday, title);
            }

            log?.Invoke($"「{title}」を入力しています...");
            Capture?.Save(driver, title + "-入力前");
            try
            {
                FillPage(title);
            }
            catch
            {
                Capture?.Save(driver, title + "-停止時");
                throw;
            }
            Capture?.Save(driver, title + "-入力後");

            ClickNext(title);
        }
        throw new QuestionnaireException("ページ数が想定より多いため停止しました。");
    }

    private void FillPage(string title)
    {
            switch (title)
            {
                case "献血の同意":
                    FillConsent();
                    break;
                case "質問事項の回答に関して":
                    FillNoticeCheck();
                    break;
                case "食事と睡眠":
                    FillMealAndSleep();
                    break;
                default:
                    if (AnswerPageTitle().IsMatch(title))
                    {
                        FillAnswerPage(title);
                        break;
                    }
                    throw new QuestionnaireException($"想定していない画面です（{title}）。ここで停止します。");
            }
    }

    // ------------------------------------------------------------------
    // ページごとの入力
    // ------------------------------------------------------------------

    private void FillConsent()
    {
        // 同じ id が 2 つずつ付いているので、ページ上の順番（1つ目=同意1、2つ目=同意2）で対応付ける
        var groups = VisibleRadioGroups(driver.FindElement(By.TagName("body")));
        if (groups.Count != 2)
        {
            throw new QuestionnaireException($"「献血の同意」の項目数が想定（2）と違います（{groups.Count}）。");
        }
        string[] keys = ["同意1", "同意2"];
        for (var i = 0; i < 2; i++)
        {
            var row = Require("献血の同意", keys[i]);
            ChooseRadio(groups[i].Radios, row);
            Report(row);
        }
    }

    private void FillNoticeCheck()
    {
        var row = Require("質問事項の回答に関して", "確認");
        var box = driver.FindElements(By.CssSelector("input[type='checkbox']")).FirstOrDefault(IsVisible)
            ?? throw new QuestionnaireException("「注意事項に関して全て確認しました。」のチェック欄が見つかりません。");
        SetChecked(box, row.Answer == "チェックする");
        Report(row);
    }

    private void FillMealAndSleep()
    {
        SetSelect(FindSelectBySuffix("so01"), runtime.MealHour.ToString());
        SetSelect(FindSelectBySuffix("so02"), runtime.SleepHours.ToString());
        log?.Invoke($"    献血前に食事をとった時刻 → {runtime.MealHour}時頃");
        log?.Invoke($"    直近の睡眠時間 → 約{runtime.SleepHours}時間");
    }

    /// <summary>
    /// 「入力内容確認」画面で、利用者がすぐ押せるよう「確認」（最終送信）ボタンまでスクロールする。
    /// スクロールするだけで、押さない。
    /// </summary>
    private void ScrollToConfirmButton()
    {
        try
        {
            var confirm = driver.FindElements(By.CssSelector("a, button, input[type='submit']"))
                .FirstOrDefault(e => IsVisible(e) && SubmitGuard.GetLabel(e) == "確認");
            if (confirm is not null)
            {
                ScrollIntoView(confirm);
            }
        }
        catch (WebDriverException)
        {
            // スクロールできなくても停止状態としては問題ない
        }
    }

    /// <summary>入力した回答を状況欄に出す。</summary>
    private void Report(AnswerRow row) => log?.Invoke("    " + row.Describe());

    private void FillAnswerPage(string page)
    {
        var body = driver.FindElement(By.TagName("body"));
        var handled = new HashSet<string>();

        // 「はい」で質問が増えることがあるので、新しく表示された質問が無くなるまで繰り返す
        for (var round = 0; round < 6; round++)
        {
            var pending = VisibleRadioGroups(body).Where(g => !handled.Contains(g.Name)).ToList();
            var pendingDates = VisibleDateRows(body).Where(r => !handled.Contains(r.Key)).ToList();
            if (pending.Count == 0 && pendingDates.Count == 0)
            {
                return;
            }

            foreach (var g in pending)
            {
                var row = MatchRow(page, g.Row);
                ChooseRadio(g.Radios, row);
                handled.Add(g.Name);
                Thread.Sleep(300); // 追加の質問・詳細欄の表示を待つ

                if (row.Answer == "はい" && row.Details.Count > 0)
                {
                    FillDetails(g.Row, row);
                }
                if (row.Answer == "はい" && row.CountrySpec is not null)
                {
                    FillCountries(row);
                }
                Report(row);
            }

            foreach (var d in pendingDates)
            {
                var row = MatchRow(page, d.Row);
                FillDate(d.Row, row);
                Report(row);
                handled.Add(d.Key);
            }
        }
    }

    private AnswerRow MatchRow(string page, IWebElement tr)
    {
        var raw = tr.Text;
        var normalized = AnswerSet.Normalize(raw);
        var m = QuestionNumber().Match(raw);

        AnswerRow? row;
        string label;
        if (m.Success)
        {
            label = $"{page} の質問 {m.Groups[1].Value}";
            row = answers.Find(page, m.Groups[1].Value);
        }
        else
        {
            label = $"{page} の番号のない質問";
            row = answers.FindUnnumbered(page, normalized);
        }

        if (row is null)
        {
            throw new QuestionnaireException($"{label} に対応する回答の設定がありません。アプリの対応する質問が古い可能性があります。");
        }
        if (!normalized.Contains(AnswerSet.Normalize(row.Question), StringComparison.Ordinal))
        {
            throw new QuestionnaireException(
                $"{label} の質問文が想定（「{row.Question}」）と一致しません。サイトの質問が変わった可能性があるため停止します。");
        }
        if (row.Answer.Length == 0)
        {
            throw new QuestionnaireException($"{label} が未回答です。「回答を設定する」で回答してください。");
        }
        return row;
    }

    private void FillDetails(IWebElement tr, AnswerRow row)
    {
        // 親（「服薬」など）を押すと子の選択肢が現れるので、1 つ押すたびに表示中の選択肢を取り直す。
        // row.Details は親 → 子の順に並んでいる（AnswerSet で定義順に整列済み）
        foreach (var item in row.Details)
        {
            var boxes = WaitForDetailBoxes(tr, item);
            var want = AnswerSet.Normalize(item);
            // 設定画面の選択肢は問診画面のラベルと完全一致、または先頭一致（長いラベル）で対応付ける
            var box = boxes.FirstOrDefault(b => AnswerSet.Normalize(LabelOf(b)) == want)
                ?? boxes.FirstOrDefault(b => AnswerSet.Normalize(LabelOf(b)).StartsWith(want, StringComparison.Ordinal));
            if (box is null)
            {
                var options = string.Join("、", boxes.Select(LabelOf));
                throw new QuestionnaireException(
                    $"{row.Name} の詳細「{item}」が画面の選択肢にありません。サイトの選択肢が変わった可能性があります。画面の選択肢: {options}");
            }
            SetChecked(box, true);
            Thread.Sleep(200);
        }
    }

    /// <summary>目的の選択肢が表示されるまで少し待ってから、表示中の詳細チェック欄を返す。</summary>
    private static List<IWebElement> WaitForDetailBoxes(IWebElement tr, string item)
    {
        var want = AnswerSet.Normalize(item);
        List<IWebElement> boxes = [];
        for (var i = 0; i < 10; i++)
        {
            boxes = DetailCheckboxes(tr);
            if (boxes.Any(b => AnswerSet.Normalize(LabelOf(b)).StartsWith(want, StringComparison.Ordinal)))
            {
                break;
            }
            Thread.Sleep(200);
        }
        return boxes;
    }

    /// <summary>詳細のチェック欄は同じ行か、次の質問までの後続行にある。</summary>
    private static List<IWebElement> DetailCheckboxes(IWebElement tr)
    {
        var boxes = tr.FindElements(By.CssSelector("input[type='checkbox']")).Where(IsVisible).ToList();
        foreach (var next in tr.FindElements(By.XPath("./following-sibling::tr")))
        {
            if (next.FindElements(By.CssSelector("input[type='radio']")).Count > 0)
            {
                break;
            }
            boxes.AddRange(next.FindElements(By.CssSelector("input[type='checkbox']")).Where(IsVisible));
        }
        return boxes;
    }

    private void FillDate(IWebElement tr, AnswerRow row)
    {
        var m = DateAnswer().Match(AnswerSet.Normalize(row.Answer)); // 全角？や数字を半角にそろえる
        if (!m.Success)
        {
            throw new QuestionnaireException(
                $"{row.Name} の日付「{row.Answer}」が読めません。「回答を設定する」で選び直してください。");
        }

        var year = m.Groups[1].Value[^2..];
        var month = m.Groups[2].Value == "??" ? "??" : int.Parse(m.Groups[2].Value).ToString("00");
        var day = m.Groups[3].Value == "??" ? "??" : int.Parse(m.Groups[3].Value).ToString("00");

        var selects = tr.FindElements(By.TagName("select"));
        IWebElement Pick(string suffix) => selects.FirstOrDefault(s => (s.GetAttribute("name") ?? "").EndsWith(suffix, StringComparison.Ordinal))
            ?? throw new QuestionnaireException($"日付の入力欄（{suffix}）が見つかりません。");

        var yearSelect = Pick("year");
        var yearOptions = new SelectElement(yearSelect).Options.Select(o => o.GetAttribute("value")).ToList();
        if (!yearOptions.Contains(year))
        {
            throw new QuestionnaireException(
                $"心電図検査の日付（{row.Answer}）の年が画面の選択肢にありません（選べる年: {string.Join("、", yearOptions.Where(v => !string.IsNullOrEmpty(v)))}）。" +
                "1年以上前の日付になっていないか、24-2 の回答を見直してください。");
        }

        SetSelect(yearSelect, year);
        SetSelect(Pick("month"), month);
        SetSelect(Pick("days"), day);
    }

    // ------------------------------------------------------------------
    // 画面の部品
    // ------------------------------------------------------------------

    private sealed record RadioGroup(string Name, IReadOnlyList<IWebElement> Radios, IWebElement Row);

    private sealed record DateRow(string Key, IWebElement Row);

    private static List<RadioGroup> VisibleRadioGroups(IWebElement scope)
    {
        return scope.FindElements(By.CssSelector("input[type='radio']"))
            .Where(IsVisible)
            .GroupBy(r => r.GetAttribute("name") ?? "")
            .Select(g => new RadioGroup(g.Key, g.ToList(), RowOf(g.First())))
            .ToList();
    }

    /// <summary>プルダウンのある質問行（24-3 の日付など）。質問番号ごとに 1 つ。</summary>
    private static List<DateRow> VisibleDateRows(IWebElement scope)
    {
        return scope.FindElements(By.TagName("select"))
            .Where(IsVisible)
            .Select(RowOf)
            .Select(tr => (Tr: tr, Num: QuestionNumber().Match(tr.Text) is { Success: true } m ? m.Groups[1].Value : "?"))
            .GroupBy(x => x.Num)
            .Select(g => new DateRow("date:" + g.Key, g.First().Tr))
            .ToList();
    }

    private static IWebElement RowOf(IWebElement e)
    {
        var rows = e.FindElements(By.XPath("./ancestor::tr[1]"));
        return rows.Count > 0 ? rows[0] : e.FindElement(By.XPath("./ancestor::*[3]"));
    }

    private void ChooseRadio(IReadOnlyList<IWebElement> radios, AnswerRow row)
    {
        var want = AnswerSet.Normalize(row.Answer);
        var target = radios.FirstOrDefault(r => AnswerSet.Normalize(LabelOf(r)) == want)
            ?? radios.FirstOrDefault(r => AnswerSet.Normalize(r.GetAttribute("value") ?? "") == want);
        if (target is null)
        {
            var options = string.Join("、", radios.Select(LabelOf));
            throw new QuestionnaireException($"{row.Name} の回答「{row.Answer}」が画面の選択肢にありません（選択肢: {options}）。");
        }
        SetChecked(target, true);
    }

    private static string LabelOf(IWebElement input)
    {
        var label = input.FindElements(By.XPath("./ancestor::label[1]")).FirstOrDefault();
        var text = label?.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            text = input.GetAttribute("value") ?? "";
        }
        return text.Trim();
    }

    /// <summary>ラジオ・チェックボックスの状態を合わせる。見た目用に隠された input でも押せるようラベル→JS の順に試す。</summary>
    private void SetChecked(IWebElement input, bool wanted)
    {
        if (input.Selected == wanted)
        {
            return;
        }

        ScrollIntoView(input);
        var label = input.FindElements(By.XPath("./ancestor::label[1]")).FirstOrDefault();
        try
        {
            (label ?? input).Click();
        }
        catch (WebDriverException)
        {
            ((IJavaScriptExecutor)driver).ExecuteScript("arguments[0].click();", input);
        }

        if (input.Selected != wanted)
        {
            ((IJavaScriptExecutor)driver).ExecuteScript("arguments[0].click();", input);
        }
        if (input.Selected != wanted)
        {
            throw new QuestionnaireException($"「{LabelOf(input)}」を選択できませんでした。");
        }
    }

    private IWebElement FindSelectBySuffix(string suffix) =>
        driver.FindElements(By.TagName("select"))
            .FirstOrDefault(s => (s.GetAttribute("name") ?? "").EndsWith(suffix, StringComparison.Ordinal))
        ?? throw new QuestionnaireException($"入力欄（{suffix}）が見つかりません。");

    private void SetSelect(IWebElement select, string value)
    {
        ScrollIntoView(select);
        try
        {
            new SelectElement(select).SelectByValue(value);
        }
        catch (WebDriverException)
        {
            ((IJavaScriptExecutor)driver).ExecuteScript(
                "arguments[0].value = arguments[1]; arguments[0].dispatchEvent(new Event('change', { bubbles: true }));",
                select, value);
        }

        if (select.GetDomProperty("value") != value)
        {
            throw new QuestionnaireException($"プルダウンに「{value}」を設定できませんでした。");
        }
    }

    private void ClickNext(string title)
    {
        IWebElement? next = null;
        try
        {
            // 未入力があると「次へ」が無効（is-disabled）のまま
            next = new WebDriverWait(driver, TimeSpan.FromSeconds(5)).Until(d =>
                d.FindElements(By.CssSelector("a, button, input[type='submit']"))
                    .FirstOrDefault(e => IsVisible(e) && SubmitGuard.GetLabel(e) == NextLabel
                                         && !(e.GetAttribute("class") ?? "").Contains("is-disabled", StringComparison.Ordinal)));
        }
        catch (WebDriverTimeoutException)
        {
        }

        if (next is null)
        {
            throw new QuestionnaireException($"「{title}」で「次へ」が押せる状態になりません。未入力の項目がないかブラウザで確認してください。");
        }

        guard.SafeClick(next, NextPermission);

        try
        {
            new WebDriverWait(driver, Timeout).Until(d => IsStale(next) || d.Title.Trim() != title);
        }
        catch (WebDriverTimeoutException)
        {
            throw new QuestionnaireException($"「{title}」から次の画面に進みませんでした。ブラウザにエラー表示がないか確認してください。");
        }
    }

    private void ScrollIntoView(IWebElement e) =>
        ((IJavaScriptExecutor)driver).ExecuteScript("arguments[0].scrollIntoView({block: 'center'});", e);

    private void WaitForDocumentReady()
    {
        try
        {
            new WebDriverWait(driver, Timeout).Until(d =>
                ((IJavaScriptExecutor)d).ExecuteScript("return document.readyState") as string == "complete");
        }
        catch (WebDriverTimeoutException)
        {
        }
    }

    private AnswerRow Require(string page, string key)
    {
        var row = answers.Find(page, key)
            ?? throw new QuestionnaireException($"「{page}」の「{key}」の回答の設定がありません。");
        if (row.Answer.Length == 0)
        {
            throw new QuestionnaireException($"「{page}」の「{key}」が未回答です。「回答を設定する」で回答してください。");
        }
        return row;
    }

    private static bool IsVisible(IWebElement e)
    {
        try
        {
            if (e.Displayed)
            {
                return true;
            }
            // 見た目用に input 自体を隠し、ラベルを表示している場合
            var label = e.FindElements(By.XPath("./ancestor::label[1]")).FirstOrDefault();
            return label?.Displayed == true;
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

    [GeneratedRegex(@"^回答\d+ページ目$")]
    private static partial Regex AnswerPageTitle();

    [GeneratedRegex(@"^\s*(\d+(?:-\d+)?)\s")]
    private static partial Regex QuestionNumber();

    [GeneratedRegex(@"^\s*(\d{4}|\d{2})\s*[/／\-年]\s*(\d{1,2}|\?\?|？？)\s*[/／\-月]\s*(\d{1,2}|\?\?|？？)\s*日?\s*$")]
    private static partial Regex DateAnswer();
}
