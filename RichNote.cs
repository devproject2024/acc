using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace TradingWorkspace;

internal static class RichNote
{
    private static readonly FontFamily MonoFont = new("Consolas");

    public static FlowDocument Render(string input)
    {
        var doc = new FlowDocument { FontSize = 15, PagePadding = new Thickness(0) };
        if (string.IsNullOrWhiteSpace(input)) return doc;

        try
        {
            var xml = LooksLikeXml(input) ? SanitizeXml(input) : MarkdownToXml(input);
            using var sr = new StringReader(xml);
            using var reader = XmlReader.Create(sr, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = 24_000_000
            });
            var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
            if (root.Descendants().Any(e => e.Ancestors().Skip(200).Any()))
                throw new XmlException("Imported content is nested too deeply.");
            AddBlocks(doc.Blocks, root);
        }
        catch
        {
            doc.Blocks.Clear();
            try
            {
                var fallbackXml = MarkdownToXml(StripRawTags(input));
                using var sr = new StringReader(fallbackXml);
                using var reader = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
                AddBlocks(doc.Blocks, XElement.Load(reader, LoadOptions.PreserveWhitespace));
            }
            catch
            {
                doc.Blocks.Add(new Paragraph(new Run(input)) { Margin = new Thickness(0, 4, 0, 8) });
            }
        }
        return doc;
    }

    private static bool LooksLikeXml(string text)
    {
        var trimmed = text.TrimStart();
        return trimmed.StartsWith("<notes", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<doc", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<article", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<div", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<section", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<p", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<h1", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<h2", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<table", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("<pre", StringComparison.OrdinalIgnoreCase);    
    }

    private static string SanitizeXml(string raw)
    {
            var s = Regex.Replace(raw, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "");
            // Strip unrendered ChatGPT widget DSL tags if any leaked into text
            s = Regex.Replace(s, @"</?(?:card|box|row|col|spacer|popover|popover-trigger|popover-content|stack|badge|pill|caption|icon|slider|knob)\b[^>]*>", "", RegexOptions.IgnoreCase);
            // Self-close common HTML void tags
            s = Regex.Replace(s, @"<(br|hr|img|input)(\s[^>]*)?(?<!/)>", "<$1$2/>", RegexOptions.IgnoreCase);
            // Escape stray ampersands not part of a valid XML entity
            s = Regex.Replace(s, @"&(?!(?:amp|lt|gt|quot|apos|#\d+|#x[0-9a-fA-F]+);)", "&amp;");
            var trimmed = s.TrimStart();
            if (!trimmed.StartsWith("<notes", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("<doc", StringComparison.OrdinalIgnoreCase))
                s = $"<doc>{s}</doc>";
            return s;
    }

    private static string StripRawTags(string raw) =>
        Regex.Replace(raw, @"<[^>]+>", " ").Trim();

    // -------------------------------------------------------------------------
    // Block Renderer
    // -------------------------------------------------------------------------
    private static void AddBlocks(BlockCollection blocks, XElement element)
    {
        Paragraph? paragraph = null;
        foreach (var node in element.Nodes())
        {
            if (node is XElement child && child.Name.LocalName is
                "article" or "section" or "div" or "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                or "pre" or "blockquote" or "ul" or "ol" or "table" or "hr" or "figure" or "details" or "dl")
            {
                paragraph = null;
                AddBlock(blocks, child);
                continue;
            }
            if (paragraph is null && node is XText text && string.IsNullOrWhiteSpace(text.Value)) continue;
            if (paragraph is null)
            {
                paragraph = new Paragraph { Margin = new Thickness(0, 3, 0, 10) };
                blocks.Add(paragraph);
            }
            AddInline(paragraph.Inlines, node);
        }
    }

    private static void AddBlock(BlockCollection blocks, XElement child)
    {
        switch (child.Name.LocalName)
        {
            case "hr":
                blocks.Add(new BlockUIContainer(new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(Color.FromArgb(90, 148, 163, 184)),
                    Margin = new Thickness(0, 10, 0, 14)
                }) { Margin = new Thickness(0) });
                break;

            case "ul":
            case "ol":
                if ((string?)child.Attribute("data-checklist") == "true")
                {
                    RenderChecklist(blocks, child);
                    break;
                }
                var list = new List
                {
                    MarkerStyle = child.Name.LocalName == "ol" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(0, 4, 0, 12),
                    Padding = new Thickness(22, 0, 0, 0)
                };
                foreach (var entry in child.Elements("li"))
                {
                    var item = new ListItem();
                    AddBlocks(item.Blocks, entry);
                    list.ListItems.Add(item);
                }
                blocks.Add(list);
                break;

            case "dl":
                var dlSection = new Section { Margin = new Thickness(0, 6, 0, 12) };
                foreach (var item in child.Elements())
                {
                    if (item.Name.LocalName == "dt")
                    {
                        var dt = new Paragraph { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 2) };
                        foreach (var n in item.Nodes()) AddInline(dt.Inlines, n);
                        dlSection.Blocks.Add(dt);
                    }
                    else if (item.Name.LocalName == "dd")
                    {
                        var dd = new Paragraph { Margin = new Thickness(18, 0, 0, 6) };
                        foreach (var n in item.Nodes()) AddInline(dd.Inlines, n);
                        dlSection.Blocks.Add(dd);
                    }
                }
                blocks.Add(dlSection);
                break;

            case "details":
                RenderDetails(blocks, child);
                break;

            case "table":
                RenderTable(blocks, child);
                break;

            case "pre":
                RenderCodeBlock(blocks, child);
                break;

            case "article":
            case "section":
            case "div":
            case "figure":
            case "blockquote":
                RenderContainer(blocks, child);
                break;

            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                var heading = new Paragraph
                {
                    FontWeight = FontWeights.SemiBold,
                    FontSize = child.Name.LocalName switch
                    {
                        "h1" => 26,
                        "h2" => 21,
                        "h3" => 17.5,
                        "h4" => 15.5,
                        "h5" => 14.5,
                        _ => 13.5
                    },
                    Margin = child.Name.LocalName is "h1" or "h2"
                        ? new Thickness(0, 16, 0, 8)
                        : new Thickness(0, 12, 0, 6)
                };
                if (child.Name.LocalName is "h1" or "h2")
                {
                    heading.BorderBrush = new SolidColorBrush(Color.FromArgb(60, 148, 163, 184));
                    heading.BorderThickness = new Thickness(0, 0, 0, 1);
                    heading.Padding = new Thickness(0, 0, 0, 4);
                }
                foreach (var n in child.Nodes()) AddInline(heading.Inlines, n);
                blocks.Add(heading);
                break;

            default:
                var p = new Paragraph { Margin = new Thickness(0, 3, 0, 10), LineHeight = 23 };
                foreach (var n in child.Nodes()) AddInline(p.Inlines, n);
                blocks.Add(p);
                break;
        }
    }

    private static void RenderChecklist(BlockCollection blocks, XElement ul)
    {
        var section = new Section { Margin = new Thickness(0, 4, 0, 12) };
        foreach (var li in ul.Elements("li"))
        {
            var isChecked = string.Equals((string?)li.Attribute("data-checked"), "true", StringComparison.OrdinalIgnoreCase);
            var labelText = li.Value.Trim();
            var cb = new CheckBox
            {
                IsChecked = isChecked,
                Content = new TextBlock { Text = labelText, TextWrapping = TextWrapping.Wrap },
                Margin = new Thickness(4, 3, 0, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            section.Blocks.Add(new BlockUIContainer(cb) { Margin = new Thickness(0, 1, 0, 1) });
        }
        blocks.Add(section);
    }

    private static void RenderDetails(BlockCollection blocks, XElement details)
    {
        var summaryEl = details.Element("summary");
        var headerText = summaryEl?.Value.Trim() ?? "Details";
        var bodyStack = new StackPanel { Margin = new Thickness(8, 6, 4, 4) };
        foreach (var node in details.Nodes())
        {
            if (node == summaryEl) continue;
            var txt = node is XElement el ? el.Value.Trim() : (node as XText)?.Value.Trim() ?? "";
            if (!string.IsNullOrWhiteSpace(txt))
            {
                bodyStack.Children.Add(new TextBlock
                {
                    Text = txt,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 4)
                });
            }
        }
        var expander = new Expander
        {
            Header = new TextBlock { Text = headerText, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap },
            Content = bodyStack,
            IsExpanded = true,
            Padding = new Thickness(10, 6, 10, 8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(90, 148, 163, 184)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(14, 148, 163, 184))
        };
        blocks.Add(new BlockUIContainer(expander) { Margin = new Thickness(0, 6, 0, 12) });
    }

    private static void RenderTable(BlockCollection blocks, XElement tableEl)
    {
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0, 8, 0, 16) };
        var group = new TableRowGroup();
        var rowIndex = 0;

        foreach (var row in tableEl.Descendants("tr"))
        {
            var tableRow = new TableRow();
            var isAlt = rowIndex > 0 && rowIndex % 2 == 0;
            foreach (var entry in row.Elements().Where(e => e.Name.LocalName is "td" or "th"))
            {
                var cell = new TableCell
                {
                    Padding = new Thickness(10, 7, 10, 7),
                    BorderThickness = new Thickness(0.5),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(180, 186, 198))
                };

                var alignAttr = ((string?)entry.Attribute("align") ?? (string?)entry.Attribute("style") ?? "").ToLowerInvariant();
                if (alignAttr.Contains("right")) cell.TextAlignment = TextAlignment.Right;
                else if (alignAttr.Contains("center")) cell.TextAlignment = TextAlignment.Center;

                if (entry.Name.LocalName == "th")
                {
                    cell.FontWeight = FontWeights.SemiBold;
                    cell.Background = new SolidColorBrush(Color.FromArgb(28, 99, 102, 241));
                }
                else if (isAlt)
                {
                    cell.Background = new SolidColorBrush(Color.FromArgb(12, 140, 140, 160));
                }

                AddBlocks(cell.Blocks, entry);
                tableRow.Cells.Add(cell);
            }
            group.Rows.Add(tableRow);
            rowIndex++;
        }
        table.RowGroups.Add(group);
        blocks.Add(table);
    }

    private static void RenderContainer(BlockCollection blocks, XElement child)
    {
        var section = new Section();

        if (child.Name.LocalName == "article")
        {
            var role = (string?)child.Attribute("data-role") ?? "";
            section.Padding = new Thickness(16, 12, 16, 14);
            section.Margin = new Thickness(0, 8, 0, 18);
            section.BorderThickness = new Thickness(3, 0, 0, 0);
            if (role == "user")
            {
                section.Background = new SolidColorBrush(Color.FromArgb(18, 99, 102, 241));
                section.BorderBrush = new SolidColorBrush(Color.FromRgb(99, 102, 241));
                section.Blocks.Add(new Paragraph(new Run("YOU"))
                {
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(99, 102, 241)),
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }
            else if (role == "assistant")
            {
                section.BorderBrush = new SolidColorBrush(Color.FromRgb(139, 92, 246));
                section.Blocks.Add(new Paragraph(new Run("CHATGPT"))
                {
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(124, 58, 237)),
                    Margin = new Thickness(0, 0, 0, 6)
                });
            }
        }
        else if ((string?)child.Attribute("data-math") == "true")
        {
            var formatted = FormatMath(child.Value.Trim());
            var mathPara = new Paragraph(new Run(formatted))
            {
                FontFamily = new FontFamily("Cambria Math, Segoe UI Symbol, Consolas"),
                FontSize = 15.5,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 8, 0, 12),
                Background = new SolidColorBrush(Color.FromArgb(18, 99, 102, 241)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 99, 102, 241)),
                BorderThickness = new Thickness(1)
            };
            blocks.Add(mathPara);
            return;
        }
        else if ((string?)child.Attribute("data-callout") == "true")
        {
            var kind = ((string?)child.Attribute("data-callout-type") ?? "info").ToLowerInvariant();
            var (accent, bg, badge) = kind switch
            {
                "tip" => (Color.FromRgb(16, 185, 129), Color.FromArgb(20, 16, 185, 129), "TIP"),
                "warning" => (Color.FromRgb(245, 158, 11), Color.FromArgb(22, 245, 158, 11), "WARNING"),
                "caution" or "danger" => (Color.FromRgb(239, 68, 68), Color.FromArgb(22, 239, 68, 68), "CAUTION"),
                "important" => (Color.FromRgb(139, 92, 246), Color.FromArgb(22, 139, 92, 246), "IMPORTANT"),
                "note" => (Color.FromRgb(59, 130, 246), Color.FromArgb(20, 59, 130, 246), "NOTE"),
                _ => (Color.FromRgb(139, 92, 246), Color.FromArgb(16, 124, 58, 237), "")
            };
            section.Padding = new Thickness(14, 10, 14, 10);
            section.Margin = new Thickness(0, 8, 0, 14);
            section.Background = new SolidColorBrush(bg);
            section.BorderBrush = new SolidColorBrush(accent);
            section.BorderThickness = new Thickness(3, 1, 1, 1);
            if (!string.IsNullOrEmpty(badge))
            {
                section.Blocks.Add(new Paragraph(new Run(badge))
                {
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(accent),
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }
        }
        else if (child.Name.LocalName == "blockquote")
        {
            // Check for GitHub/Obsidian [!NOTE] / [!TIP] / [!WARNING] / [!IMPORTANT] / [!CAUTION]
            var firstText = child.Value.TrimStart();
            var calloutMatch = Regex.Match(firstText, @"^\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*", RegexOptions.IgnoreCase);
            if (calloutMatch.Success)
            {
                var clone = new XElement("div", new XAttribute("data-callout", "true"),
                    new XAttribute("data-callout-type", calloutMatch.Groups[1].Value.ToLowerInvariant()),
                    firstText[calloutMatch.Length..]);
                RenderContainer(blocks, clone);
                return;
            }
            section.Padding = new Thickness(12, 4, 8, 4);
            section.Margin = new Thickness(0, 6, 0, 12);
            section.BorderBrush = new SolidColorBrush(Color.FromRgb(124, 58, 237));
            section.BorderThickness = new Thickness(3, 0, 0, 0);
            section.Background = new SolidColorBrush(Color.FromArgb(10, 124, 58, 237));
        }

        AddBlocks(section.Blocks, child);
        blocks.Add(section);
    }

    // -------------------------------------------------------------------------
    // Syntax-Highlighted Code Block Renderer
    // -------------------------------------------------------------------------
    private static void RenderCodeBlock(BlockCollection blocks, XElement pre)
    {
        var codeEl = pre.Element("code");
        var lang = (string?)pre.Attribute("data-lang")
            ?? (string?)codeEl?.Attribute("data-language")
            ?? (string?)codeEl?.Attribute("class")?.Value.Replace("language-", "")
            ?? "code";
        lang = string.IsNullOrWhiteSpace(lang) ? "code" : lang.Trim();
        var rawCode = (codeEl?.Value ?? pre.Value).TrimEnd('\r', '\n');

        var container = new Section
        {
            Background = new SolidColorBrush(Color.FromRgb(24, 24, 34)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(55, 58, 76)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 10, 0, 16)
        };

        // Language header badge
        container.Blocks.Add(new Paragraph(new Run(lang.ToUpperInvariant()))
        {
            FontFamily = MonoFont,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
            Margin = new Thickness(0, 0, 0, 6)
        });

        var codePara = new Paragraph
        {
            FontFamily = MonoFont,
            FontSize = 13,
            LineHeight = 19,
            Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
            Margin = new Thickness(0)
        };

        AppendHighlightedCode(codePara.Inlines, rawCode);
        container.Blocks.Add(codePara);
        blocks.Add(container);
    }

    private static readonly Regex CodeTokenRegex = new(
        @"(?<comment>//[^\n]*|#[^\n]*|/\*[\s\S]*?\*/)|" +
        @"(?<string>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|" +
        @"(?<keyword>\b(?:if|else|elif|for|while|return|def|class|import|from|as|try|except|finally|with|async|await|const|let|var|function|export|default|public|private|internal|static|void|int|float|double|string|bool|true|false|null|None|True|False|and|or|not|in|is|switch|case|break|continue|new|using|namespace|SELECT|FROM|WHERE|JOIN|GROUP BY|ORDER BY|INSERT|UPDATE|DELETE|indicator|strategy|input|plot|plotshape|alertcondition|ta|color|math|barstate|na)\b)|" +
        @"(?<number>\b\d+(?:\.\d+)?\b)",
        RegexOptions.Compiled);

    private static void AppendHighlightedCode(InlineCollection inlines, string code)
    {
        var lastIndex = 0;
        foreach (Match m in CodeTokenRegex.Matches(code))
        {
            if (m.Index > lastIndex)
                inlines.Add(new Run(code[lastIndex..m.Index]));

            var brush = m.Groups["comment"].Success ? new SolidColorBrush(Color.FromRgb(113, 128, 150))
                      : m.Groups["string"].Success ? new SolidColorBrush(Color.FromRgb(134, 239, 172))
                      : m.Groups["keyword"].Success ? new SolidColorBrush(Color.FromRgb(192, 132, 252))
                      : m.Groups["number"].Success ? new SolidColorBrush(Color.FromRgb(251, 191, 36))
                      : new SolidColorBrush(Color.FromRgb(226, 232, 240));

            inlines.Add(new Run(m.Value) { Foreground = brush });
            lastIndex = m.Index + m.Length;
        }
        if (lastIndex < code.Length)
            inlines.Add(new Run(code[lastIndex..]));
    }

    // -------------------------------------------------------------------------
    // Inline Renderer
    // -------------------------------------------------------------------------
    private static void AddInline(InlineCollection inlines, XNode node)
    {
        if (node is XText text)
        {
            AppendTextWithInlineMath(inlines, text.Value);
            return;
        }
        if (node is not XElement element) return;

        switch (element.Name.LocalName)
        {
            case "br":
                inlines.Add(new LineBreak());
                return;

            case "img":
                RenderImage(inlines, element);
                return;

            case "kbd":
                var kbdBorder = new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(30, 148, 163, 184)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                    BorderThickness = new Thickness(1, 1, 1, 2),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(2, 0, 2, 0),
                    Child = new TextBlock { Text = element.Value.Trim(), FontFamily = MonoFont, FontSize = 12 }
                };
                inlines.Add(new InlineUIContainer(kbdBorder) { BaselineAlignment = BaselineAlignment.Center });
                return;

            case "sup":
                var sup = new Span { FontSize = 11, BaselineAlignment = BaselineAlignment.Superscript };
                foreach (var c in element.Nodes()) AddInline(sup.Inlines, c);
                inlines.Add(sup);
                return;

            case "sub":
                var sub = new Span { FontSize = 11, BaselineAlignment = BaselineAlignment.Subscript };
                foreach (var c in element.Nodes()) AddInline(sub.Inlines, c);
                inlines.Add(sub);
                return;

            case "code":
                var codeText = element.Value;
                var isMath = (string?)element.Attribute("data-math") == "true"
                    || codeText.Contains(@"\frac") || codeText.Contains(@"\boxed") || codeText.Contains(@"\times");
                var codeSpan = new Span
                {
                    FontFamily = isMath ? new FontFamily("Cambria Math, Segoe UI Symbol, Consolas") : MonoFont,
                    Background = new SolidColorBrush(Color.FromArgb(24, 124, 58, 237))
                };
                codeSpan.Inlines.Add(new Run(isMath ? FormatMath(codeText) : codeText));
                inlines.Add(codeSpan);
                return;

            default:
                Span span = element.Name.LocalName switch
                {
                    "b" or "strong" => new Bold(),
                    "i" or "em" => new Italic(),
                    "u" => new Underline(),
                    "s" or "del" or "strike" => new Span { TextDecorations = TextDecorations.Strikethrough },
                    "mark" => new Span
                    {
                        Background = new SolidColorBrush(Color.FromRgb(254, 240, 138)),
                        Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59))
                    },
                    _ => new Span()
                };

                if (element.Name.LocalName == "a"
                    && Uri.TryCreate((string?)element.Attribute("href"), UriKind.Absolute, out var url)
                    && url.Scheme is "http" or "https")
                {
                    var link = new Hyperlink { NavigateUri = url };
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

    private static void RenderImage(InlineCollection inlines, XElement element)
    {
        var src = (string?)element.Attribute("src") ?? "";
        var alt = (string?)element.Attribute("alt") ?? "Image";
        var sep = src.IndexOf(',');
        if (sep > 0 && src.Length < 12_000_000)
        {
            var header = src[..sep].ToLowerInvariant();
            var isSupported = header is "data:image/png;base64" or "data:image/jpeg;base64"
                or "data:image/jpg;base64" or "data:image/webp;base64" or "data:application/octet-stream;base64";
            if (isSupported)
            {
                try
                {
                    var bytes = Convert.FromBase64String(src[(sep + 1)..]);
                    using var stream = new MemoryStream(bytes);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = stream;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();

                    var displayWidth = Math.Min(560, bitmap.PixelWidth > 0 ? bitmap.PixelWidth : 560);
                    var image = new Image
                    {
                        Source = bitmap,
                        Width = displayWidth,
                        MaxWidth = 560,
                        Stretch = Stretch.Uniform,
                        ToolTip = alt + " · Click to enlarge",
                        Cursor = Cursors.Hand,
                        Margin = new Thickness(0, 6, 0, 8)
                    };
                    RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                    image.MouseLeftButtonUp += (_, _) =>
                    {
                        var viewer = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                        RenderOptions.SetBitmapScalingMode(viewer, BitmapScalingMode.HighQuality);
                        new Window { Title = alt, Width = 1040, Height = 740, Content = viewer }.Show();
                    };
                    inlines.Add(new InlineUIContainer(image));
                    return;
                }
                catch { }
            }
        }
        inlines.Add(new Run("[" + alt + "]"));
    }

    // -------------------------------------------------------------------------
    // Math Formatter (LaTeX -> Clean Unicode)
    // -------------------------------------------------------------------------
    private static void AppendTextWithInlineMath(InlineCollection inlines, string text)
    {
        if (!text.Contains('$') && !text.Contains(@"\("))
        {
            inlines.Add(new Run(text));
            return;
        }
        var rx = new Regex(@"\$\$(.+?)\$\$|\$([^$\n]+?)\$|\\\((.+?)\\\)");
        var last = 0;
        foreach (Match m in rx.Matches(text))
        {
            if (m.Index > last) inlines.Add(new Run(text[last..m.Index]));
            var rawMath = m.Groups[1].Success ? m.Groups[1].Value
                        : m.Groups[2].Success ? m.Groups[2].Value
                        : m.Groups[3].Value;
            inlines.Add(new Run(FormatMath(rawMath))
            {
                FontFamily = new FontFamily("Cambria Math, Segoe UI Symbol, Consolas"),
                Background = new SolidColorBrush(Color.FromArgb(18, 99, 102, 241))
            });
            last = m.Index + m.Length;
        }
        if (last < text.Length) inlines.Add(new Run(text[last..]));
    }

    private static string FormatMath(string latex)
    {
        var s = latex.Trim();
        // Unwrap \boxed{...} and \text{...} / \mathrm{...}
        s = Regex.Replace(s, @"\\boxed\{([^{}]+)\}", "[ $1 ]");
        s = Regex.Replace(s, @"\\(?:text|mathrm|mathbf|operatorname)\{([^{}]*)\}", "$1");
        // Convert \frac{a}{b} (two passes for nested fractions)
        for (var i = 0; i < 2; i++)
            s = Regex.Replace(s, @"\\frac\{([^{}]+)\}\{([^{}]+)\}", "($1) / ($2)");
        s = Regex.Replace(s, @"\\sqrt\{([^{}]+)\}", "√($1)");

        var replacements = new (string From, string To)[]
        {
            (@"\times", "×"), (@"\cdot", "·"), (@"\div", "÷"), (@"\pm", "±"),
            (@"\leq", "≤"), (@"\le", "≤"), (@"\geq", "≥"), (@"\ge", "≥"),
            (@"\neq", "≠"), (@"\ne", "≠"), (@"\approx", "≈"), (@"\infty", "∞"),
            (@"\lfloor", "⌊"), (@"\rfloor", "⌋"), (@"\lceil", "⌈"), (@"\rceil", "⌉"),
            (@"\left", ""), (@"\right", ""), (@"\,", " "), (@"\;", " "), (@"\quad", "  "),
            (@"\rightarrow", "→"), (@"\to", "→"), (@"\Rightarrow", "⇒"),
            (@"\alpha", "α"), (@"\beta", "β"), (@"\gamma", "γ"), (@"\delta", "δ"),
            (@"\Delta", "Δ"), (@"\sigma", "σ"), (@"\mu", "μ"), (@"\pi", "π"),
            (@"\Sigma", "Σ"), (@"\sum", "Σ"), (@"\%", "%"), (@"\$", "$"),
            (@"^2", "²"), (@"^3", "³"), (@"^n", "ⁿ")
        };
        foreach (var (from, to) in replacements)
            s = s.Replace(from, to, StringComparison.Ordinal);

        s = s.Replace("{", "").Replace("}", "");
        return Regex.Replace(s, @"\s{2,}", " ").Trim();
    }

    // -------------------------------------------------------------------------
    // Full Advanced Markdown -> XML Converter (for raw MD notes / pastes)
    // -------------------------------------------------------------------------
    private static string MarkdownToXml(string md)
    {
        var lines = md.Replace("\r\n", "\n").Split('\n');
        var sb = new StringBuilder("<doc>");
        var i = 0;

        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed)) { i++; continue; }

            // Fenced code block ```lang
            if (trimmed.StartsWith("```"))
            {
                var lang = trimmed[3..].Trim();
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].TrimStart().StartsWith("```"))
                {
                    code.AppendLine(lines[i]);
                    i++;
                }
                i++;
                sb.Append($"<pre data-lang=\"{Esc(lang)}\">{Esc(code.ToString().TrimEnd())}</pre>");
                continue;
            }

            // Display math block $$ ... $$
            if (trimmed.StartsWith("$$"))
            {
                var math = new StringBuilder();
                if (trimmed.Length > 4 && trimmed.EndsWith("$$"))
                {
                    math.Append(trimmed[2..^2]);
                    i++;
                }
                else
                {
                    math.AppendLine(trimmed[2..]);
                    i++;
                    while (i < lines.Length && !lines[i].TrimEnd().EndsWith("$$"))
                    {
                        math.AppendLine(lines[i]);
                        i++;
                    }
                    if (i < lines.Length) { math.Append(lines[i].TrimEnd()[..^2]); i++; }
                }
                sb.Append($"<div data-math=\"true\">{Esc(math.ToString().Trim())}</div>");
                continue;
            }

            // Horizontal rule --- or ***
            if (Regex.IsMatch(trimmed, @"^(\-{3,}|\*{3,}|_{3,})$"))
            {
                sb.Append("<hr/>");
                i++;
                continue;
            }

            // Headings # to ######
            var hMatch = Regex.Match(trimmed, @"^(#{1,6})\s+(.+)$");
            if (hMatch.Success)
            {
                var level = hMatch.Groups[1].Value.Length;
                sb.Append($"<h{level}>{InlineMdToXml(hMatch.Groups[2].Value)}</h{level}>");
                i++;
                continue;
            }

            // Blockquote / Admonition > [!TIP]
            if (trimmed.StartsWith(">"))
            {
                var quoteLines = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith(">"))
                {
                    var q = lines[i].TrimStart()[1..];
                    quoteLines.Add(q.StartsWith(" ") ? q[1..] : q);
                    i++;
                }
                sb.Append($"<blockquote><p>{InlineMdToXml(string.Join("\n", quoteLines))}</p></blockquote>");
                continue;
            }

            // Markdown Table
            if (trimmed.Contains('|') && i + 1 < lines.Length && Regex.IsMatch(lines[i + 1].Trim(), @"^\|?[\s:-]+\|[\s|:-]+$"))
            {
                var headers = SplitTableRow(trimmed);
                var aligns = SplitTableRow(lines[i + 1].Trim()).Select(a =>
                    a.StartsWith(":") && a.EndsWith(":") ? "center" : a.EndsWith(":") ? "right" : "left").ToList();
                i += 2;
                sb.Append("<table><thead><tr>");
                for (var c = 0; c < headers.Count; c++)
                {
                    var al = c < aligns.Count ? aligns[c] : "left";
                    sb.Append($"<th align=\"{al}\">{InlineMdToXml(headers[c])}</th>");
                }
                sb.Append("</tr></thead><tbody>");
                while (i < lines.Length && lines[i].Trim().Contains('|'))
                {
                    var cells = SplitTableRow(lines[i].Trim());
                    sb.Append("<tr>");
                    for (var c = 0; c < cells.Count; c++)
                    {
                        var al = c < aligns.Count ? aligns[c] : "left";
                        sb.Append($"<td align=\"{al}\">{InlineMdToXml(cells[c])}</td>");
                    }
                    sb.Append("</tr>");
                    i++;
                }
                sb.Append("</tbody></table>");
                continue;
            }

            // Task list - [ ] / - [x]
            if (Regex.IsMatch(trimmed, @"^[-*+]\s+\[[ xX]\]\s+"))
            {
                sb.Append("<ul data-checklist=\"true\">");
                while (i < lines.Length)
                {
                    var tm = Regex.Match(lines[i].Trim(), @"^[-*+]\s+\[([ xX])\]\s+(.+)$");
                    if (!tm.Success) break;
                    var chk = tm.Groups[1].Value.Equals("x", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
                    sb.Append($"<li data-checked=\"{chk}\">{Esc(tm.Groups[2].Value)}</li>");
                    i++;
                }
                sb.Append("</ul>");
                continue;
            }

            // Unordered list
            if (Regex.IsMatch(trimmed, @"^[-*+]\s+"))
            {
                sb.Append("<ul>");
                while (i < lines.Length && Regex.IsMatch(lines[i].Trim(), @"^[-*+]\s+"))
                {
                    var content = Regex.Replace(lines[i].Trim(), @"^[-*+]\s+", "");
                    sb.Append($"<li>{InlineMdToXml(content)}</li>");
                    i++;
                }
                sb.Append("</ul>");
                continue;
            }

            // Ordered list
            if (Regex.IsMatch(trimmed, @"^\d+\.\s+"))
            {
                sb.Append("<ol>");
                while (i < lines.Length && Regex.IsMatch(lines[i].Trim(), @"^\d+\.\s+"))
                {
                    var content = Regex.Replace(lines[i].Trim(), @"^\d+\.\s+", "");
                    sb.Append($"<li>{InlineMdToXml(content)}</li>");
                    i++;
                }
                sb.Append("</ol>");
                continue;
            }

            // Normal paragraph
            sb.Append($"<p>{InlineMdToXml(trimmed)}</p>");
            i++;
        }

        sb.Append("</doc>");
        return sb.ToString();
    }

    private static List<string> SplitTableRow(string row)
    {
        var r = row.Trim();
        if (r.StartsWith("|")) r = r[1..];
        if (r.EndsWith("|")) r = r[..^1];
        return r.Split('|').Select(c => c.Trim()).ToList();
    }

    private static string InlineMdToXml(string text)
    {
        var s = Esc(text);
        s = Regex.Replace(s, @"`([^`]+)`", "<code>$1</code>");
        s = Regex.Replace(s, @"\*\*\*(.+?)\*\*\*", "<strong><em>$1</em></strong>");
        s = Regex.Replace(s, @"\*\*(.+?)\*\*", "<strong>$1</strong>");
        s = Regex.Replace(s, @"\*(.+?)\*", "<em>$1</em>");
        s = Regex.Replace(s, @"~~(.+?)~~", "<del>$1</del>");
        s = Regex.Replace(s, @"==(.+?)==", "<mark>$1</mark>");
        s = Regex.Replace(s, @"\^([^^]+)\^", "<sup>$1</sup>");
        s = Regex.Replace(s, @"\[([^\]]+)\]\((https?://[^)]+)\)", "<a href=\"$2\">$1</a>");
        s = s.Replace("\n", "<br/>");
        return s;
    }

    private static string Esc(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
