using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace KenketsuAutoFill.Gui;

/// <summary>
/// 自動入力が止まったときのエラー画面。サイトの画面構成が変わった可能性を伝え、連絡フォームへのリンクを出す。
/// メッセージボックスではリンクを押せないため、専用の画面にしている。
/// </summary>
public sealed class ErrorDialog : Window
{
    private ErrorDialog(string title, string message, string? note)
    {
        Title = title;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Yu Gothic UI");
        FontSize = 14;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(20) };

        root.Children.Add(new TextBlock
        {
            Text = "⚠ " + title,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB2, 0x3B, 0x00)),
            Margin = new Thickness(0, 0, 0, 10),
        });

        root.Children.Add(new TextBox
        {
            Text = message,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)),
            Padding = new Thickness(8),
            MaxHeight = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 10),
        });

        if (note is not null)
        {
            root.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        }

        var contact = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE5)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF0, 0xB4, 0x5A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 14),
        };
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(new Run("このアプリはラブラッドの画面を自動操作しているため、サイトの画面構成が変わると動かなくなります。"));
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run("何度試しても同じところで止まる場合は、"));
        text.Inlines.Add(ContactLink());
        text.Inlines.Add(new Run(" からご連絡ください。上のメッセージを添えていただけると助かります。"));
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run("ID・パスワードや、問診の回答内容は書かないでください。") { FontWeight = FontWeights.Bold });
        text.Inlines.Add(new LineBreak());
        text.Inlines.Add(new Run("ブラウザはその画面のまま残っています。続きはラブラッドの画面でご自身で回答できます。"));
        contact.Child = text;
        root.Children.Add(contact);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var copy = new Button { Content = "メッセージをコピー", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(message);
                copy.Content = "コピーしました";
            }
            catch (Exception)
            {
                // クリップボードが使えないときは何もしない
            }
        };
        var open = new Button { Content = "連絡フォームを開く", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        open.Click += (_, _) => OpenContactForm();
        var ok = new Button { Content = "閉じる", Padding = new Thickness(20, 4, 20, 4), IsDefault = true, IsCancel = true };
        ok.Click += (_, _) => Close();
        buttons.Children.Add(copy);
        buttons.Children.Add(open);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        Content = root;
    }

    /// <summary>エラー画面を出す。note は状況ごとの補足（例: 献血の当日でない可能性）。</summary>
    public static void Show(Window owner, string title, string message, string? note = null) =>
        new ErrorDialog(title, message, note) { Owner = owner }.ShowDialog();

    /// <summary>本文中に置く「不具合の連絡フォーム」リンク。</summary>
    public static Hyperlink ContactLink()
    {
        var link = new Hyperlink(new Run("不具合の連絡フォーム")) { NavigateUri = new Uri(AppInfo.ContactFormUrl) };
        link.RequestNavigate += (_, e) =>
        {
            OpenContactForm();
            e.Handled = true;
        };
        return link;
    }

    /// <summary>連絡フォームを既定のブラウザで開く（自動操作しているブラウザとは別）。</summary>
    public static void OpenContactForm()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppInfo.ContactFormUrl) { UseShellExecute = true });
        }
        catch (Exception)
        {
            MessageBox.Show($"ブラウザを開けませんでした。次のアドレスを開いてください。\n{AppInfo.ContactFormUrl}", "連絡フォーム");
        }
    }
}
