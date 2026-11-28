using KenketsuAutoFill;
using KenketsuAutoFill.Automation;
using KenketsuAutoFill.Credentials;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var command = args.FirstOrDefault(a => !a.StartsWith("--"))?.ToLowerInvariant() ?? "run";
var noSave = args.Contains("--no-save");
var store = CredentialStoreFactory.Create(noSave);

try
{
    return command switch
    {
        "setup" => Setup(store),
        "forget" => Forget(store),
        "status" => Status(store),
        "run" => Run(store, AppSettings.Load()),
        "mock-build" => MockCommands.Build(args),
        "mock-test" => MockCommands.Test(args, AppSettings.Load()),
        "browser-check" => BrowserCheck(AppSettings.Load(), args.Contains("--edge") ? "edge" : null),
        _ => Help(),
    };
}
catch (Exception ex)
{
    // 例外メッセージにはパスワードを含めない設計にしているが、スタックトレースは出さない
    Console.Error.WriteLine($"エラー: {ex.Message}");
    return 1;
}

static int Setup(ICredentialStore store)
{
    if (!store.CanPersist)
    {
        Console.WriteLine("この環境ではログイン情報を保存できません。run 実行時に毎回入力してください。");
        return 1;
    }
    var cred = ConsolePrompt.AskCredential();
    store.Save(cred);
    Console.WriteLine($"保存しました: ID {cred.MaskedId} → {store.Description}");
    return 0;
}

static int Forget(ICredentialStore store)
{
    Console.WriteLine(store.Delete() ? "保存済みのログイン情報を削除しました。" : "保存済みのログイン情報はありません。");
    return 0;
}

static int Status(ICredentialStore store)
{
    var cred = store.Load();
    Console.WriteLine($"保存先: {store.Description}");
    Console.WriteLine(cred is null ? "保存済みのログイン情報: なし" : $"保存済みのログイン情報: ID {cred.MaskedId}");
    return 0;
}

static int Run(ICredentialStore store, AppSettings settings)
{
    var cred = store.Load();
    var enteredNow = cred is null;
    if (cred is null)
    {
        Console.WriteLine("ログイン情報を入力してください（保存先: " + store.Description + "）");
        cred = ConsolePrompt.AskCredential();
    }
    else
    {
        Console.WriteLine($"保存済みのログイン情報を使います: ID {cred.MaskedId}");
    }

    Console.WriteLine("ブラウザを起動しています...");
    var driver = BrowserFactory.Create(settings.Browser);
    try
    {
        var guard = new SubmitGuard(settings.SubmitGuard);
        var result = new LoginPage(driver, settings, guard).Login(cred);

        switch (result.Status)
        {
            case LoginStatus.Success:
                Console.WriteLine($"ログインしました。（{driver.Title}）");
                // 間違ったパスワードを保存しないよう、成功後にだけ保存を提案する
                if (enteredNow && store.CanPersist && ConsolePrompt.Confirm("このログイン情報を保存しますか？"))
                {
                    store.Save(cred);
                    Console.WriteLine($"保存しました → {store.Description}");
                }
                break;
            case LoginStatus.Failed:
                Console.WriteLine("ログインに失敗しました。（自動での再試行はしません）");
                break;
            default:
                Console.WriteLine("ログイン結果を判定できませんでした。");
                break;
        }
        foreach (var m in result.Messages)
        {
            Console.WriteLine($"  - {m}");
        }

        if (result.Status == LoginStatus.Success)
        {
            Console.WriteLine("「事前問診を開始」ボタンを探しています...");
            var start = new QuestionnaireStartPage(driver, settings, guard).Start();
            switch (start.Status)
            {
                case StartStatus.Started:
                    Console.WriteLine($"「{start.ClickedLabel}」を押しました。（{driver.Title}）");
                    break;
                case StartStatus.Unknown:
                    Console.WriteLine($"「{start.ClickedLabel}」を押しましたが、画面の変化を確認できませんでした。");
                    break;
                default:
                    Console.WriteLine("「事前問診を開始」ボタンが見つかりませんでした。画面にあったボタン・リンク:");
                    start.VisibleButtons.ToList().ForEach(l => Console.WriteLine($"  - {l}"));
                    if (start.DiagnosticsFile is not null)
                    {
                        Console.WriteLine($"保存先: {start.DiagnosticsFile}");
                    }
                    break;
            }
        }

        // 回答の自動入力は GUI 版のみ（回答の設定画面が GUI にあるため）
        Console.WriteLine();
        Console.WriteLine("ここから先の操作と、最後の送信はご自身でブラウザ上で行ってください。");
        Console.WriteLine("作業が終わったら Enter を押すとブラウザを閉じて終了します。");
        Console.ReadLine();
        return result.Status == LoginStatus.Success ? 0 : 2;
    }
    catch
    {
        Console.WriteLine("問題が発生したため停止しました。ブラウザの画面を確認し、Enter で終了します。");
        Console.ReadLine();
        throw;
    }
    finally
    {
        driver.Quit();
    }
}

/// <summary>ブラウザとドライバーが用意できるかだけを確かめる（サイトにはアクセスしない）。</summary>
static int BrowserCheck(AppSettings settings, string? browser)
{
    using var driver = BrowserFactory.Create(browser ?? settings.Browser, headless: true);
    driver.Navigate().GoToUrl("about:blank");
    var caps = (driver as OpenQA.Selenium.IHasCapabilities)?.Capabilities;
    Console.WriteLine($"ブラウザを起動できました: {caps?.GetCapability("browserName")} {caps?.GetCapability("browserVersion")}");
    driver.Quit();
    return 0;
}

static int Help()
{
    Console.WriteLine("""
        使い方: KenketsuAutoFill <command> [--no-save]

          run      ログインする（既定）。保存済みの情報が無ければその場で入力
          setup    ログイン情報を OS の資格情報ストアに保存する
          status   保存済みかどうかを表示する（ID は一部伏せ字）
          forget   保存済みのログイン情報を削除する
          browser-check [--edge]  ブラウザとドライバーを起動できるかだけ確かめる
          mock-build [保存フォルダ] / mock-test [--saved] [--headed]  模擬サイトでのテスト（開発用）

          --no-save  ログイン情報を保存・読み込みせず、毎回入力する
        """);
    return 0;
}
