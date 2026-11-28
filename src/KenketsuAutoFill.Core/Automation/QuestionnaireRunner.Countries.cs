using KenketsuAutoFill.Answers;
using OpenQA.Selenium;
using OpenQA.Selenium.Support.UI;

namespace KenketsuAutoFill.Automation;

/// <summary>
/// 質問 15・16・18 の「国、地域の選択」ウィンドウ（Modaal）の入力。
/// 本番の流れ: 「はい」→ ウィンドウが開く → 国を選ぶ・期間を入れる →「追加する」→（2件目以降は「新しい国を追加」から）→「決定」
/// 2回目以降の献血者は前回の国が並んだ状態で開くので、設定と違えば「削除」してから追加し直す。
/// </summary>
public sealed partial class QuestionnaireRunner
{
    private static readonly ClickPermission CountryPermission = new(["追加する", "新しい国を追加", "決定", "削除"]);

    private void FillCountries(AnswerRow row)
    {
        var spec = row.CountrySpec!;
        var modal = WaitForCountryModal(spec.QuestionNumber);

        var wanted = row.Countries;
        var existing = CountryRows(modal);
        if (existing.Count > 0)
        {
            if (SameCountries(existing, wanted, spec.HasDuration))
            {
                log?.Invoke($"    {spec.QuestionNumber}: 前回の国・地域が設定と同じなので、そのまま使います");
            }
            else
            {
                log?.Invoke($"    {spec.QuestionNumber}: 前回の国・地域（{string.Join("、", existing.Select(e => e.Name))}）を削除して入れ直します");
                foreach (var e in existing)
                {
                    DeleteCountryRow(modal, e.Number);
                }
                existing = [];
            }
        }

        if (existing.Count == 0)
        {
            foreach (var c in wanted)
            {
                AddCountry(modal, spec, c);
            }
        }

        var decide = WaitClickable(modal, "desideBtn", "決定");
        guard.SafeClick(decide, CountryPermission);
        if (!WaitUntil(() => !IsCountryModalOpen()))
        {
            throw new QuestionnaireException($"{spec.QuestionNumber} の国・地域の選択ウィンドウが閉じません。ブラウザを確認してください。");
        }

        // 本番はこの値をサーバーに送る（例: 「タイ（2ヵ月）」）
        var result = driver.FindElements(By.CssSelector($"input[id$='Q{spec.QuestionNumber}result']")).FirstOrDefault();
        if (result is not null && string.IsNullOrEmpty(result.GetDomProperty("value")))
        {
            throw new QuestionnaireException($"{spec.QuestionNumber} の国・地域が画面に反映されていません。ブラウザを確認してください。");
        }
    }

    private void AddCountry(IWebElement modal, CountrySpec spec, CountryStay c)
    {
        var before = CountryRows(modal).Count;

        // 1件目は国の選択欄が最初から出ている。2件目以降は「新しい国を追加」で出す
        var select = modal.FindElements(By.CssSelector($"select[id$='select-country-q{spec.QuestionNumber}']")).FirstOrDefault()
            ?? throw new QuestionnaireException($"{spec.QuestionNumber} の国・地域の選択欄が見つかりません。");
        if (!IsVisible(select))
        {
            guard.SafeClick(WaitClickable(modal, "addMoreBtn", "新しい国を追加"), CountryPermission);
            if (!WaitUntil(() => IsVisible(select)))
            {
                throw new QuestionnaireException($"{spec.QuestionNumber} の国・地域の選択欄が表示されません。");
            }
        }

        var options = new SelectElement(select).Options.Select(o => o.GetAttribute("value")).ToList();
        if (!options.Contains(c.Country))
        {
            throw new QuestionnaireException($"国・地域「{c.Country}」が画面の選択肢にありません。サイトの選択肢が変わった可能性があります。");
        }
        SetSelect(select, c.Country);

        if (spec.HasDuration)
        {
            SetStayInput(modal, "year", c.Years);
            SetStayInput(modal, "month", c.Months);
            SetStayInput(modal, "day", c.Days);
        }

        guard.SafeClick(WaitClickable(modal, "addBtn", "追加する"), CountryPermission);
        if (!WaitUntil(() => CountryRows(modal).Count == before + 1))
        {
            throw new QuestionnaireException($"国・地域「{c.Country}」を追加できませんでした。");
        }
    }

    /// <summary>滞在期間の入力欄（2 桁）。本番は onchange で「追加する」の有効・無効が切り替わる。</summary>
    private void SetStayInput(IWebElement modal, string id, int value)
    {
        var input = modal.FindElement(By.Id(id));
        var text = value.ToString("00");
        input.Clear();
        input.SendKeys(text);
        ((IJavaScriptExecutor)driver).ExecuteScript(
            "arguments[0].value = arguments[1]; arguments[0].dispatchEvent(new Event('change', { bubbles: true }));", input, text);
        if (input.GetDomProperty("value") != text)
        {
            throw new QuestionnaireException($"滞在期間（{id}）に「{text}」を入力できませんでした。");
        }
    }

    private void DeleteCountryRow(IWebElement modal, string number)
    {
        var before = CountryRows(modal).Count;
        var button = modal.FindElement(By.Id("deleteBtn" + number));
        guard.SafeClick(button, CountryPermission);

        // 「本当に削除してもよろしいですか？」の確認ダイアログ
        try
        {
            new WebDriverWait(driver, TimeSpan.FromSeconds(5)).Until(d =>
            {
                try
                {
                    d.SwitchTo().Alert().Accept();
                    return true;
                }
                catch (NoAlertPresentException)
                {
                    return false;
                }
            });
        }
        catch (WebDriverTimeoutException)
        {
            // スマホアプリ版などで確認が出ない場合
        }

        if (!WaitUntil(() => CountryRows(modal).Count == before - 1))
        {
            throw new QuestionnaireException("前回の国・地域を削除できませんでした。");
        }
    }

    private sealed record CountryRowState(string Number, string Name, int Years, int Months, int Days);

    private static List<CountryRowState> CountryRows(IWebElement modal) =>
        modal.FindElements(By.CssSelector("tr[id^='countryList']"))
            .Select(tr =>
            {
                var number = (tr.GetAttribute("id") ?? "")["countryList".Length..];
                var name = tr.FindElements(By.CssSelector(".country-name")).FirstOrDefault()?.GetDomProperty("textContent")?.Trim() ?? "";
                int Read(string prefix) =>
                    int.TryParse(tr.FindElements(By.Id(prefix + number)).FirstOrDefault()?.GetDomProperty("value"), out var v) ? v : 0;
                return new CountryRowState(number, name, Read("dsp-year"), Read("dsp-month"), Read("dsp-day"));
            })
            .ToList();

    private static bool SameCountries(List<CountryRowState> existing, IReadOnlyList<CountryStay> wanted, bool withDuration) =>
        existing.Count == wanted.Count
        && wanted.All(w => existing.Any(e => e.Name == w.Country
                                             && (!withDuration || (e.Years == w.Years && e.Months == w.Months && e.Days == w.Days))));

    private IWebElement WaitForCountryModal(int question)
    {
        IWebElement? modal = null;
        WaitUntil(() =>
        {
            modal = CountryModal();
            return modal is not null;
        });
        return modal ?? throw new QuestionnaireException($"{question} の国・地域の選択ウィンドウが開きません。");
    }

    private bool IsCountryModalOpen() => CountryModal() is not null;

    /// <summary>表示中の「国、地域の選択」ウィンドウ（見出しを含む .mod-modal）。</summary>
    private IWebElement? CountryModal()
    {
        var title = driver.FindElements(By.XPath("//h2[contains(normalize-space(.), '国、地域の選択')]")).FirstOrDefault(IsVisible);
        return title?.FindElement(By.XPath("./ancestor::div[contains(@class,'mod-modal')][1]"));
    }

    /// <summary>条件が満たされるまで待つ（ウィンドウの開閉アニメーションなど）。タイムアウトなら false。</summary>
    private bool WaitUntil(Func<bool> condition)
    {
        try
        {
            new WebDriverWait(driver, Timeout) { PollingInterval = TimeSpan.FromMilliseconds(200) }
                .Until(_ =>
                {
                    try
                    {
                        return condition();
                    }
                    catch (StaleElementReferenceException)
                    {
                        return false;
                    }
                });
            return true;
        }
        catch (WebDriverTimeoutException)
        {
            return false;
        }
    }

    /// <summary>ボタンが押せる状態（disabled 属性・is-disabled クラスなし）になるまで待つ。</summary>
    private IWebElement WaitClickable(IWebElement modal, string id, string label)
    {
        IWebElement? button = null;
        var ok = WaitUntil(() =>
        {
            button = modal.FindElements(By.Id(id)).FirstOrDefault();
            return button is not null && IsVisible(button)
                   && button.GetAttribute("disabled") is null
                   && !(button.GetAttribute("class") ?? "").Contains("is-disabled", StringComparison.Ordinal);
        });
        if (!ok || button is null)
        {
            throw new QuestionnaireException($"国・地域の選択ウィンドウで「{label}」が押せる状態になりません。");
        }
        return button;
    }
}
