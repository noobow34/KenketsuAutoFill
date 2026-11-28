using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using KenketsuAutoFill.Answers;
using KenketsuAutoFill.Automation;
using KenketsuAutoFill.Credentials;

namespace KenketsuAutoFill.Gui;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly ICredentialStore _store = CredentialStoreFactory.Create(noSave: false);
    private readonly BrowserSession _session;
    private AnswerData? _answers;
    private bool _busy;
    private bool _hasSaved;
    private bool _editing; // 保存済みがあるが、別の ID・パスワードを入力中

    public MainWindow()
    {
        InitializeComponent();
        _session = new BrowserSession(_settings);

        var version = typeof(MainWindow).Assembly.GetName().Version;
        if (version is not null)
        {
            Title += $" v{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        foreach (ComboBoxItem item in BrowserCombo.Items)
        {
            if (string.Equals(item.Tag as string, _settings.Browser, StringComparison.OrdinalIgnoreCase))
            {
                BrowserCombo.SelectedItem = item;
            }
        }
        RefreshSavedStatus();
        InitAnswerControls();
        Log("準備ができました。");
    }

    private void RefreshSavedStatus()
    {
        LoginCredential? saved = null;
        try
        {
            saved = _store.Load();
        }
        catch (Exception ex)
        {
            Log($"保存済み情報の読み込みに失敗しました: {ex.Message}");
        }

        _hasSaved = saved is not null;
        if (!_hasSaved)
        {
            _editing = false;
        }

        var showSaved = _hasSaved && !_editing;
        SavedPanel.Visibility = showSaved ? Visibility.Visible : Visibility.Collapsed;
        InputPanel.Visibility = showSaved ? Visibility.Collapsed : Visibility.Visible;
        NotSavedBanner.Visibility = _hasSaved ? Visibility.Collapsed : Visibility.Visible;
        UseSavedButton.Visibility = _hasSaved && _editing ? Visibility.Visible : Visibility.Collapsed;
        SavedIdText.Text = saved?.MaskedId ?? string.Empty;
        SaveCheckBox.IsEnabled = _store.CanPersist;
        SaveCheckBox.Content = _hasSaved
            ? "ログインに成功したら、保存済みの情報をこの内容で上書きする"
            : "ログインに成功したら、このPCに保存する（Windows 資格情報マネージャー）";
    }

    private void EditButton_Click(object sender, RoutedEventArgs e)
    {
        _editing = true;
        RefreshSavedStatus();
        IdBox.Focus();
    }

    private void UseSavedButton_Click(object sender, RoutedEventArgs e)
    {
        _editing = false;
        IdBox.Clear();
        PasswordBox.Clear();
        RefreshSavedStatus();
    }

    // ------------------------------------------------------------------
    // 回答
    // ------------------------------------------------------------------

    private void InitAnswerControls()
    {
        foreach (var combo in new[] { MealCombo, SleepCombo })
        {
            combo.ItemsSource = Enumerable.Range(1, 24).ToList();
        }
        try
        {
            _answers = AnswerStore.Load();
        }
        catch (Exception ex)
        {
            _answers = null;
            Log($"保存した回答を読み込めませんでした: {ex.Message}");
        }
        ApplyMealSleepDefaults();
        RefreshAnswerStatus();
    }

    /// <summary>保存した初期値を今日の食事・睡眠の欄に入れる。</summary>
    private void ApplyMealSleepDefaults()
    {
        if (_answers?.MealHourDefault is int meal)
        {
            MealCombo.SelectedItem = meal;
        }
        if (_answers?.SleepHoursDefault is int sleep)
        {
            SleepCombo.SelectedItem = sleep;
        }
    }

    private void RefreshAnswerStatus()
    {
        if (_answers is null)
        {
            AnswerStatusText.Text = "回答はまだ設定されていません。「回答を設定する」で全項目を選んで保存してください。";
            AnswerStatusText.Foreground = System.Windows.Media.Brushes.DarkRed;
            DeleteAnswersButton.IsEnabled = false;
            return;
        }

        var missing = _answers.Missing().Count;
        AnswerStatusText.Text = missing == 0
            ? $"✔ 回答は設定済みです（最終更新 {_answers.SavedAt:yyyy/MM/dd HH:mm}）。内容が今日も正しいか確認してください。"
            : $"未回答の項目が {missing} 件あります。「回答を設定する」で回答してください。";
        AnswerStatusText.Foreground = missing == 0
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x5E, 0x20))
            : System.Windows.Media.Brushes.DarkRed;
        DeleteAnswersButton.IsEnabled = !_busy;
    }

    private void EditAnswersButton_Click(object sender, RoutedEventArgs e)
    {
        var editor = new AnswerEditorWindow(_answers) { Owner = this };
        if (editor.ShowDialog() != true || editor.Result is null)
        {
            return;
        }
        try
        {
            AnswerStore.Save(editor.Result);
            _answers = editor.Result;
            ApplyMealSleepDefaults();
            Log("回答を保存しました。");
        }
        catch (Exception ex)
        {
            Log($"回答を保存できませんでした: {ex.Message}");
            MessageBox.Show(this, ex.Message, "エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        RefreshAnswerStatus();
    }

    private void DeleteAnswersButton_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "このPCに保存した問診の回答を削除しますか？", "確認",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        AnswerStore.Delete();
        _answers = null;
        Log("保存した回答を削除しました。");
        RefreshAnswerStatus();
    }

    /// <summary>実行直前に回答と食事・睡眠を確認する。問題があれば null。</summary>
    private (AnswerSet Sheet, RuntimeAnswers Runtime)? PrepareAnswers()
    {
        if (_answers is null)
        {
            ShowInputError("回答が設定されていません。「回答を設定する」で回答を保存してください。");
            return null;
        }
        var missing = _answers.Missing();
        if (missing.Count > 0)
        {
            ShowInputError($"未回答の項目が {missing.Count} 件あります。「回答を設定する」で回答してください。");
            return null;
        }
        if (MealCombo.SelectedItem is not int meal || SleepCombo.SelectedItem is not int sleep)
        {
            ShowInputError("今日の「食事をとった時刻」と「睡眠時間」を選んでください。");
            return null;
        }
        return (new AnswerSet(_answers), new RuntimeAnswers(meal, sleep));
    }

    // ------------------------------------------------------------------
    // 実行
    // ------------------------------------------------------------------

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        // ブラウザを起動する前に回答の不備で止める
        if (PrepareAnswers() is not { } prepared)
        {
            return;
        }

        if (!TryGetCredential(out var credential, out var enteredNow))
        {
            return;
        }

        _settings.Browser = (BrowserCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "chrome";
        StartCaptureIfChecked();
        SetBusy(true);
        try
        {
            Log($"ID {credential.MaskedId} でログインします。");
            var result = await Task.Run(() => _session.Login(credential, msg => Dispatcher.Invoke(() => Log(msg))));

            switch (result.Status)
            {
                case LoginStatus.Success:
                    Log("ログインしました。");
                    if (enteredNow && _store.CanPersist && SaveCheckBox.IsChecked == true)
                    {
                        _store.Save(credential);
                        Log("ログイン情報をこのPCに保存しました。");
                        IdBox.Clear();
                        _editing = false;
                    }
                    break;
                case LoginStatus.Failed:
                    Log("ログインに失敗しました。ID・パスワードを確認してください。（自動での再試行はしません）");
                    Log($"  正しい ID・パスワードでも失敗する場合は、不具合の連絡フォームからご連絡ください: {AppInfo.ContactFormUrl}");
                    break;
                default:
                    ReportProblem("ログイン結果を判定できませんでした",
                        "ログイン後の画面を判定できませんでした。ブラウザの画面を確認してください。" +
                        string.Concat(result.Messages.Select(m => "\n・" + m)));
                    break;
            }
            foreach (var m in result.Messages)
            {
                Log($"  ・{m}");
            }

            if (result.Status == LoginStatus.Success && await StartQuestionnaireAsync())
            {
                await FillQuestionnaireAsync(prepared.Sheet, prepared.Runtime);
            }
            else
            {
                Log("ここから先の操作は、ブラウザ上でご自身で行ってください。");
            }
        }
        catch (Exception ex)
        {
            ReportProblem("自動入力を止めました", ex.Message);
        }
        finally
        {
            PasswordBox.Clear();
            RefreshSavedStatus();
            SetBusy(false);
        }
    }

    /// <summary>ログイン済みのブラウザで「事前問診を開始」を押す。問診画面に入れたら true。例外は呼び出し元で扱う。</summary>
    private async Task<bool> StartQuestionnaireAsync()
    {
        var start = await Task.Run(() => _session.StartQuestionnaire(msg => Dispatcher.Invoke(() => Log(msg))));
        switch (start.Status)
        {
            case StartStatus.Started:
                Log($"「{start.ClickedLabel}」を押しました。（{_session.CurrentTitle}）");
                return true;
            case StartStatus.Unknown:
                ReportProblem("画面が変わりませんでした",
                    $"「{start.ClickedLabel}」を押しましたが、画面の変化を確認できませんでした。ブラウザを確認してください。");
                return false;
            default:
                Log("「事前問診を開始」ボタンが見つかりませんでした。");
                Log("  献血の当日でない、または受付時間外の可能性があります。画面にあったボタン・リンク:");
                foreach (var l in start.VisibleButtons)
                {
                    Log($"    - {l}");
                }
                if (start.DiagnosticsFile is not null)
                {
                    Log($"  この一覧は次のファイルにも保存しました: {start.DiagnosticsFile}");
                }
                ReportProblem("「事前問診回答の開始」ボタンが見つかりませんでした",
                    "ログイン後の画面に「事前問診回答の開始」ボタンが見つかりませんでした。",
                    "献血の当日でない、受付時間外、または今日はすでに回答済みの可能性があります。これらに当てはまらないのに見つからない場合は、下の連絡フォームからご連絡ください。");
                return false;
        }
    }

    /// <summary>問診を入力して「入力内容確認」で止める。途中で止まった場合も、ブラウザはその画面のまま残す。</summary>
    private async Task FillQuestionnaireAsync(AnswerSet sheet, RuntimeAnswers runtime)
    {
        try
        {
            var run = await Task.Run(() => _session.FillQuestionnaire(sheet, runtime, msg => Dispatcher.Invoke(() => Log(msg))));
            if (run.Status == RunStatus.NotToday)
            {
                Log($"「{run.PageTitle}」の画面です。事前問診は献血の当日にならないと回答できません。");
                return;
            }

            Log("「入力内容確認」画面まで入力しました。ここで止まっています。");
            Log("▶ ブラウザで内容を確認し、問題なければご自身で「確認」を押して送信してください。");
            Activate();
            MessageBox.Show(this,
                "「入力内容確認」画面まで自動入力しました。\n\nブラウザで内容を確認し、問題なければご自身で「確認」を押して送信してください。\n（ツールは「確認」を押しません）",
                "送信前の確認", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (QuestionnaireException ex)
        {
            Log("ブラウザはその画面のままです。続きはご自身で入力するか、回答の設定を直して「今の画面から入力を続ける」を押してください。");
            ReportProblem("自動入力を止めました", ex.Message,
                "回答の設定（未回答・詳細の選び忘れなど）が原因の場合は、「回答を設定する」で直してから「今の画面から入力を続ける」を押してください。");
        }
    }

    private async void RetryStartButton_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }
        if (PrepareAnswers() is not { } prepared)
        {
            return;
        }
        StartCaptureIfChecked();
        SetBusy(true);
        try
        {
            var onQuestionnaire = await Task.Run(() => QuestionnaireRunner.IsQuestionnaireTitle(_session.CurrentTitle));
            if (onQuestionnaire || await StartQuestionnaireAsync())
            {
                await FillQuestionnaireAsync(prepared.Sheet, prepared.Runtime);
            }
        }
        catch (Exception ex)
        {
            ReportProblem("自動入力を止めました", ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private bool TryGetCredential(out LoginCredential credential, out bool enteredNow)
    {
        credential = null!;
        enteredNow = false;

        // 保存済みを使う表示のとき
        if (_hasSaved && !_editing)
        {
            var saved = _store.Load();
            if (saved is null)
            {
                RefreshSavedStatus();
                ShowInputError("保存済みのログイン情報が見つかりませんでした。ID とパスワードを入力してください。");
                return false;
            }
            credential = saved;
            return true;
        }

        var id = IdBox.Text.Trim().Replace("-", "");
        var password = PasswordBox.Password;

        if (id.Length != 10 || !id.All(char.IsAsciiDigit))
        {
            ShowInputError("ラブラッド ID は10桁の半角数字で入力してください。");
            IdBox.Focus();
            return false;
        }
        if (password.Length == 0)
        {
            ShowInputError("パスワードを入力してください。");
            PasswordBox.Focus();
            return false;
        }

        credential = new LoginCredential(id, password);
        enteredNow = true;
        return true;
    }

    private void ForgetButton_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "このPCに保存したログイン情報を削除しますか？", "確認",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }
        Log(_store.Delete() ? "保存したログイン情報を削除しました。" : "保存したログイン情報はありませんでした。");
        RefreshSavedStatus();
    }

    private async void CloseBrowserButton_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        await Task.Run(_session.Close);
        Log("ブラウザを閉じました。");
        SetBusy(false);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_session.IsOpen)
        {
            var answer = MessageBox.Show(this,
                "ブラウザも閉じます。事前問診の送信は済みましたか？\n（送信前に閉じると入力内容は失われます）",
                "終了の確認", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        _session.Dispose();
    }

    /// <summary>実行のたびに新しい保存フォルダを用意する（テスト用の HTML 保存）。</summary>
    private void StartCaptureIfChecked()
    {
        _session.Capture = CaptureCheckBox.IsChecked == true ? new Automation.PageCapture() : null;
        if (_session.Capture is not null)
        {
            Log($"テスト用に各画面の HTML を保存します: {_session.Capture.Directory}");
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        StartButton.IsEnabled = !busy;
        BrowserCombo.IsEnabled = !busy;
        IdBox.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;
        EditButton.IsEnabled = !busy;
        ForgetButton.IsEnabled = !busy;
        UseSavedButton.IsEnabled = !busy;
        var open = !busy && _session.IsOpen;
        CloseBrowserButton.IsEnabled = open;
        RetryStartButton.IsEnabled = open;
        StartButton.Content = busy ? "処理中..." : "ログインして事前問診を自動入力";
        MealCombo.IsEnabled = !busy;
        CaptureCheckBox.IsEnabled = !busy;
        SleepCombo.IsEnabled = !busy;
    }

    /// <summary>自動入力が止まったことを状況欄とエラー画面（連絡フォームへのリンク付き）で知らせる。</summary>
    private void ReportProblem(string title, string message, string? note = null)
    {
        Log($"{title}: {message}");
        Log($"  何度試しても止まる場合は、不具合の連絡フォームからご連絡ください: {AppInfo.ContactFormUrl}");
        ErrorDialog.Show(this, title, message, note);
    }

    private void ContactLink_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        ErrorDialog.OpenContactForm();
        e.Handled = true;
    }

    private void ShowInputError(string message) =>
        MessageBox.Show(this, message, "入力の確認", MessageBoxButton.OK, MessageBoxImage.Information);

    private void Log(string message)
    {
        LogBox.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        LogBox.ScrollToEnd();
    }
}
