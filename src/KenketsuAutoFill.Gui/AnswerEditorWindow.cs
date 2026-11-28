using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KenketsuAutoFill.Answers;

namespace KenketsuAutoFill.Gui;

/// <summary>
/// 問診の回答を設定する画面。すべて選択式で、問診画面にない値は入力できない。
/// 画面は QuestionCatalog から作る。
/// </summary>
public sealed class AnswerEditorWindow : Window
{
    private static readonly Brush CardBorder = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD));
    private static readonly Brush MissingBorder = new SolidColorBrush(Color.FromRgb(0xE5, 0x73, 0x73));
    private static readonly Brush SubText = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));

    private readonly AnswerData _data;
    private readonly Dictionary<string, Border> _cards = [];
    private readonly Dictionary<string, FrameworkElement> _detailPanels = [];
    private readonly ComboBox _mealDefault = HourCombo();
    private readonly ComboBox _sleepDefault = HourCombo();

    public AnswerData? Result { get; private set; }

    public AnswerEditorWindow(AnswerData? existing)
    {
        _data = Clone(existing ?? new AnswerData());

        Title = "回答の設定";
        Width = 760;
        Height = 900;
        MinWidth = 560;
        MinHeight = 500;
        FontFamily = new FontFamily("Yu Gothic UI");
        FontSize = 14;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new DockPanel { Margin = new Thickness(16) };

        root.Children.Add(DockTop(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE5)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xB4, 0x5A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 12),
            Child = Text(
                "ここで選んだ内容が、毎回そのまま自動入力されます。体調・服薬・渡航歴などが変わったときは必ず見直してください。\n" +
                "同意と「注意事項を全て確認しました」もこの内容で自動入力されます。同意の説明と注意事項はラブラッドの画面でご自身で読んでください。\n" +
                "回答はこの PC の Windows ユーザーだけが読めるように暗号化して保存します。"),
        }));

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var save = new Button { Content = "保存する", Padding = new Thickness(20, 6, 20, 6), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        save.Click += (_, _) => Save();
        var cancel = new Button { Content = "キャンセル", Padding = new Thickness(16, 6, 16, 6), IsCancel = true };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        var list = new StackPanel();
        list.Children.Add(MealSleepSection());
        foreach (var page in QuestionCatalog.Pages)
        {
            list.Children.Add(new TextBlock
            {
                Text = page,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 16, 0, 6),
            });
            foreach (var q in QuestionCatalog.All.Where(q => q.Page == page))
            {
                list.Children.Add(Card(q));
            }
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) });

        Content = root;
        RefreshVisibility();
    }

    private static T DockTop<T>(T e) where T : UIElement
    {
        DockPanel.SetDock(e, Dock.Top);
        return e;
    }

    private static TextBlock Text(string s, Brush? color = null) =>
        new() { Text = s, TextWrapping = TextWrapping.Wrap, Foreground = color ?? Brushes.Black };

    private static ComboBox HourCombo() => new() { Width = 64, ItemsSource = Enumerable.Range(1, 24).ToList() };

    // ------------------------------------------------------------------
    // 画面部品
    // ------------------------------------------------------------------

    private UIElement MealSleepSection()
    {
        if (_data.MealHourDefault is int m)
        {
            _mealDefault.SelectedItem = m;
        }
        if (_data.SleepHoursDefault is int s)
        {
            _sleepDefault.SelectedItem = s;
        }

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = "食事をとった時刻", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(_mealDefault);
        row.Children.Add(new TextBlock { Text = "時頃", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 20, 0) });
        row.Children.Add(new TextBlock { Text = "睡眠時間 約", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        row.Children.Add(_sleepDefault);
        row.Children.Add(new TextBlock { Text = "時間", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = QuestionCatalog.MealSleepPage + "（初期値）", FontSize = 17, FontWeight = FontWeights.Bold });
        panel.Children.Add(Text("メイン画面の初期値です。実行のたびにメイン画面で今日の値を確認してください。", SubText));
        panel.Children.Add(row);
        return panel;
    }

    private Border Card(QuestionDef q)
    {
        var entry = Entry(q);
        var body = new StackPanel();

        var title = q.Key == QuestionCatalog.UnnumberedKey ? q.Display
            : q.Key.StartsWith("同意", StringComparison.Ordinal) || q.Key == "確認" ? q.Display
            : $"{q.Key}.  {q.Display}";
        body.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 6) });
        if (q.IsConditional)
        {
            var parentName = q.ParentKey == QuestionCatalog.UnnumberedKey ? "海外の質問" : q.ParentKey;
            body.Children.Add(Text($"（{parentName} が「{q.ParentValue}」のときだけ表示される質問です）", SubText));
        }

        switch (q.Kind)
        {
            case QuestionKind.Choice:
                body.Children.Add(ChoiceRow(q, entry));
                break;
            case QuestionKind.Check:
                var check = new CheckBox { Content = "チェックを入れる", IsChecked = entry.Answer == "チェックする", Margin = new Thickness(0, 4, 0, 0) };
                // 未設定のまま保存できないように、最初の表示で値を決めておく
                if (entry.Answer.Length == 0)
                {
                    entry.Answer = "チェックしない";
                }
                check.Checked += (_, _) => entry.Answer = "チェックする";
                check.Unchecked += (_, _) => entry.Answer = "チェックしない";
                body.Children.Add(check);
                break;
            case QuestionKind.Date:
                body.Children.Add(DateRow(entry));
                break;
        }

        if (q.Details.Count > 0)
        {
            var details = DetailPanel(q, entry);
            _detailPanels[q.Id] = details;
            body.Children.Add(details);
        }
        else if (q.Countries is not null)
        {
            var countries = CountryPanel(q.Countries, entry);
            _detailPanels[q.Id] = countries;
            body.Children.Add(countries);
        }

        var card = new Border
        {
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Background = Brushes.White,
            Child = body,
        };
        _cards[q.Id] = card;
        return card;
    }

    private UIElement ChoiceRow(QuestionDef q, AnswerEntry entry)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var choice in q.Choices)
        {
            var rb = new RadioButton
            {
                Content = choice,
                GroupName = q.Id,
                IsChecked = entry.Answer == choice,
                Margin = new Thickness(0, 0, 24, 0),
                Padding = new Thickness(4, 0, 0, 0),
            };
            rb.Checked += (_, _) =>
            {
                entry.Answer = choice;
                _cards[q.Id].BorderBrush = CardBorder;
                RefreshVisibility();
            };
            row.Children.Add(rb);
        }
        return row;
    }

    private FrameworkElement DetailPanel(QuestionDef q, AnswerEntry entry)
    {
        // 保存済みの詳細のうち、今の選択肢にないもの（古い設定）は捨てる
        entry.Details = entry.Details.Where(d => q.Details.Any(o => o.Label == d)).ToList();

        var panel = new StackPanel { Margin = new Thickness(20, 8, 0, 0) };
        panel.Children.Add(Text("「はい」の場合、該当するものを選んでください（複数可）", SubText));

        var topLevel = q.Details.Where(d => d.Parent is null).ToList();
        var hasChildren = q.Details.Any(d => d.Parent is not null);
        if (!hasChildren)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var option in topLevel)
            {
                wrap.Children.Add(DetailCheckBox(option, entry));
            }
            panel.Children.Add(wrap);
            return panel;
        }

        // 親子のある選択肢（例: 「服薬」を選んだときだけ薬の種類が出る）は、親ごとに 1 行にして子を下に出す
        foreach (var option in topLevel)
        {
            var parentBox = DetailCheckBox(option, entry);
            panel.Children.Add(parentBox);

            var children = q.Details.Where(d => d.Parent == option.Label).ToList();
            if (children.Count == 0)
            {
                continue;
            }

            var childWrap = new WrapPanel();
            var childBoxes = children.Select(c => DetailCheckBox(c, entry)).ToList();
            childBoxes.ForEach(cb => childWrap.Children.Add(cb));
            var childPanel = new StackPanel { Margin = new Thickness(24, 2, 0, 6) };
            childPanel.Children.Add(Text($"「{option.Label}」の種類を選んでください（複数可）", SubText));
            childPanel.Children.Add(childWrap);
            panel.Children.Add(childPanel);

            void Sync() => childPanel.Visibility = parentBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            parentBox.Checked += (_, _) => Sync();
            parentBox.Unchecked += (_, _) =>
            {
                childBoxes.ForEach(cb => cb.IsChecked = false); // 親を外したら子も外す
                Sync();
            };
            Sync();
        }
        return panel;
    }

    /// <summary>
    /// 15・16・18 の「はい」で出す国・地域の入力。国はプルダウン（問診画面と同じ選択肢）、期間は年・ヵ月・日のプルダウン。
    /// </summary>
    private FrameworkElement CountryPanel(CountrySpec spec, AnswerEntry entry)
    {
        // 今の選択肢にない国（古い設定）は捨てる
        entry.Countries = entry.Countries.Where(c => spec.Options.Contains(c.Country)).ToList();

        var panel = new StackPanel { Margin = new Thickness(20, 8, 0, 0) };
        panel.Children.Add(Text(spec.HasDuration
            ? "「はい」の場合、滞在した国・地域と滞在期間を追加してください（20件まで。同じ国に複数回行った場合は期間を合算して1行に）"
            : "「はい」の場合、滞在した国・地域を追加してください（20件まで）", SubText));

        var rows = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
        panel.Children.Add(rows);

        var add = new Button { Content = "＋ 国・地域を追加", Padding = new Thickness(10, 3, 10, 3), HorizontalAlignment = HorizontalAlignment.Left };
        panel.Children.Add(add);

        void Rebuild()
        {
            rows.Children.Clear();
            foreach (var stay in entry.Countries.ToList())
            {
                rows.Children.Add(CountryRow(spec, entry, stay, Rebuild));
            }
            add.IsEnabled = entry.Countries.Count < 20;
        }

        add.Click += (_, _) =>
        {
            entry.Countries.Add(new CountryStay());
            Rebuild();
        };
        Rebuild();
        return panel;
    }

    private static UIElement CountryRow(CountrySpec spec, AnswerEntry entry, CountryStay stay, Action rebuild)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };

        var country = new ComboBox { Width = 220, ItemsSource = spec.Options, SelectedItem = stay.Country.Length > 0 ? stay.Country : null };
        country.SelectionChanged += (_, _) => stay.Country = country.SelectedItem as string ?? "";
        row.Children.Add(country);

        if (spec.HasDuration)
        {
            ComboBox Number(int max, int value, Action<int> set)
            {
                var combo = new ComboBox
                {
                    Width = 56,
                    Margin = new Thickness(10, 0, 2, 0),
                    ItemsSource = Enumerable.Range(0, max + 1).Select(i => i.ToString("00")).ToList(),
                    SelectedItem = Math.Min(value, max).ToString("00"),
                };
                combo.SelectionChanged += (_, _) => set(int.Parse((string)combo.SelectedItem));
                return combo;
            }
            TextBlock Unit(string s) => new() { Text = s, VerticalAlignment = VerticalAlignment.Center };

            row.Children.Add(Number(spec.MaxYears, stay.Years, v => stay.Years = v));
            row.Children.Add(Unit("年"));
            row.Children.Add(Number(11, stay.Months, v => stay.Months = v));
            row.Children.Add(Unit("ヵ月"));
            row.Children.Add(Number(30, stay.Days, v => stay.Days = v));
            row.Children.Add(Unit("日"));
        }

        var remove = new Button { Content = "削除", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(12, 0, 0, 0) };
        remove.Click += (_, _) =>
        {
            entry.Countries.Remove(stay);
            rebuild();
        };
        row.Children.Add(remove);
        return row;
    }

    private static CheckBox DetailCheckBox(DetailOption option, AnswerEntry entry)
    {
        var cb = new CheckBox
        {
            Content = new TextBlock { Text = option.Label, TextWrapping = TextWrapping.Wrap },
            IsChecked = entry.Details.Contains(option.Label),
            Margin = new Thickness(0, 2, 12, 2),
            MinWidth = 200,
            MaxWidth = 660,
        };
        cb.Checked += (_, _) => { if (!entry.Details.Contains(option.Label)) entry.Details.Add(option.Label); };
        cb.Unchecked += (_, _) => entry.Details.Remove(option.Label);
        return cb;
    }

    private static UIElement DateRow(AnswerEntry entry)
    {
        var parts = entry.Answer.Split('/');
        var thisYear = DateTime.Today.Year;
        var year = new ComboBox { Width = 80, ItemsSource = new[] { thisYear.ToString(), (thisYear - 1).ToString() } };
        var month = new ComboBox { Width = 64, ItemsSource = Enumerable.Range(1, 12).Select(i => i.ToString("00")).Append("??").ToList() };
        var day = new ComboBox { Width = 64, ItemsSource = Enumerable.Range(1, 31).Select(i => i.ToString("00")).Append("??").ToList() };
        if (parts.Length == 3)
        {
            year.SelectedItem = parts[0];
            month.SelectedItem = parts[1];
            day.SelectedItem = parts[2];
        }

        void Update()
        {
            entry.Answer = year.SelectedItem is string y && month.SelectedItem is string m && day.SelectedItem is string d
                ? $"{y}/{m}/{d}"
                : "";
        }
        year.SelectionChanged += (_, _) => Update();
        month.SelectionChanged += (_, _) => Update();
        day.SelectionChanged += (_, _) => Update();
        Update(); // 選択肢から外れた古い年は未設定に戻す

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        row.Children.Add(year);
        row.Children.Add(new TextBlock { Text = "年", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) });
        row.Children.Add(month);
        row.Children.Add(new TextBlock { Text = "月", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 12, 0) });
        row.Children.Add(day);
        row.Children.Add(new TextBlock { Text = "日", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
        return row;
    }

    // ------------------------------------------------------------------
    // 状態
    // ------------------------------------------------------------------

    private AnswerEntry Entry(QuestionDef q)
    {
        if (!_data.Entries.TryGetValue(q.Id, out var e))
        {
            e = new AnswerEntry();
            _data.Entries[q.Id] = e;
        }
        return e;
    }

    private void RefreshVisibility()
    {
        foreach (var q in QuestionCatalog.All)
        {
            if (_cards.TryGetValue(q.Id, out var card))
            {
                card.Visibility = _data.IsActive(q) ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_detailPanels.TryGetValue(q.Id, out var details))
            {
                details.Visibility = Entry(q).Answer == "はい" ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private void Save()
    {
        var missing = _data.Missing();
        foreach (var q in missing)
        {
            _cards[q.Id].BorderBrush = MissingBorder;
        }
        if (missing.Count > 0)
        {
            var names = string.Join("、", missing.Select(q => q.Key == QuestionCatalog.UnnumberedKey ? "海外の質問" : q.Key));
            MessageBox.Show(this, $"未回答の項目があります（赤枠）: {names}", "回答の設定", MessageBoxButton.OK, MessageBoxImage.Information);
            _cards[missing[0].Id].BringIntoView();
            return;
        }
        if (_mealDefault.SelectedItem is not int meal || _sleepDefault.SelectedItem is not int sleep)
        {
            MessageBox.Show(this, "食事と睡眠の初期値を選んでください。", "回答の設定", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var countryProblems = _data.CountryProblems();
        if (countryProblems.Count > 0)
        {
            foreach (var (q, _) in countryProblems)
            {
                _cards[q.Id].BorderBrush = MissingBorder;
            }
            var text = string.Join("\n", countryProblems.Select(p => $"・{p.Question.Key}: {p.Reason}"));
            MessageBox.Show(this, $"国・地域の入力を確認してください（赤枠）。\n{text}", "回答の設定", MessageBoxButton.OK, MessageBoxImage.Information);
            _cards[countryProblems[0].Question.Id].BringIntoView();
            return;
        }

        var noDetails = _data.YesWithoutDetails();
        if (noDetails.Count > 0)
        {
            var names = string.Join("、", noDetails.Select(q => q.Key));
            var answer = MessageBox.Show(this,
                $"「はい」なのに詳細を選んでいない項目があります: {names}\nこのまま保存しますか？（問診画面で「次へ」が押せずに止まることがあります）",
                "回答の設定", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        // 表示されない質問（親が「いいえ」）の回答と、「いいえ」の詳細は保存しない
        foreach (var q in QuestionCatalog.All)
        {
            var e = Entry(q);
            if (!_data.IsActive(q))
            {
                e.Answer = "";
                e.Details.Clear();
                e.Countries.Clear();
            }
            else if (e.Answer != "はい")
            {
                e.Details.Clear();
                e.Countries.Clear();
            }
        }

        _data.MealHourDefault = meal;
        _data.SleepHoursDefault = sleep;
        Result = _data;
        DialogResult = true;
    }

    private static AnswerData Clone(AnswerData src) => new()
    {
        Version = src.Version,
        SavedAt = src.SavedAt,
        MealHourDefault = src.MealHourDefault,
        SleepHoursDefault = src.SleepHoursDefault,
        Entries = src.Entries.ToDictionary(kv => kv.Key, kv => new AnswerEntry
        {
            Answer = kv.Value.Answer,
            Details = [.. kv.Value.Details],
            Countries = kv.Value.Countries
                .Select(c => new CountryStay { Country = c.Country, Years = c.Years, Months = c.Months, Days = c.Days })
                .ToList(),
        }),
    };
}
