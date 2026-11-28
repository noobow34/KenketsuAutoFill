using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KenketsuAutoFill.Answers;

public sealed class AnswerEntry
{
    public string Answer { get; set; } = "";
    public List<string> Details { get; set; } = [];

    /// <summary>15・16・18 の「はい」で選ぶ国・地域と滞在期間。</summary>
    public List<CountryStay> Countries { get; set; } = [];
}

/// <summary>国・地域と滞在期間（18 は期間なし）。</summary>
public sealed class CountryStay
{
    public string Country { get; set; } = "";
    public int Years { get; set; }
    public int Months { get; set; }
    public int Days { get; set; }

    public bool HasDuration => Years + Months + Days > 0;

    public string Describe(bool withDuration) =>
        withDuration ? $"{Country} {Years:00}年{Months:00}ヵ月{Days:00}日" : Country;
}

/// <summary>設定画面で保存する回答。キーは QuestionDef.Id。</summary>
public sealed class AnswerData
{
    public int Version { get; set; } = 1;
    public DateTime SavedAt { get; set; }
    public int? MealHourDefault { get; set; }
    public int? SleepHoursDefault { get; set; }
    public Dictionary<string, AnswerEntry> Entries { get; set; } = [];

    public AnswerEntry? Get(QuestionDef q) => Entries.GetValueOrDefault(q.Id);

    /// <summary>親の質問の回答で表示される質問か。</summary>
    public bool IsActive(QuestionDef q)
    {
        if (!q.IsConditional)
        {
            return true;
        }
        var parent = QuestionCatalog.Find(q.Page, q.ParentKey!);
        return parent is not null && IsActive(parent) && Get(parent)?.Answer == q.ParentValue;
    }

    /// <summary>未回答の項目（表示されるものだけ）。</summary>
    public List<QuestionDef> Missing() =>
        QuestionCatalog.All.Where(q => IsActive(q) && string.IsNullOrEmpty(Get(q)?.Answer)).ToList();

    /// <summary>
    /// 国・地域の入力に不備がある項目と理由（「はい」なのに国がない、期間がすべて 0、同じ国が重複、20 件超）。
    /// 問診画面ではこれらは入力できないので、保存時に止める。
    /// </summary>
    public List<(QuestionDef Question, string Reason)> CountryProblems()
    {
        var list = new List<(QuestionDef, string)>();
        foreach (var q in QuestionCatalog.All.Where(q => q.Countries is not null && IsActive(q)))
        {
            if (Get(q) is not { Answer: "はい" } e)
            {
                continue;
            }
            var spec = q.Countries!;
            if (e.Countries.Count == 0)
            {
                list.Add((q, "国・地域を 1 つ以上追加してください"));
            }
            else if (e.Countries.Count > 20)
            {
                list.Add((q, "国・地域は 20 件までです"));
            }
            else if (e.Countries.Any(c => !spec.Options.Contains(c.Country)))
            {
                list.Add((q, "国・地域が選ばれていない行があります"));
            }
            else if (e.Countries.GroupBy(c => c.Country).Any(g => g.Count() > 1))
            {
                list.Add((q, "同じ国・地域が重複しています（期間は合算して 1 行にしてください）"));
            }
            else if (spec.HasDuration && e.Countries.Any(c => !c.HasDuration))
            {
                list.Add((q, "滞在期間が 00年00ヵ月00日 の行があります"));
            }
        }
        return list;
    }

    /// <summary>「はい」なのに詳細を 1 つも選んでいない項目。</summary>
    public List<QuestionDef> YesWithoutDetails() =>
        QuestionCatalog.All.Where(q => IsActive(q) && q.Details.Count > 0 && Get(q) is { Answer: "はい" } e
            && (e.Details.Count == 0 || ParentWithoutChild(q, e))).ToList();

    /// <summary>子の選択肢がある親（「服薬」など）を選んだのに、子を 1 つも選んでいないか。</summary>
    private static bool ParentWithoutChild(QuestionDef q, AnswerEntry e) =>
        q.Details.Where(d => d.Parent is not null).Select(d => d.Parent!).Distinct()
            .Any(p => e.Details.Contains(p) && !q.Details.Any(c => c.Parent == p && e.Details.Contains(c.Label)));
}

/// <summary>
/// 問診の照合と入力に使う 1 項目。Details は問診画面のラベルと照合する文字列（先頭一致）。
/// </summary>
public sealed record AnswerRow(string Page, string Key, string Question, string Answer, IReadOnlyList<string> Details)
{
    /// <summary>15・16・18 の国・地域（「はい」のときだけ）。</summary>
    public IReadOnlyList<CountryStay> Countries { get; init; } = [];

    public CountrySpec? CountrySpec { get; init; }

    /// <summary>状況欄に出す質問の見出し（設定画面の質問文の 1 行目）。</summary>
    public string Title { get; init; } = Question;

    /// <summary>状況欄に出す詳細の名前（設定画面の表示名）。</summary>
    public IReadOnlyList<string> DetailLabels { get; init; } = Details;

    /// <summary>状況欄用の 1 行。例: 「3. 3日以内に薬を飲んだり… → はい（服薬、かぜ薬）」</summary>
    public string Describe()
    {
        var head = Key == QuestionCatalog.UnnumberedKey || Key.StartsWith("同意", StringComparison.Ordinal) || Key == "確認"
            ? Title : $"{Key}. {Title}";
        var detailItems = DetailLabels.Concat(Countries.Select(c => c.Describe(CountrySpec?.HasDuration == true))).ToList();
        var details = detailItems.Count > 0 ? $"（{string.Join("、", detailItems)}）" : "";
        return $"{head} → {Answer}{details}";
    }

    public string Name => Key == QuestionCatalog.UnnumberedKey ? $"{Page}（番号なしの質問）" : $"{Page} の {Key}";
}

/// <summary>QuestionRunner に渡す回答一式。項目定義（照合用の質問文）と保存した回答を合わせたもの。</summary>
public sealed partial class AnswerSet
{
    private readonly List<AnswerRow> _rows;

    public AnswerSet(AnswerData data)
    {
        _rows = QuestionCatalog.All.Select(q =>
        {
            var entry = data.Get(q);
            // 定義の順（親 → 子）に並べ、親が選ばれていない子は捨てる。問診画面では親を押すと子が現れるため
            var selected = entry?.Details ?? [];
            var details = q.Details
                .Where(d => selected.Contains(d.Label) && (d.Parent is null || selected.Contains(d.Parent)))
                .Select(d => d.Match)
                .ToList();
            var labels = q.Details
                .Where(d => selected.Contains(d.Label) && (d.Parent is null || selected.Contains(d.Parent)))
                .Select(d => d.Label)
                .ToList();
            var title = q.Display.Split('\n')[0].Trim();
            if (title.Length > 40)
            {
                title = title[..40] + "…";
            }
            var countries = q.Countries is not null && entry?.Answer == "はい" ? entry.Countries.ToList() : [];
            return new AnswerRow(q.Page, q.Key, q.Verify, entry?.Answer ?? "", details)
            {
                Title = title,
                DetailLabels = labels,
                Countries = countries,
                CountrySpec = q.Countries,
            };
        }).ToList();
    }

    public AnswerRow? Find(string page, string key) => _rows.FirstOrDefault(r => r.Page == page && r.Key == key);

    /// <summary>番号のない質問は質問文で探す。</summary>
    public AnswerRow? FindUnnumbered(string page, string normalizedPageText) =>
        _rows.FirstOrDefault(r => r.Page == page && r.Key == QuestionCatalog.UnnumberedKey
                                  && normalizedPageText.Contains(Normalize(r.Question), StringComparison.Ordinal));

    /// <summary>照合用の正規化: 全角半角をそろえ、空白を除く。</summary>
    public static string Normalize(string s) => Whitespace().Replace(s.Normalize(NormalizationForm.FormKC), "");

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

/// <summary>
/// 回答の保存先。健康に関する情報なので、Windows の DPAPI（ログオンユーザー単位）で暗号化して保存する。
/// 同じ PC でも別の Windows ユーザーからは読めない。
/// </summary>
[SupportedOSPlatform("windows")]
public static class AnswerStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("KenketsuAutoFill.Answers.v1");

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KenketsuAutoFill", "answers.dat");

    public static AnswerData? Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
        {
            return null;
        }
        var json = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<AnswerData>(json);
    }

    public static void Save(AnswerData data, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        data.SavedAt = DateTime.Now;
        var json = JsonSerializer.SerializeToUtf8Bytes(data);
        var encrypted = ProtectedData.Protect(json, Entropy, DataProtectionScope.CurrentUser);
        Array.Clear(json);

        // 途中で失敗しても前の内容が壊れないよう、一時ファイルに書いてから置き換える
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, path, overwrite: true);
    }

    public static bool Delete(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
        {
            return false;
        }
        File.Delete(path);
        return true;
    }
}
