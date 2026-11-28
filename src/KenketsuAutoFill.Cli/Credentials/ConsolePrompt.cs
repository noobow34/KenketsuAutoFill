using System.Text;

namespace KenketsuAutoFill.Credentials;

/// <summary>コンソールからのログイン情報入力。パスワードは画面に表示しない。</summary>
public static class ConsolePrompt
{
    public static LoginCredential AskCredential()
    {
        string id;
        while (true)
        {
            Console.Write("ラブラッド ID（10桁の数字・ハイフン不要）: ");
            id = (Console.ReadLine() ?? string.Empty).Trim().Replace("-", "");
            if (id.Length == 10 && id.All(char.IsAsciiDigit))
            {
                break;
            }
            Console.WriteLine("  → 10桁の半角数字で入力してください。");
        }

        string password;
        while (true)
        {
            password = ReadHidden("パスワード: ");
            if (password.Length > 0)
            {
                break;
            }
            Console.WriteLine("  → パスワードが空です。");
        }

        return new LoginCredential(id, password);
    }

    public static bool Confirm(string message, bool defaultValue = false)
    {
        Console.Write($"{message} [{(defaultValue ? "Y/n" : "y/N")}]: ");
        var input = (Console.ReadLine() ?? string.Empty).Trim().ToLowerInvariant();
        return input.Length == 0 ? defaultValue : input is "y" or "yes";
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            // パイプ入力時はマスクできない
            var line = Console.ReadLine() ?? string.Empty;
            Console.WriteLine();
            return line;
        }

        var sb = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return sb.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                    Console.Write("\b \b");
                }
                continue;
            }
            if (!char.IsControl(key.KeyChar))
            {
                sb.Append(key.KeyChar);
                Console.Write('*');
            }
        }
    }
}
