using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace NexaDock.UI.Behaviors;

/// <summary>
/// Lets a text box take pictures: Ctrl+V with a screenshot on the clipboard, or an image file dropped
/// on it, runs <see cref="CommandProperty"/> with the picture as PNG bytes. Text pastes as usual.
/// </summary>
public static class ImagePaste
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command", typeof(ICommand), typeof(ImagePaste), new PropertyMetadata(null, OnCommandChanged));

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff"];

    public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);

    public static void SetCommand(DependencyObject d, ICommand? v) => d.SetValue(CommandProperty, v);

    private static void OnCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        CommandManager.RemovePreviewCanExecuteHandler(box, OnCanPaste);
        CommandManager.RemovePreviewExecutedHandler(box, OnPaste);
        box.PreviewDragOver -= OnDragOver;
        box.PreviewDrop -= OnDrop;
        if (e.NewValue is null)
        {
            return;
        }

        CommandManager.AddPreviewCanExecuteHandler(box, OnCanPaste);
        CommandManager.AddPreviewExecutedHandler(box, OnPaste);
        box.AllowDrop = true;
        box.PreviewDragOver += OnDragOver;
        box.PreviewDrop += OnDrop;
    }

    private static void OnCanPaste(object sender, CanExecuteRoutedEventArgs e)
    {
        // A text box says it cannot paste when the clipboard holds no text: allow pictures too.
        if (e.Command == ApplicationCommands.Paste && ClipboardHasPicture())
        {
            e.CanExecute = true;
            e.Handled = true;
        }
    }

    private static void OnPaste(object sender, ExecutedRoutedEventArgs e)
    {
        if (e.Command != ApplicationCommands.Paste || sender is not DependencyObject d || GetCommand(d) is not { } command)
        {
            return;
        }

        try
        {
            if (Clipboard.ContainsText())
            {
                return; // ordinary text paste
            }

            var png = FromClipboard();
            if (png is not null)
            {
                e.Handled = true;
                if (command.CanExecute(png))
                {
                    command.Execute(png);
                }
            }
        }
        catch (Exception ex) when (ex is COMException or ExternalException or OutOfMemoryException)
        {
            // Another app holds the clipboard: nothing is pasted.
        }
    }

    private static bool ClipboardHasPicture()
    {
        try
        {
            return !Clipboard.ContainsText() && (Clipboard.ContainsImage() || ImageFiles(Clipboard.GetDataObject()).Any());
        }
        catch (Exception ex) when (ex is COMException or ExternalException)
        {
            return false;
        }
    }

    private static byte[]? FromClipboard()
    {
        var data = Clipboard.GetDataObject();
        if (data is null)
        {
            return null;
        }

        // Snipping Tool and browsers also put a PNG on the clipboard: keep it as it is (exact colours, alpha).
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream stream && stream.Length > 0)
        {
            return stream.ToArray();
        }

        if (Clipboard.ContainsImage() && Clipboard.GetImage() is { } image)
        {
            return Encode(image);
        }

        var file = ImageFiles(data).FirstOrDefault();
        return file is null ? null : FromFile(file);
    }

    private static IEnumerable<string> ImageFiles(IDataObject? data) =>
        data is not null && data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? files.Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && File.Exists(f))
            : [];

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        if (ImageFiles(e.Data).Any())
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        if (sender is not DependencyObject d || GetCommand(d) is not { } command)
        {
            return;
        }

        var files = ImageFiles(e.Data).ToList();
        if (files.Count == 0)
        {
            return;
        }

        e.Handled = true;
        foreach (var png in files.Select(FromFile).OfType<byte[]>())
        {
            if (command.CanExecute(png))
            {
                command.Execute(png);
            }
        }
    }

    private static byte[]? FromFile(string path)
    {
        try
        {
            if (string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            {
                return File.ReadAllBytes(path);
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            return Encode(image);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }

    private static byte[] Encode(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
