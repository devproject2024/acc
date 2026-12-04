using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TradingWorkspace;

// Runs on a real Windows runner, including rich-content persistence and all theme layouts.
internal static class DesktopSmoke
{
    public static void Run()
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var bitmap = new RenderTargetBitmap(40, 30, 96, 96, PixelFormats.Pbgra32);
        using var image = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(image);
        var rich = "<notes><article data-role='user'><p>Check NIFTY setup</p></article><article data-role='assistant'><h2>Risk Plan</h2><p><strong>Position plan</strong> with <s>old</s> <mark>updated</mark> target.</p><div data-callout='true'><p>Quiz: Option A selected</p></div><table><tr><th>Risk</th><td>Low</td></tr></table><img alt='Chart' src='data:image/png;base64," + Convert.ToBase64String(image.ToArray()) + "'/></article></notes>";
        var note = new Note(Guid.NewGuid().ToString(), "inbox", "Smoke", "", rich, "https://chatgpt.com/c/smoke", now, now);
        var document = RichNote.Render(rich);
        if (!new TextRange(document.ContentStart, document.ContentEnd).Text.Contains("Position plan")) throw new Exception("Import lost text");
        if (!Descendants(document).OfType<Image>().Any()) throw new Exception("Import lost chart image");
        using var rtf = new MemoryStream();
        new TextRange(document.ContentStart, document.ContentEnd).Save(rtf, DataFormats.Rtf);
        rtf.Position = 0;
        var restored = new FlowDocument();
        new TextRange(restored.ContentStart, restored.ContentEnd).Load(rtf, DataFormats.Rtf);
        if (!Descendants(restored).OfType<Image>().Any()) throw new Exception("RTF round trip lost chart image");
        if (!Descendants(restored).OfType<Table>().Any()) throw new Exception("RTF round trip lost table");
        var store = new Store();
        store.Save(note);
        store.Save(note with { Body = "rtf:v1:" + Convert.ToBase64String(rtf.ToArray()) });
        if (!store.Notes().Any(item => item.Id == note.Id && item.Body.StartsWith("rtf:v1:"))) throw new Exception("Rich note persistence failed");
        var window = new MainWindow(startBridge: false);
        window.Show();
        var navigate = typeof(MainWindow).GetMethod("Navigate", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var theme = typeof(MainWindow).GetMethod("ApplyTheme", BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var name in new[] { "Notatify Light", "Warm Cream", "Dark", "Midnight Slate" })
        {
            theme.Invoke(window, [name]);
            foreach (var page in new[] { "Home", "Notes", "Saved Img", "Settings" })
            {
                navigate.Invoke(window, [page]);
                window.UpdateLayout();
                if (page == "Notes" && !Descendants(window).OfType<RichTextBox>().Any()) throw new Exception("Notes editor missing");
            }
        }
        window.Close();
        store.DeleteNote(note.Id);
    }

    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
