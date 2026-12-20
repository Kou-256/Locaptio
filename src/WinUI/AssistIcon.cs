using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using System.Xml.Linq;

namespace Locaptio.WinUI;

// 24 × 24 の単一パス SVG。WinUI のベクター描画を使い、テーマに合わせて線色を変更する。
public sealed class AssistIcon : Grid
{
    private static readonly Dictionary<string, string> paths = new();
    private readonly Microsoft.UI.Xaml.Shapes.Path glyph = new()
    {
        StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
    };

    public AssistIcon()
    {
        Width = Height = 18;
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(glyph);
        Children.Add(new Viewbox { Child = canvas });
        ActualThemeChanged += (_, _) => UpdateColor();
        UpdateColor();
    }

    private bool selected;
    internal void SetSelected(bool value) { selected = value; UpdateColor(); }
    private void UpdateColor() => glyph.Stroke = new SolidColorBrush(selected
        ? (ActualTheme == ElementTheme.Light ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black)
        : kind == "scroll" ? Microsoft.UI.Colors.White : ActualTheme == ElementTheme.Light
        ? Windows.UI.Color.FromArgb(255, 18, 91, 143) : Windows.UI.Color.FromArgb(255, 135, 211, 255));

    internal bool HasPath => glyph.Data is not null;
    private string kind = "";
    public string Kind
    {
        get => kind;
        set
        {
            if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiLetterLower)) return;
            kind = value;
            UpdateColor();
            if (!paths.TryGetValue(value, out var data))
            {
                var file = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", $"assist-{value}.svg");
                if (!File.Exists(file)) return;
                data = XElement.Load(file).Elements().Single().Attribute("d")!.Value;
                paths[value] = data;
            }
            // Geometry は複数の Path に同時に設定できないので、パス文字列だけを共有する。
            glyph.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);
        }
    }
}
