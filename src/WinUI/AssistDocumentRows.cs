using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Locaptio.WinUI;

public sealed partial class MainWindow
{
    private static readonly AssistSource[] DocumentGroups =
        [AssistSource.Personal, AssistSource.Company, AssistSource.Unclassified];

    private static void BuildDocumentRows(StackPanel rows, IEnumerable<AssistDoc> documents, AssistDoc? selected,
        Action<AssistDoc> choose, Action<AssistDoc, AssistSource> change)
    {
        var groups = documents.ToLookup(d => d.SourceType);
        rows.Children.Clear();
        foreach (var type in DocumentGroups)
        {
            var group = groups[type];
            rows.Children.Add(new TextBlock
            {
                Text = $"{AssistDoc.SourceLabel(type)}  ·  {group.Count()} 件",
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Margin = new Thickness(0, 6, 0, 2), TextAlignment = TextAlignment.Left
            });
            foreach (var doc in group)
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new());
                rows.Children.Add(row);
                var label = (doc.Shared ? $"共通［{doc.Profile}］ " : "") + doc.Name +
                    (doc.Enabled ? "" : "（使用しない）");
                var name = new Button
                {
                    Height = AssistControlHeight, MinWidth = 0, Padding = new Thickness(8, 0, 8, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Left }
                };
                if (doc == selected) name.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
                AutomationProperties.SetName(name, $"{label} の本文を表示");
                ToolTipService.SetToolTip(name, $"{label}  •  {doc.Text.Length:N0} 字");
                name.Click += (_, _) => choose(doc);
                row.Children.Add(name);
                foreach (var target in DocumentGroups)
                {
                    if (target == type) continue;
                    row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                    var move = AssistButton(target switch
                    {
                        AssistSource.Personal => "自分へ",
                        AssistSource.Company => "企業へ",
                        _ => "未分類へ"
                    });
                    move.Width = 92;
                    var hint = $"{label} を「{AssistDoc.SourceLabel(target)}」に変更" +
                        (doc.Shared ? "（全セッション）" : "");
                    AutomationProperties.SetName(move, hint);
                    ToolTipService.SetToolTip(move, hint);
                    Grid.SetColumn(move, row.ColumnDefinitions.Count - 1);
                    move.Click += (_, _) => change(doc, target);
                    row.Children.Add(move);
                }
            }
        }
    }
}
