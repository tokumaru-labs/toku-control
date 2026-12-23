using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TokuControl;

internal static partial class FileDeckPreview
{
    const int PdfEdge = 2048;
    const long AutomaticPdfLimit = 64L * 1024 * 1024;
    const FileAttributes Recall = (FileAttributes)(0x40000 | 0x400000);

    // Explicit Space/F3 may load cloud files, link targets and network paths.
    // Check the root before querying any metadata on an automatic selection.
    static void CheckAutomaticPath(string path, bool pdf)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\", StringComparison.Ordinal) ||
            new DriveInfo(full[..1]).DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new IOException(UiLang.T("共有先のファイルは F3 で表示します。", "Press F3 to preview a file on a shared drive."));
        var file = new FileInfo(full);
        var chain = new Stack<FileSystemInfo>();
        chain.Push(file);
        for (var dir = file.Directory; dir != null; dir = dir.Parent) chain.Push(dir);
        foreach (var entry in chain)
        {
            var flags = entry.Attributes;
            if (flags == (FileAttributes)(-1)) throw new FileNotFoundException();
            if ((flags & (FileAttributes.Offline | Recall)) != 0)
                throw new IOException(UiLang.T("オンライン専用です。F3 で読み込みます。", "Online only. Press F3 to load."));
            if ((flags & FileAttributes.ReparsePoint) != 0 && entry.LinkTarget != null)
                throw new IOException(UiLang.T("リンク先は F3 で表示します。", "Press F3 to preview the link target."));
        }
        if (pdf) CheckAutomaticPdfSize(file.Length);
    }

    static void CheckAutomaticPdfSize(long length)
    {
        if (length > AutomaticPdfLimit)
            throw new IOException(UiLang.T("64 MiB を超える PDF は F3 で表示します。", "Press F3 to preview a PDF larger than 64 MiB."));
    }

    internal static bool Picture(string kind) => kind is "PNG" or "JPG" or "JPEG" or "GIF" or "BMP"
        or "JFIF" or "WEBP" or "HEIC" or "HEIF" or "TIF" or "TIFF" or "AVIF" or "ICO";
    public static bool Supports(DeckItem item) => !item.Folder && (Picture(item.Kind) ||
        item.Kind is "PDF" or "TXT" or "MD" or "MARKDOWN" or "LOG" or "CSV" or "JSON" or "XML" or "YAML" or "YML" or "CS" or "INI" or "PS1" or "JS" or "CSS" or "HTML");

    // Decode one document at a time. Selection changes cancel queued reads, including
    // clicks that arrive while the native PDF renderer is finishing another page.
    static readonly SemaphoreSlim decoder = new(1, 1);
    internal sealed record Page(FrameworkElement View, uint Count = 1);

    public static async Task<Page> Load(DeckItem item, uint page, bool automatic, CancellationToken token)
    {
        if (!Supports(item)) throw new IOException(UiLang.T("プレビュー対象外です。", "Preview is unavailable for this file type."));
        await decoder.WaitAsync(token);
        try
        {
            var data = await Task.Run(async () =>
            {
                if (automatic) CheckAutomaticPath(item.Path, item.Kind == "PDF");
                token.ThrowIfCancellationRequested();
                if (item.Kind == "PDF") return Pdf(item.Path, page, token);
                using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read,
                    Picture(item.Kind) ? FileShare.Read : FileShare.ReadWrite | FileShare.Delete);
                if (Picture(item.Kind)) return new Content(Image: DecodeImage(stream));
                using var reader = new StreamReader(stream, Encoding.UTF8, true);
                const int limit = 64 * 1024;
                char[] chars = new char[limit + 1];
                int read = await reader.ReadBlockAsync(chars.AsMemory(), token);
                return new Content(Text: new string(chars, 0, Math.Min(limit, read)) +
                    (read > limit ? UiLang.T("\n… [先頭 64K 文字を表示]", "\n… [First 64K characters shown]") : ""));
            }, token);
            token.ThrowIfCancellationRequested();
            if (data.Image != null)
                return new(new Image { Source = data.Image, Stretch = Stretch.Uniform }, data.Count);
            if (item.Kind is "MD" or "MARKDOWN") return new(DeckMarkdown.Render(data.Text!));
            return new(new TextBox { Text = data.Text, IsReadOnly = true, FontSize = 14, Background = Retro.Panel, Foreground = Retro.Text,
                BorderThickness = new Thickness(0), Padding = new Thickness(10), FontFamily = new FontFamily("Consolas, Yu Gothic UI"),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        finally { decoder.Release(); }
    }

    sealed record Content(BitmapSource? Image = null, uint Count = 1, string? Text = null);

    static BitmapImage DecodeImage(Stream stream)
    {
        if (stream.Length > 32 * 1024 * 1024) throw new IOException(UiLang.T("画像のプレビューは32 MBまでです。", "Image previews are limited to 32 MB."));
        var meta = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
        if ((long)meta.PixelWidth * meta.PixelHeight > 48_000_000) throw new IOException(UiLang.T("画像の解像度が大きすぎます。", "Image resolution is too high for preview."));
        stream.Position = 0;
        var bitmap = new BitmapImage(); bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream;
        if (meta.PixelWidth >= meta.PixelHeight) bitmap.DecodePixelWidth = Math.Min(2048, meta.PixelWidth);
        else bitmap.DecodePixelHeight = Math.Min(2048, meta.PixelHeight);
        bitmap.EndInit(); bitmap.Freeze(); return bitmap;
    }

    [DllImport("DeckPdf.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    static extern int RenderDeckPage(string path, uint index, uint edge, [Out] byte[] pixels,
        int capacity, out int width, out int height, out uint count);

    static Content Pdf(string path, uint index, CancellationToken token)
    {
        var pixels = ArrayPool<byte>.Shared.Rent(PdfEdge * PdfEdge * 4);
        try
        {
            int result = RenderDeckPage(path, index, PdfEdge, pixels, pixels.Length, out int width, out int height, out uint count);
            token.ThrowIfCancellationRequested();
            Marshal.ThrowExceptionForHR(result);
            if (index >= count || width is < 1 or > PdfEdge || height is < 1 or > PdfEdge ||
                (long)width * height * 4 > pixels.Length)
                throw new InvalidDataException(UiLang.T("PDF の描画結果が不正です。", "Invalid PDF render result."));
            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, checked(width * 4));
            bitmap.Freeze();
            return new Content(bitmap, count);
        }
        finally { ArrayPool<byte>.Shared.Return(pixels, clearArray: true); }
    }
}
