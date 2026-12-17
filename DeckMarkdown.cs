using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TokuControl;

// A small, inert Markdown subset. Never turn file contents into XAML, HTML,
// images or navigable URIs. Keep large or pathological documents cheap to show.
internal static class DeckMarkdown
{
    static readonly FontFamily mono = new("Consolas, MS Gothic");

    internal static RichTextBox Render(string source)
    {
        var document = new FlowDocument { PagePadding = new Thickness(12), FontSize = 14,
            FontFamily = new FontFamily("Segoe UI, Yu Gothic UI"), Foreground = Retro.Text };
        bool code = false;
        int budget = 1400;
        using var lines = new System.IO.StringReader(source);
        while (lines.ReadLine() is string line)
        {
            if (--budget <= 0)
            {
                document.Blocks.Add(new Paragraph(new Run(line + "\n" + lines.ReadToEnd())) { FontFamily = mono });
                break;
            }
            if (line.StartsWith("```", StringComparison.Ordinal)) { code = !code; continue; }
            var block = new Paragraph { Margin = new Thickness(0, 0, 0, 5) };
            document.Blocks.Add(block);
            if (code)
            {
                block.FontFamily = mono; block.Foreground = Retro.Green;
                block.Margin = new Thickness(5, 0, 0, 1);
                block.Inlines.Add(new Run(line));
                continue;
            }
            if (line.Length == 0) { block.FontSize = 5; continue; }
            int h = 0;
            while (h < line.Length && line[h] == '#') h++;
            if (h is >= 1 and <= 6 && h < line.Length && line[h] == ' ')
            {
                block.FontSize = h == 1 ? 22 : h == 2 ? 18 : 16;
                block.FontWeight = FontWeights.Bold;
                block.Foreground = h == 1 ? Retro.Cyan : Retro.Green;
                line = line[(h + 1)..];
            }
            else if (line.StartsWith("- ") || line.StartsWith("* ") || line.StartsWith("+ "))
            {
                block.Inlines.Add(new Run("•  ") { Foreground = Retro.Cyan });
                line = line[2..]; block.Margin = new Thickness(7, 0, 0, 4);
            }
            else if (line.StartsWith("> "))
            {
                block.BorderBrush = Retro.Border; block.BorderThickness = new Thickness(2, 0, 0, 0);
                block.Padding = new Thickness(7, 0, 0, 0); line = line[2..];
            }
            int start = 0;
            for (int i = 0; i < line.Length && budget > 0; i++)
            {
                bool tick = line[i] == '`';
                if (!tick && !(line[i] == '*' && i + 1 < line.Length && line[i + 1] == '*')) continue;
                string mark = tick ? "`" : "**";
                int begin = i + mark.Length;
                int end = line.IndexOf(mark, begin, StringComparison.Ordinal);
                if (end < 0) break;
                if (start < i) block.Inlines.Add(new Run(line[start..i]));
                var span = new Run(line[begin..end]);
                if (tick) { span.Foreground = Retro.Amber; span.FontFamily = mono; }
                else span.FontWeight = FontWeights.Bold;
                block.Inlines.Add(span);
                start = end + mark.Length; i = start - 1; budget--;
            }
            if (start < line.Length) block.Inlines.Add(new Run(line[start..]));
        }
        return new RichTextBox(document) { IsReadOnly = true, IsDocumentEnabled = false, IsUndoEnabled = false,
            BorderThickness = new Thickness(0), Background = Retro.Panel, Foreground = Retro.Text,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
