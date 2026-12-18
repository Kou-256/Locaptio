using System.IO.Compression;
using Locaptio.WinUI;

internal static class AssistQuestionChecks
{
    public static void Run()
    {
        var temp = Directory.CreateTempSubdirectory("locaptio-qa-");
        try
        {
            var csv = Path.Combine(temp.FullName, "質問.csv");
            File.WriteAllText(csv, "質問,回答\r\n目的は？,\"数値は1,000。\r\n変更なし\"\r\n結果は？,30%削減\r\n");
            var rows = AssistQuestions.Import(csv);
            if (rows.Length != 2 || !rows[0].Answer.Contains("1,000") || !rows[0].Answer.Contains("変更なし"))
                throw new Exception("CSV quotes");
            var excel = Path.Combine(temp.FullName, "研究.xlsx");
            using (var zip = ZipFile.Open(excel, ZipArchiveMode.Create))
            {
                void Part(string name, string xml)
                {
                    using var writer = new StreamWriter(zip.CreateEntry("xl/" + name).Open());
                    writer.Write(xml);
                }
                Part("workbook.xml", "<workbook xmlns:r='urn:test'><sheets><sheet r:id='rId2'/></sheets></workbook>");
                Part("_rels/workbook.xml.rels", "<Relationships><Relationship Id='rId2' Target='worksheets/sheet2.xml'/></Relationships>");
                Part("sharedStrings.xml", "<sst><si><r><t>研究</t></r><r><t>目的</t></r></si></sst>");
                Part("worksheets/sheet2.xml", "<worksheet><sheetData><row><c r='A1' t='s'><v>0</v></c><c r='B1' t='inlineStr'><is><t>試行回数の削減</t></is></c></row></sheetData></worksheet>");
            }
            if (AssistQuestions.Import(excel).Single() != new AssistPair("研究目的","試行回数の削減")) throw new Exception("XLSX");
            try { AssistQuestions.Validate([rows[0],rows[0]]); throw new Exception("duplicate"); } catch (InvalidDataException) { }
            if (AssistQuestions.Draft("[{\"Question\":\"目的は？\",\"Answer\":\"試行回数の削減\"}]").Single().Question != "目的は？") throw new Exception("Draft");
            Console.WriteLine("PASS: quoted CSV, XLSX shared and inline text, duplicates and draft JSON");
        }
        finally { temp.Delete(true); }
    }
}
