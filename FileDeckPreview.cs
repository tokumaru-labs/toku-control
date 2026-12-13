using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TokuControl;

internal static class FileDeckPreview
{
    static bool Picture(string kind) => kind is "PNG" or "JPG" or "JPEG" or "GIF" or "BMP";
    public static bool Supports(DeckItem item) => !item.Folder && (Picture(item.Kind) ||
        item.Kind is "TXT" or "MD" or "LOG" or "CSV" or "JSON" or "XML" or "YAML" or "YML" or "CS" or "INI" or "PS1" or "JS" or "CSS" or "HTML");

    public static async Task<FrameworkElement> Load(DeckItem item)
    {
        if (!Supports(item)) throw new IOException(UiLang.T("プレビュー対象外です。", "Preview is unavailable for this file type."));
        if (Picture(item.Kind))
        {
            var image = await Task.Run(() =>
            {
                using var stream = File.OpenRead(item.Path);
                if (stream.Length > 32 * 1024 * 1024) throw new IOException(UiLang.T("画像のプレビューは32 MBまでです。", "Image previews are limited to 32 MB."));
                var meta = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                if ((long)meta.PixelWidth * meta.PixelHeight > 48_000_000) throw new IOException(UiLang.T("画像の解像度が大きすぎます。", "Image resolution is too high for preview."));
                stream.Position = 0;
                var bitmap = new BitmapImage(); bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream;
                if (meta.PixelWidth >= meta.PixelHeight) bitmap.DecodePixelWidth = Math.Min(1600, meta.PixelWidth);
                else bitmap.DecodePixelHeight = Math.Min(1600, meta.PixelHeight);
                bitmap.EndInit(); bitmap.Freeze(); return bitmap;
            });
            return new Image { Source = image, Stretch = Stretch.Uniform, Margin = new Thickness(8) };
        }

        var text = await Task.Run(() =>
        {
            using var reader = new StreamReader(item.Path, Encoding.UTF8, true);
            const int limit = 64 * 1024;
            char[] chars = new char[limit + 1];
            int read = reader.ReadBlock(chars, 0, chars.Length);
            return new string(chars, 0, Math.Min(limit, read)) + (read > limit ? UiLang.T("\n… [先頭 64K 文字を表示]", "\n… [First 64K characters shown]") : "");
        });
        return new TextBox { Text = text, IsReadOnly = true, FontSize = 14, Background = Retro.Panel, Foreground = Retro.Text,
            BorderThickness = new Thickness(0), Padding = new Thickness(12), FontFamily = new FontFamily("Consolas, Yu Gothic UI"),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
}
