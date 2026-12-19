using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualBasic.FileIO;

namespace Locaptio.WinUI;

internal sealed record AssistPair(string Question, string Answer);
internal sealed record AssistSet(string Name, AssistPair[] Items, bool Optimize, bool Fallback,
    DateTimeOffset Created, DateTimeOffset Updated, string? Session = null)
{
    public bool NeedsAI => Optimize || Fallback;
    public string Description => $"{Items.Length}件  •  {(Optimize ? "AIで調整" : "登録原文")}  •  未一致時は{(Fallback ? "AI補完" : "非表示")}";
    public override string ToString() => Name;
}

internal static class AssistQuestions
{
    internal static AssistPair[] Validate(IEnumerable<AssistPair> rows)
    {
        var result = new List<AssistPair>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row?.Question) || string.IsNullOrWhiteSpace(row.Answer))
                throw new InvalidDataException($"{result.Count + 1} 件目の質問と回答を入力してください");
            if (!keys.Add(row.Question.Trim())) throw new InvalidDataException($"{result.Count + 1} 件目の質問が重複しています");
            if (row.Question.Length > 500 || row.Answer.Length > 10000)
                throw new InvalidDataException("質問は500文字、回答は1万文字以内です");
            result.Add(new(row.Question.Trim(), row.Answer));
            if (result.Count > 1000) throw new InvalidDataException("1セットの上限は1,000件です");
        }
        if (result.Count == 0) throw new InvalidDataException("質問と回答を1件以上追加してください");
        if (result.Sum(p => p.Question.Length + p.Answer.Length) > 1500000)
            throw new InvalidDataException("セットを分割してください（合計150万文字以内）");
        return result.ToArray();
    }

    internal static string ToJson(IEnumerable<AssistPair> rows) => JsonSerializer.Serialize(Validate(rows),
        new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    internal static string ToCsv(IEnumerable<AssistPair> rows)
    {
        static string Quote(string value)
        {
            // Spreadsheet applications can interpret untrusted cells as formulas.
            if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') value = "'" + value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
        return "質問,回答\r\n" + string.Join("\r\n", Validate(rows).Select(p => $"{Quote(p.Question)},{Quote(p.Answer)}"));
    }

    internal static AssistPair[] Import(string path)
    {
        if (new FileInfo(path).Length > 16_000_000) throw new InvalidDataException("ファイルは16 MB以内です");
        if (Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            return Validate(JsonSerializer.Deserialize<AssistPair[]>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? []);
        var rows = Path.GetExtension(path).Equals(".xlsx", StringComparison.OrdinalIgnoreCase) ?
            Workbook(path) : Csv(path);
        var data = rows.Where(p => !(string.IsNullOrWhiteSpace(p.Question) && string.IsNullOrWhiteSpace(p.Answer))).ToList();
        if (data.Count > 0 && data[0].Question.Trim().ToLowerInvariant() is "質問" or "question" or "q"
            && data[0].Answer.Trim().ToLowerInvariant() is "回答" or "answer" or "a") data.RemoveAt(0);
        return Validate(data);
    }

    private static IEnumerable<AssistPair> Csv(string path)
    {
        using var parser = new TextFieldParser(path, new UTF8Encoding(false, true), true)
            { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        while (!parser.EndOfData)
        {
            var cells = parser.ReadFields();
            if (cells is null) continue;
            if (cells.Length < 2 || cells.Skip(2).Any(c => c.Trim().Length > 0))
                throw new InvalidDataException("質問・回答の2列で保存してください。本文中のカンマは引用符で囲みます");
            yield return new(cells[0], cells[1]);
        }
    }

    // Excel を起動せず、最初のワークシートの A、B 列だけを読む。数式は実行しない。
    private static IEnumerable<AssistPair> Workbook(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        XDocument Load(string name)
        {
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException("ワークシートが見つかりません");
            if (entry.Length > 16_000_000) throw new InvalidDataException("シートが大きすぎます");
            using var stream = entry.Open();
            using var xml = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(xml);
        }
        var first = Load("xl/workbook.xml").Descendants().First(e => e.Name.LocalName == "sheet");
        var id = first.Attributes().First(a => a.Name.LocalName == "id").Value;
        var target = Load("xl/_rels/workbook.xml.rels").Descendants().First(e => (string?)e.Attribute("Id") == id).Attribute("Target")!.Value;
        string Text(XElement e) => string.Concat(e.Descendants().Where(t => t.Name.LocalName == "t").Select(t => t.Value));
        string[] shared = zip.GetEntry("xl/sharedStrings.xml") == null ? [] :
            Load("xl/sharedStrings.xml").Descendants().Where(e => e.Name.LocalName == "si").Select(Text).ToArray();
        var sheet = Load(target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target);
        foreach (var row in sheet.Descendants().Where(e => e.Name.LocalName == "row"))
        {
            string[] fields = ["", ""];
            foreach (var cell in row.Elements().Where(e => e.Name.LocalName == "c"))
            {
                var column = new string(((string?)cell.Attribute("r") ?? "").TakeWhile(char.IsLetter).ToArray());
                if (column is not ("A" or "B")) continue;
                if (cell.Elements().Any(e => e.Name.LocalName == "f")) throw new InvalidDataException("数式は値に変換してから取り込んでください");
                var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? "";
                fields[column == "A" ? 0 : 1] = (string?)cell.Attribute("t") switch
                {
                    "s" => shared[int.Parse(value)], "inlineStr" => Text(cell), _ => value
                };
            }
            yield return new(fields[0], fields[1]);
        }
    }

    internal static AssistPair[] Draft(string output)
    {
        int start = output.IndexOf('['), end = output.LastIndexOf(']');
        if (start < 0 || end <= start) throw new InvalidDataException("AIの出力を読み取れません。入力を短くしてください");
        return Validate(JsonSerializer.Deserialize<AssistPair[]>(output[start..(end + 1)],
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? []);
    }
}
