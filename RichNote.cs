using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace TradingWorkspace;

internal static class RichNote
{
    public static FlowDocument Render(string xml)
    {
        var doc = new FlowDocument { FontSize = 15, PagePadding = new Thickness(0) };
        if (string.IsNullOrWhiteSpace(xml)) return doc;

        try
        {
            var cleanXml = SanitizeXml(xml);
            using var input = new StringReader(cleanXml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = 24_000_000,
                CheckCharacters = false
            });
            var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            AddBlocks(doc.Blocks, root);
        }
        catch (Exception)
        {
            doc.Blocks.Clear();
            RenderPlainFallback(doc.Blocks, xml);
        }
        return doc;
    }

    private static string SanitizeXml(string raw)
    {
        var s = Regex.Replace(raw, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "");
        s = s.Replace("&nbsp;", " ");
        // Convert ChatGPT raw widget DSL tags (<box>, <card>, <popover>, <text>, sandbox images) into clean rendered blocks
        s = Regex.Replace(s, @"<p>\s*&lt;/?(box|card|row|col|spacer|icon|popover|popover-trigger|caption)\b[^&]*&gt;\s*</p>", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"&lt;text\b[^&]*&gt;(.*?)&lt;/text&gt;", "<strong>$1</strong>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"&lt;popover-content\b[^&]*&gt;(.*?)&lt;/popover-content&gt;", "</p><div data-callout=\"true\"><p>$1</p></div><p>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        s = Regex.Replace(s, @"&lt;/?(box|card|row|col|spacer|icon|popover|popover-trigger|caption)\b[^&]*&gt;", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"!\[([^\]]+)\]\(sandbox:[^)]+\)", "<em>[Chart: $1]</em>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\[([^\]]+)\]\(sandbox:[^)]+\)", "<em>[$1]</em>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"&(?!amp;|lt;|gt;|quot;|apos;|#\d+;|#x[0-9a-fA-F]+;)", "&amp;");
        s = Regex.Replace(s, @"<br\s*>", "<br/>", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"<hr\s*>", "<hr/>", RegexOptions.IgnoreCase);
        return s;
    }

    private static void RenderPlainFallback(BlockCollection blocks, string raw)
    {
        var withBreaks = Regex.Replace(raw, @"</(p|div|h[1-6]|li|tr|article|section|pre|blockquote)>|<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        var stripped = Regex.Replace(withBreaks, @"<[^>]+>", "");
        var decoded = WebUtility.HtmlDecode(stripped);
        var added = false;
        foreach (var line in decoded.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            blocks.Add(new Paragraph(new Run(trimmed)) { Margin = new Thickness(0, 3, 0, 8) });
            added = true;
        }
        if (!added) blocks.Add(new Paragraph(new Run("Empty note.")));
    }

    private static void AddBlocks(BlockCollection blocks, XElement element)
    {
        Paragraph? paragraph = null;
        foreach (var node in element.Nodes())
        {
            if (node is XElement child && child.Name.LocalName is "article" or "section" or "div" or "p" or "h1" or "h2" or "h3"
                or "h4" or "pre" or "blockquote" or "ul" or "ol" or "table" or "hr" or "figure")
            {
                paragraph = null;
                AddBlock(blocks, child);
                continue;
            }
            if (paragraph is null && node is XText text && string.IsNullOrWhiteSpace(text.Value)) continue;
            if (paragraph is null)
            {
                paragraph = new Paragraph();
                blocks.Add(paragraph);
            }
            AddInline(paragraph.Inlines, node);
        }
    }

    private static void AddBlock(BlockCollection blocks, XElement child)
    {
        switch (child.Name.LocalName)
        {
            case "ul":
            case "ol":
                // Render ChatGPT Pre-entry Checklists as real clickable WPF CheckBoxes
                var isChecklist = ((string?)child.Attribute("data-checklist") == "true") ||
                                  child.Elements("li").Any(li => li.Attribute("data-checked") is not null);
                if (isChecklist)
                {
                    var checklistSection = new Section
                    {
                        Padding = new Thickness(14, 10, 14, 10),
                        Margin = new Thickness(0, 6, 0, 14),
                        Background = new SolidColorBrush(Color.FromArgb(18, 124, 58, 237)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(90, 139, 92, 246)),
                        BorderThickness = new Thickness(1)
                    };
                    foreach (var entry in child.Elements("li"))
                    {
                        var isChecked = string.Equals((string?)entry.Attribute("data-checked"), "true", StringComparison.OrdinalIgnoreCase);
                        var cb = new CheckBox
                        {
                            IsChecked = isChecked,
                            Content = new TextBlock { Text = entry.Value.Trim(), TextWrapping = TextWrapping.Wrap, FontSize = 14 },
                            Margin = new Thickness(0, 2, 0, 4)
                        };
                        var p = new Paragraph { Margin = new Thickness(0, 2, 0, 4) };
                        p.Inlines.Add(new InlineUIContainer(cb));
                        checklistSection.Blocks.Add(p);
                    }
                    blocks.Add(checklistSection);
                    break;
                }

                var list = new List { MarkerStyle = child.Name.LocalName == "ol" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc, Margin = new Thickness(0, 4, 0, 12) };
                foreach (var entry in child.Elements("li"))
                {
                    var item = new ListItem();
                    AddBlocks(item.Blocks, entry);
                    list.ListItems.Add(item);
                }
                blocks.Add(list);
                break;

            case "table":
                var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 8, 0, 16) };
                var group = new TableRowGroup();
                var rowIndex = 0;
                foreach (var row in child.Descendants("tr"))
                {
                    var tableRow = new TableRow();
                    var isAltRow = rowIndex > 0 && rowIndex % 2 == 0;
                    foreach (var entry in row.Elements().Where(e => e.Name.LocalName is "td" or "th"))
                    {
                        var cell = new TableCell
                        {
                            Padding = new Thickness(10, 8, 10, 8),
                            BorderThickness = new Thickness(0.5),
                            BorderBrush = new SolidColorBrush(Color.FromRgb(188, 180, 198))
                        };
                        if (entry.Name.LocalName == "th")
                        {
                            cell.FontWeight = FontWeights.SemiBold;
                            cell.Background = new SolidColorBrush(Color.FromArgb(38, 124, 58, 237));
                        }
                        else if (isAltRow)
                        {
                            cell.Background = new SolidColorBrush(Color.FromArgb(14, 124, 58, 237));
                        }
                        AddBlocks(cell.Blocks, entry);
                        tableRow.Cells.Add(cell);
                    }
                    group.Rows.Add(tableRow);
                    rowIndex++;
                }
                table.RowGroups.Add(group);
                blocks.Add(table);
                break;

            case "pre":
                var lang = ((string?)child.Attribute("data-lang") ?? (string?)child.Attribute("data-language") ?? "CODE").ToUpperInvariant();
                var codeSection = new Section
                {
                    Background = new SolidColorBrush(Color.FromRgb(26, 24, 34)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(64, 58, 84)),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 10, 14, 14),
                    Margin = new Thickness(0, 10, 0, 16)
                };
                codeSection.Blocks.Add(new Paragraph(new Run(lang))
                {
                    FontSize = 10.5,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(167, 139, 250)),
                    Margin = new Thickness(0, 0, 0, 8)
                });
                codeSection.Blocks.Add(new Paragraph(new Run(child.Value))
                {
                    FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#JetBrains Mono"),
                    FontSize = 13.5,
                    Foreground = new SolidColorBrush(Color.FromRgb(244, 244, 248)),
                    Margin = new Thickness(0)
                });
                blocks.Add(codeSection);
                break;

            case "article":
            case "section":
            case "div":
            case "figure":
            case "blockquote":
                var section = new Section();
                if (child.Name.LocalName == "article")
                {
                    var role = (string?)child.Attribute("data-role") ?? "";
                    section.Padding = new Thickness(16, 12, 16, 14);
                    section.Margin = new Thickness(0, 8, 0, 18);
                    section.BorderThickness = new Thickness(3, 0, 0, 0);
                    if (role == "user")
                    {
                        section.Background = new SolidColorBrush(Color.FromArgb(24, 59, 130, 246));
                        section.BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246));
                        section.Blocks.Add(new Paragraph(new Run("YOU")) { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(96, 165, 250)), Margin = new Thickness(0, 0, 0, 6) });
                    }
                    else if (role == "assistant")
                    {
                        section.BorderBrush = new SolidColorBrush(Color.FromRgb(139, 92, 246));
                        section.Blocks.Add(new Paragraph(new Run("CHATGPT")) { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(167, 139, 250)), Margin = new Thickness(0, 0, 0, 6) });
                    }
                }
                if ((string?)child.Attribute("data-math") == "true")
                {
                    section.Padding = new Thickness(14, 10, 14, 10);
                    section.Margin = new Thickness(0, 8, 0, 14);
                    section.Background = new SolidColorBrush(Color.FromArgb(20, 99, 102, 241));
                    section.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 99, 102, 241));
                    section.BorderThickness = new Thickness(1);
                    section.FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#JetBrains Mono");
                }
                else if ((string?)child.Attribute("data-callout") == "true" || (string?)child.Attribute("data-widget") == "quiz")
                {
                    section.Padding = new Thickness(14);
                    section.Margin = new Thickness(0, 8, 0, 14);
                    section.Background = new SolidColorBrush(Color.FromArgb(22, 124, 58, 237));
                    section.BorderBrush = new SolidColorBrush(Color.FromRgb(139, 92, 246));
                    section.BorderThickness = new Thickness(1);
                    if ((string?)child.Attribute("data-widget") == "quiz")
                    {
                        section.Blocks.Add(new Paragraph(new Run("QUIZ / INTERACTIVE CHECK"))
                        {
                            FontSize = 10.5,
                            FontWeight = FontWeights.Bold,
                            Foreground = new SolidColorBrush(Color.FromRgb(167, 139, 250)),
                            Margin = new Thickness(0, 0, 0, 6)
                        });
                    }
                }
                if (child.Name.LocalName == "blockquote")
                {
                    section.Padding = new Thickness(14, 10, 14, 10);
                    section.Margin = new Thickness(0, 8, 0, 14);
                    section.Background = new SolidColorBrush(Color.FromArgb(18, 234, 40, 4));
                    section.BorderBrush = new SolidColorBrush(Color.FromRgb(234, 40, 4));
                    section.BorderThickness = new Thickness(3, 0, 0, 0);
                }
                if (child.Name.LocalName == "figure")
                {
                    section.Padding = new Thickness(12);
                    section.Margin = new Thickness(0, 8, 0, 14);
                    section.BorderBrush = new SolidColorBrush(Color.FromArgb(70, 160, 150, 180));
                    section.BorderThickness = new Thickness(1);
                }
                AddBlocks(section.Blocks, child);
                blocks.Add(section);
                break;

            default:
                var paragraph = new Paragraph { Margin = new Thickness(0, 3, 0, 10) };
                if (child.Name.LocalName is "h1" or "h2" or "h3" or "h4")
                {
                    paragraph.FontWeight = FontWeights.SemiBold;
                    paragraph.FontSize = child.Name.LocalName switch { "h1" => 28, "h2" => 22, "h3" => 18, _ => 16 };
                    paragraph.Margin = new Thickness(0, 12, 0, 8);
                }
                if (child.Name.LocalName == "hr") paragraph.Inlines.Add(new Run("────────────────────────"));
                foreach (var node in child.Nodes()) AddInline(paragraph.Inlines, node);
                blocks.Add(paragraph);
                break;
        }
    }

    private static void AddInline(InlineCollection inlines, XNode node)
    {
        if (node is XText text) { inlines.Add(new Run(text.Value)); return; }
        if (node is not XElement element) return;
        switch (element.Name.LocalName)
        {
            case "br":
                inlines.Add(new LineBreak());
                return;
            case "img":
                var src = (string?)element.Attribute("src") ?? "";
                var alt = (string?)element.Attribute("alt") ?? "Chart / Diagram";
                var separator = src.IndexOf(',');
                if (separator > 0 && src[..separator] is "data:image/png;base64" or "data:image/jpeg;base64" or "data:image/webp;base64" &&
                    src.Length < 10_000_000)
                {
                    try
                    {
                        using var stream = new MemoryStream(Convert.FromBase64String(src[(separator + 1)..]));
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.StreamSource = stream;
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        var image = new Image
                        {
                            Source = bitmap,
                            MaxWidth = 760,
                            Stretch = Stretch.Uniform,
                            ToolTip = alt + " · Click to enlarge",
                            Cursor = System.Windows.Input.Cursors.Hand
                        };
                        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                        image.MouseLeftButtonUp += (_, _) =>
                        {
                            var full = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                            RenderOptions.SetBitmapScalingMode(full, BitmapScalingMode.HighQuality);
                            new Window { Title = alt, Width = 1100, Height = 760, Content = full }.Show();
                        };
                        inlines.Add(new InlineUIContainer(image));
                        return;
                    }
                    catch (Exception error) when (error is FormatException or NotSupportedException or IOException or ArgumentException) { }
                }
                inlines.Add(new Run("[" + alt + "]"));
                return;
            default:
                Span span = element.Name.LocalName switch
                {
                    "b" or "strong" => new Bold(),
                    "i" or "em" => new Italic(),
                    "u" => new Underline(),
                    "s" or "del" or "strike" => new Span { TextDecorations = TextDecorations.Strikethrough },
                    "mark" => new Span { Background = new SolidColorBrush(Color.FromRgb(233, 213, 255)), Foreground = new SolidColorBrush(Color.FromRgb(46, 16, 101)) },
                    "code" => new Span { FontFamily = new FontFamily("Consolas"), Background = new SolidColorBrush(Color.FromArgb(28, 124, 58, 237)) },
                    _ => new Span()
                };
                if (element.Name.LocalName == "a" && Uri.TryCreate((string?)element.Attribute("href"), UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
                {
                    var link = new Hyperlink { NavigateUri = url };
                    if ((string?)element.Attribute("data-citation") == "true")
                    {
                        link.Background = new SolidColorBrush(Color.FromArgb(30, 124, 58, 237));
                        link.FontSize = 12;
                    }
                    link.RequestNavigate += (_, args) =>
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                        args.Handled = true;
                    };
                    span = link;
                }
                foreach (var child in element.Nodes()) AddInline(span.Inlines, child);
                inlines.Add(span);
                break;
        }
    }
}
