using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Locaptio.WinUI;

internal sealed record AssistDoc(string Profile, string Name, string Text, bool Enabled);
internal sealed class AssistLibrary
{
    public List<AssistSet> QuestionSets { get; set; } = [];
    public List<AssistDoc> Docs { get; set; } = [];
    public Dictionary<string, string[]> Presets { get; set; } = new()
    {
        ["面接練習"] = ["質問","回答","意図","整合性"],
        ["企業説明会・座談会"] = ["即時要約","重要事項","用語","質問提案"],
        ["研究発表・学会"] = ["質問","回答","用語","質問提案"],
        ["会議・研究室ミーティング"] = ["即時要約","累積要約","重要事項","TODO"],
        ["講義・セミナー"] = ["即時要約","用語","重要事項","質問提案"],
        ["カスタム"] = ["質問"]
    };
    public Dictionary<string, string> Prompts { get; set; } = new();
    public bool CenterMainAnswers { get; set; }
    public bool CenterPopupAnswers { get; set; }
    public int AnswerSeconds { get; set; } = 30;
    public int? PopupTransparency { get; set; }
    public int PopupOpacity { get; set; } = 100;
    public int ScrollSpeed { get; set; } = 24;
    public bool AutoScroll { get; set; } = true;
    public string Custom { get; set; } = "";
    public string Options { get; set; } = """
        {
          "Trigger": "final", "Keyword": "", "Seconds": 10, "History": 4,
          "Tokens": 512, "Timeout": 40, "Retries": 1, "Stream": true,
          "Temperature": null, "Reasoning": "",
          "InputPrice": 0, "OutputPrice": 0, "CachePrice": 0, "Budget": 0
        }
        """;

    internal static string Extract(string path)
    {
        if (new FileInfo(path).Length > 32_000_000) throw new InvalidDataException();
        string text;
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".pdf":
                using (var pdf = UglyToad.PdfPig.PdfDocument.Open(path))
                    text = string.Join("\n", pdf.GetPages().Select(p => p.Text));
                break;
            case ".pptx":
            case ".docx":
                using (var zip = ZipFile.OpenRead(path))
                {
                    var parts = zip.Entries.Where(e => e.FullName == "word/document.xml" ||
                        System.Text.RegularExpressions.Regex.IsMatch(e.FullName, @"^ppt/slides/slide\d+\.xml$")).ToArray();
                    if (parts.Sum(e => e.Length) > 32_000_000) throw new InvalidDataException();
                    var buffer = new StringBuilder();
                    foreach (var part in parts.OrderBy(p => p.Name.Length).ThenBy(p => p.Name))
                    {
                        using var stream = part.Open();
                        using var reader = System.Xml.XmlReader.Create(stream, new() { DtdProcessing = System.Xml.DtdProcessing.Prohibit });
                        foreach (var p in XDocument.Load(reader).Descendants().Where(n => n.Name.LocalName == "p"))
                            buffer.AppendLine(string.Concat(p.Descendants().Where(n => n.Name.LocalName == "t").Select(n => n.Value)));
                    }
                    text = buffer.ToString();
                }
                break;
            default: text = File.ReadAllText(path, new UTF8Encoding(false, true)); break;
        }
        return string.IsNullOrWhiteSpace(text) || text.Length > 500_000 ? throw new InvalidDataException() : text;
    }
}
