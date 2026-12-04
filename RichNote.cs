using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    // IMPORTANT: Never use Color.FromArgb with alpha < 255 in FlowDocument!
    // WPF DataFormats.Rtf strips alpha channels during save/load & PDF Print(),
    // turning faint translucent tints into solid dark/bright colors.
    // All brushes below use pure opaque Color.FromRgb values.
    private static SolidColorBrush Brush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly SolidColorBrush InkPrimary = Brush(15, 23, 42);       // #0F172A
    private static readonly SolidColorBrush InkSecondary = Brush(71, 85, 105);    // #475569
    private static readonly SolidColorBrush InkIndigo = Brush(55, 48, 163);       // #3730A3
    private static readonly SolidColorBrush InkViolet = Brush(109, 40, 217);      // #6D28D9
    private static readonly SolidColorBrush InkSuccess = Brush(21, 128, 61);      // #15803D

    private static readonly SolidColorBrush SurfaceCard = Brush(248, 250, 252);   // #F8FAFC
    private static readonly SolidColorBrush SurfaceHeader = Brush(238, 242, 255); // #EEF2FF
    private static readonly SolidColorBrush SurfaceMath = Brush(245, 243, 255);   // #F5F3FF
    private static readonly SolidColorBrush SurfaceCode = Brush(241, 245, 249);   // #F1F5F9
    private static readonly SolidColorBrush SurfaceMark = Brush(254, 240, 138);   // #FEF08A
    private static readonly SolidColorBrush SurfaceWhite = Brush(255, 255, 255);  // #FFFFFF

    private static readonly SolidColorBrush BorderSubtle = Brush(203, 213, 225);  // #CBD5E1
    private static readonly SolidColorBrush BorderIndigo = Brush(99, 102, 241);   // #6366F1
    private static readonly SolidColorBrush BorderViolet = Brush(167, 139, 250);  // #A78BFA

    private static readonly FontFamily CodeFont = new("Consolas, Courier New");
    private static readonly FontFamily MathFont = new("Cambria Math, Segoe UI");

    public static FlowDocument Render(string content)
    {
        var doc = new FlowDocument
        {
            FontSize = 14.5,
            LineHeight = 22,
            PagePadding = new Thickness(0)
        };

        if (string.IsNullOrWhiteSpace(content))
            return doc;

        var trimmed = content.Trim();
        if (LooksLikeXml(trimmed))
        {
            try
            {
                var cleanXml = SanitizeXml(trimmed);
                using var input = new StringReader(cleanXml);
                using var reader = XmlReader.Create(input, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    MaxCharactersInDocument = 32_000_000
                });
                var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
                if (root.Descendants().Any(element => element.Ancestors().Skip(220).Any()))
                    throw new XmlException("Imported content is nested too deeply.");
                AddBlocks(doc.Blocks, root);
                if (doc.Blocks.Count > 0)
                    return doc;
            }
            catch (XmlException)
            {
                doc.Blocks.Clear();
            }
        }

        RenderMarkdown(doc.Blocks, trimmed);
        return doc;
    }

    private static bool LooksLikeXml(string text)
    {
        if (!text.StartsWith('<')) return false;
        return Regex.IsMatch(
            text,
            @"^<(?:notes|article|section|div|p|h[1-6]|ul|ol|table|pre|blockquote|figure|img)\b",
            RegexOptions.IgnoreCase);
    }

    private static string SanitizeXml(string xml)
    {
        var cleaned = Regex.Replace(xml, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "");
        // Fix any unescaped ampersands that are not valid XML entities
        cleaned = Regex.Replace(cleaned, @"&(?!amp;|lt;|gt;|quot;|apos;|#\d+;|#x[0-9a-fA-F]+;)", "&amp;");
        return cleaned;
    }

    private static void AddBlocks(BlockCollection blocks, XElement element)
    {
        Paragraph? paragraph = null;
        foreach (var node in element.Nodes())
        {
            if (node is XElement child && child.Name.LocalName is
                "notes" or "article" or "section" or "div" or "p" or "h1" or "h2" or "h3"
                or "h4" or "h5" or "h6" or "pre" or "blockquote" or "ul" or "ol" or "table"
                or "hr" or "figure")
            {
                paragraph = null;
                AddBlock(blocks, child);
                continue;
            }

            if (paragraph is null && node is XText text && string.IsNullOrWhiteSpace(text.Value))
                continue;

            if (paragraph is null)
            {
                paragraph = new Paragraph { Margin = new Thickness(0, 3, 0, 8) };
                blocks.Add(paragraph);
            }
            AddInline(paragraph.Inlines, node);
        }
    }

    private static void AddBlock(BlockCollection blocks, XElement child)
    {
        switch (child.Name.LocalName)
        {
            case "notes":
                AddBlocks(blocks, child);
                break;

            case "ul":
            case "ol":
                RenderList(blocks, child);
                break;

            case "table":
                RenderTable(blocks, child);
                break;

            case "pre":
                RenderCodeBlock(blocks, child.Value, (string?)child.Attribute("data-lang") ?? "");
                break;

            case "blockquote":
                RenderBox(blocks, child, SurfaceCard, BorderIndigo, new Thickness(3, 0, 0, 0), italic: true);
                break;

            case "hr":
                blocks.Add(new Paragraph(new Run("────────────────────────────────────────"))
                {
                    Foreground = BorderSubtle,
                    FontSize = 11,
                    Margin = new Thickness(0, 8, 0, 10)
                });
                break;

            case "article":
                RenderArticle(blocks, child);
                break;

            case "div":
                if ((string?)child.Attribute("data-math") == "true")
                {
                    RenderMathBox(blocks, child.Value);
                }
                else if ((string?)child.Attribute("data-callout") == "true")
                {
                    RenderBox(blocks, child, SurfaceCard, BorderSubtle, new Thickness(1), italic: false, leftAccent: BorderIndigo);
                }
                else
                {
                    AddBlocks(blocks, child);
                }
                break;

            case "section":
            case "figure":
                AddBlocks(blocks, child);
                break;

            case "h1":
            case "h2":
            case "h3":
            case "h4":
            case "h5":
            case "h6":
                var heading = new Paragraph
                {
                    FontWeight = FontWeights.SemiBold,
                    FontSize = child.Name.LocalName switch
                    {
                        "h1" => 24,
                        "h2" => 19.5,
                        "h3" => 16.5,
                        _ => 15
                    },
                    Margin = child.Name.LocalName switch
                    {
                        "h1" => new Thickness(0, 16, 0, 8),
                        "h2" => new Thickness(0, 14, 0, 6),
                        _ => new Thickness(0, 10, 0, 5)
                    }
                };
                foreach (var node in child.Nodes()) AddInline(heading.Inlines, node);
                blocks.Add(heading);
                break;

            default:
                var p = new Paragraph { Margin = new Thickness(0, 3, 0, 9) };
                foreach (var node in child.Nodes()) AddInline(p.Inlines, node);
                if (p.Inlines.Count > 0)
                    blocks.Add(p);
                break;
        }
    }

    private static void RenderArticle(BlockCollection blocks, XElement article)
    {
        var role = ((string?)article.Attribute("data-role") ?? "").ToLowerInvariant();
        if (role is "user" or "assistant")
        {
            var label = role == "user" ? "YOU" : "CHATGPT";
            var accent = role == "user" ? InkIndigo : InkViolet;
            var header = new Paragraph(new Run(label))
            {
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = accent,
                Margin = new Thickness(0, 14, 0, 4)
            };
            blocks.Add(header);
        }

        AddBlocks(blocks, article);
    }

    private static void RenderList(BlockCollection blocks, XElement listEl)
    {
        var isChecklist = (string?)listEl.Attribute("data-checklist") == "true";
        if (isChecklist)
        {
            foreach (var entry in listEl.Elements("li"))
            {
                var isChecked = (string?)entry.Attribute("data-checked") == "true";
                var p = new Paragraph { Margin = new Thickness(8, 2, 0, 4) };
                p.Inlines.Add(new Run(isChecked ? "☑ " : "☐ ")
                {
                    FontWeight = FontWeights.Bold,
                    Foreground = isChecked ? InkSuccess : InkSecondary
                });
                foreach (var node in entry.Nodes()) AddInline(p.Inlines, node);
                blocks.Add(p);
            }
            return;
        }

        var list = new List
        {
            MarkerStyle = listEl.Name.LocalName == "ol" ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(18, 4, 0, 10)
        };
        foreach (var entry in listEl.Elements("li"))
        {
            var item = new ListItem();
            AddBlocks(item.Blocks, entry);
            list.ListItems.Add(item);
        }
        if (list.ListItems.Count > 0)
            blocks.Add(list);
    }

    private static void RenderTable(BlockCollection blocks, XElement tableEl)
    {
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 8, 0, 14),
            BorderThickness = new Thickness(0.75),
            BorderBrush = BorderSubtle
        };

        var group = new TableRowGroup();
        int rowIndex = 0;
        foreach (var row in tableEl.Descendants("tr"))
        {
            var tableRow = new TableRow();
            bool isHeaderRow = row.Elements().All(e => e.Name.LocalName == "th");
            foreach (var entry in row.Elements().Where(e => e.Name.LocalName is "td" or "th"))
            {
                bool isTh = entry.Name.LocalName == "th";
                var cell = new TableCell
                {
                    Padding = new Thickness(9, 6, 9, 6),
                    BorderThickness = new Thickness(0.5),
                    BorderBrush = BorderSubtle,
                    Foreground = InkPrimary,
                    Background = isTh
                        ? SurfaceHeader
                        : (rowIndex % 2 == 1 ? SurfaceCard : SurfaceWhite)
                };
                if (isTh)
                {
                    cell.FontWeight = FontWeights.SemiBold;
                    cell.Foreground = InkIndigo;
                }
                AddBlocks(cell.Blocks, entry);
                if (cell.Blocks.Count == 0)
                    cell.Blocks.Add(new Paragraph(new Run("")) { Margin = new Thickness(0) });
                tableRow.Cells.Add(cell);
            }
            if (tableRow.Cells.Count > 0)
            {
                group.Rows.Add(tableRow);
                if (!isHeaderRow) rowIndex++;
            }
        }

        if (group.Rows.Count > 0)
        {
            table.RowGroups.Add(group);
            blocks.Add(table);
        }
    }

    // Single-cell Table guarantees crisp borders & opaque pastel background survive WPF RTF save/load and PDF Print()!
    private static void RenderBox(
        BlockCollection blocks,
        XElement element,
        SolidColorBrush background,
        SolidColorBrush borderBrush,
        Thickness borderThickness,
        bool italic,
        SolidColorBrush? leftAccent = null)
    {
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 8, 0, 12)
        };
        var row = new TableRow();
        var cell = new TableCell
        {
            Background = background,
            Foreground = InkPrimary,
            BorderBrush = leftAccent ?? borderBrush,
            BorderThickness = leftAccent is not null ? new Thickness(3, 1, 1, 1) : borderThickness,
            Padding = new Thickness(12, 9, 12, 9)
        };
        if (italic)
            cell.FontStyle = FontStyles.Italic;

        AddBlocks(cell.Blocks, element);
        if (cell.Blocks.Count == 0) return;

        row.Cells.Add(cell);
        var group = new TableRowGroup();
        group.Rows.Add(row);
        table.RowGroups.Add(group);
        blocks.Add(table);
    }

    private static void RenderMathBox(BlockCollection blocks, string rawTex)
    {
        var formatted = FormatMath(rawTex);
        if (string.IsNullOrWhiteSpace(formatted)) return;

        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 8, 0, 12)
        };
        var cell = new TableCell
        {
            Background = SurfaceMath,
            Foreground = InkIndigo,
            BorderBrush = BorderViolet,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 10, 14, 10)
        };
        cell.Blocks.Add(new Paragraph(new Run(formatted))
        {
            FontFamily = MathFont,
            FontSize = 15.5,
            FontWeight = FontWeights.Medium,
            Foreground = InkIndigo,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0)
        });

        var row = new TableRow();
        row.Cells.Add(cell);
        var group = new TableRowGroup();
        group.Rows.Add(row);
        table.RowGroups.Add(group);
        blocks.Add(table);
    }

    private static void RenderCodeBlock(BlockCollection blocks, string rawCode, string lang)
    {
        var normalized = (rawCode ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n');
        var table = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0, 8, 0, 14)
        };
        var cell = new TableCell
        {
            Background = SurfaceCode,
            Foreground = InkPrimary,
            BorderBrush = BorderSubtle,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 10, 12, 10)
        };

        if (!string.IsNullOrWhiteSpace(lang) && !string.Equals(lang, "code", StringComparison.OrdinalIgnoreCase))
        {
            cell.Blocks.Add(new Paragraph(new Run(lang.Trim().ToUpperInvariant()))
            {
                FontFamily = CodeFont,
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = InkSecondary,
                Margin = new Thickness(0, 0, 0, 6)
            });
        }

        // Insert explicit LineBreak() between lines so newlines NEVER collapse in RTF or PDF Print()!
        var codePara = new Paragraph
        {
            FontFamily = CodeFont,
            FontSize = 12.5,
            LineHeight = 18,
            Foreground = InkPrimary,
            Margin = new Thickness(0)
        };
        var lines = normalized.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            codePara.Inlines.Add(new Run(lines[i]));
            if (i < lines.Length - 1)
                codePara.Inlines.Add(new LineBreak());
        }
        cell.Blocks.Add(codePara);

        var row = new TableRow();
        row.Cells.Add(cell);
        var group = new TableRowGroup();
        group.Rows.Add(row);
        table.RowGroups.Add(group);
        blocks.Add(table);
    }

    private static void AddInline(InlineCollection inlines, XNode node)
    {
        if (node is XText text)
        {
            if (!string.IsNullOrEmpty(text.Value))
                inlines.Add(new Run(text.Value));
            return;
        }
        if (node is not XElement element) return;

        switch (element.Name.LocalName)
        {
            case "br":
                inlines.Add(new LineBreak());
                return;

            case "img":
                AddImageInline(inlines, (string?)element.Attribute("src") ?? "", (string?)element.Attribute("alt") ?? "Image");
                return;

            case "code":
                var rawText = element.Value;
                bool looksMath = rawText.Contains('\\') && Regex.IsMatch(rawText, @"\\(?:frac|text|left|right|times|cdot|le|ge|boxed|sqrt|floor|lfloor|sum|Delta|sigma|mu)");
                var display = looksMath ? FormatMath(rawText) : rawText;
                inlines.Add(new Run(display)
                {
                    FontFamily = looksMath ? MathFont : CodeFont,
                    Background = SurfaceHeader,
                    Foreground = InkIndigo
                });
                return;

            default:
                Span span = element.Name.LocalName switch
                {
                    "b" or "strong" => new Bold(),
                    "i" or "em" => new Italic(),
                    "u" => new Underline(),
                    "s" or "del" or "strike" => new Span { TextDecorations = TextDecorations.Strikethrough },
                    "mark" => new Span { Background = SurfaceMark, Foreground = InkPrimary },
                    _ => new Span()
                };

                if (element.Name.LocalName == "a" &&
                    Uri.TryCreate((string?)element.Attribute("href"), UriKind.Absolute, out var url) &&
                    url.Scheme is "http" or "https")
                {
                    var link = new Hyperlink { NavigateUri = url, Foreground = InkIndigo };
                    link.RequestNavigate += (_, args) =>
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                        args.Handled = true;
                    };
                    span = link;
                }

                foreach (var child in element.Nodes()) AddInline(span.Inlines, child);
                inlines.Add(span);
                return;
        }
    }

    private static void AddImageInline(InlineCollection inlines, string src, string alt)
    {
        var separator = src.IndexOf(',');
        if (separator > 0 && src.Length < 16_000_000)
        {
            var header = src[..separator];
            var payload = src[(separator + 1)..];
            bool isSupportedImage =
                header is "data:image/png;base64" or "data:image/jpeg;base64" or "data:image/webp;base64"
                || (header == "data:application/octet-stream;base64" && (payload.StartsWith("iVBOR") || payload.StartsWith("/9j/")));

            if (isSupportedImage)
            {
                try
                {
                    using var stream = new MemoryStream(Convert.FromBase64String(payload));
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.StreamSource = stream;
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth = 1100;
                    bitmap.EndInit();
                    bitmap.Freeze();

                    var image = new Image
                    {
                        Source = bitmap,
                        Width = Math.Min(620, Math.Max(180, bitmap.PixelWidth)),
                        Stretch = Stretch.Uniform,
                        Margin = new Thickness(0, 6, 0, 6),
                        ToolTip = alt + " · Click to enlarge",
                        Cursor = System.Windows.Input.Cursors.Hand
                    };
                    image.MouseLeftButtonUp += (_, _) =>
                        new Window
                        {
                            Title = alt,
                            Width = 1040,
                            Height = 760,
                            Background = Brushes.White,
                            Content = new ScrollViewer
                            {
                                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                                Content = new Image { Source = bitmap, Stretch = Stretch.Uniform }
                            }
                        }.Show();
                    inlines.Add(new InlineUIContainer(image));
                    return;
                }
                catch (Exception error) when (error is FormatException or NotSupportedException or IOException or ArgumentException)
                {
                }
            }
        }
        inlines.Add(new Run("[" + alt + "]") { Foreground = InkSecondary });
    }

    // Converts LaTeX math strings into crisp, readable Unicode equations (no raw \frac, \left, or \boxed leaks).
    internal static string FormatMath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var s = raw.Trim();

        // Strip outer math delimiters
        if (s.StartsWith("$$") && s.EndsWith("$$") && s.Length > 4) s = s[2..^2].Trim();
        else if (s.StartsWith("\\[") && s.EndsWith("\\]") && s.Length > 4) s = s[2..^2].Trim();
        else if (s.StartsWith("\\(") && s.EndsWith("\\)") && s.Length > 4) s = s[2..^2].Trim();
        else if (s.StartsWith('$') && s.EndsWith('$') && s.Length > 2) s = s[1..^1].Trim();

        // 1. Unwrap text/font commands FIRST so inner braces disappear before \frac and \boxed
        for (int i = 0; i < 3; i++)
        {
            s = Regex.Replace(s, @"\\(?:text|mathrm|mathbf|mathit|operatorname|mathsf|mathtt)\s*\{([^{}]*)\}", "$1");
        }

        // 2. Strip \left and \right BEFORE \le / \leq so \left never becomes "≤ft"!
        s = Regex.Replace(s, @"\\left\b\s*", "");
        s = Regex.Replace(s, @"\\right\b\s*", "");
        s = Regex.Replace(s, @"\\(?:big|Big|bigg|Bigg)[lr]?\b\s*", "");

        // 3. Convert \frac{num}{den} (allowing whitespace/newlines between {num} and {den}!)
        for (int i = 0; i < 4; i++)
        {
            var next = Regex.Replace(s, @"\\d?frac\s*\{([^{}]+)\}\s*\{([^{}]+)\}", "($1) / ($2)");
            if (next == s) break;
            s = next;
        }

        // 4. Convert \sqrt{x} and unwrap \boxed{...} AFTER \frac has already expanded inner braces
        s = Regex.Replace(s, @"\\sqrt\s*\{([^{}]+)\}", "√($1)");
        s = Regex.Replace(s, @"\\boxed\s*\{([^{}]+)\}", "$1");

        // 5. Replace LaTeX operators, delimiters & Greek symbols (longest commands first)
        var replacements = new (string Pattern, string Replacement)[]
        {
            (@"\\lfloor\b", "⌊"), (@"\\rfloor\b", "⌋"),
            (@"\\lceil\b", "⌈"), (@"\\rceil\b", "⌉"),
            (@"\\Rightarrow\b", "⇒"), (@"\\rightarrow\b", "→"), (@"\\to\b", "→"),
            (@"\\approx\b", "≈"), (@"\\neq\b", "≠"), (@"\\ne\b", "≠"),
            (@"\\geq\b", "≥"), (@"\\ge\b", "≥"),
            (@"\\leq\b", "≤"), (@"\\le\b", "≤"),
            (@"\\times\b", "×"), (@"\\cdot\b", "·"), (@"\\pm\b", "±"),
            (@"\\infty\b", "∞"), (@"\\sum\b", "Σ"), (@"\\prod\b", "Π"),
            (@"\\Delta\b", "Δ"), (@"\\delta\b", "δ"),
            (@"\\alpha\b", "α"), (@"\\beta\b", "β"), (@"\\gamma\b", "γ"),
            (@"\\sigma\b", "σ"), (@"\\mu\b", "μ"), (@"\\pi\b", "π"),
            (@"\\theta\b", "θ"), (@"\\lambda\b", "λ"),
            (@"\\quad\b", "  "), (@"\\qquad\b", "   "), (@"\\,", " "), (@"\\;", " "), (@"\\!", ""),
            (@"\\\%", "%"), (@"\\\$", "$"), (@"\\\{", "{"), (@"\\\}", "}")
        };
        foreach (var (pattern, repl) in replacements)
        {
            s = Regex.Replace(s, pattern, repl);
        }

        // 6. Clean common superscripts/subscripts & remaining braces
        s = s.Replace("^{*}", "⁎").Replace("^*", "⁎")
             .Replace("^{2}", "²").Replace("^2", "²")
             .Replace("^{3}", "³").Replace("^3", "³")
             .Replace("^{-1}", "⁻¹");
        s = Regex.Replace(s, @"_\{([^{}]+)\}", "_$1");
        s = Regex.Replace(s, @"\^\{([^{}]+)\}", "^$1");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    // --- Advanced Markdown Fallback (Headings, GFM Tables, Code Blocks, Checklists, Math, Blockquotes) ---
    private static void RenderMarkdown(BlockCollection blocks, string md)
    {
        var lines = md.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        int i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (string.IsNullOrEmpty(trimmed)) { i++; continue; }

            // Fenced code block
            if (trimmed.StartsWith("```"))
            {
                var lang = trimmed.Length > 3 ? trimmed[3..].Trim() : "";
                var buf = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].Trim().StartsWith("```"))
                {
                    buf.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length) i++;
                RenderCodeBlock(blocks, string.Join("\n", buf), lang);
                continue;
            }

            // Display math block $$ ... $$
            if (trimmed.StartsWith("$$"))
            {
                var buf = new List<string>();
                if (trimmed.Length > 4 && trimmed.EndsWith("$$"))
                {
                    RenderMathBox(blocks, trimmed);
                    i++;
                    continue;
                }
                buf.Add(trimmed[2..]);
                i++;
                while (i < lines.Length && !lines[i].Trim().EndsWith("$$"))
                {
                    buf.Add(lines[i]);
                    i++;
                }
                if (i < lines.Length)
                {
                    var endLine = lines[i].Trim();
                    buf.Add(endLine[..^2]);
                    i++;
                }
                RenderMathBox(blocks, string.Join(" ", buf));
                continue;
            }

            // Horizontal rule
            if (Regex.IsMatch(trimmed, @"^([-*_])\1{2,}$"))
            {
                blocks.Add(new Paragraph(new Run("────────────────────────────────────────"))
                {
                    Foreground = BorderSubtle,
                    FontSize = 11,
                    Margin = new Thickness(0, 8, 0, 10)
                });
                i++;
                continue;
            }

            // Headings
            var hMatch = Regex.Match(trimmed, @"^(#{1,4})\s+(.+)$");
            if (hMatch.Success)
            {
                int lvl = hMatch.Groups[1].Value.Length;
                var hPara = new Paragraph
                {
                    FontWeight = FontWeights.SemiBold,
                    FontSize = lvl switch { 1 => 24, 2 => 19.5, 3 => 16.5, _ => 15 },
                    Margin = new Thickness(0, 12, 0, 6)
                };
                AddMarkdownInlines(hPara.Inlines, hMatch.Groups[2].Value);
                blocks.Add(hPara);
                i++;
                continue;
            }

            // GFM Table
            if (trimmed.Contains('|') && i + 1 < lines.Length && Regex.IsMatch(lines[i + 1].Trim(), @"^\|?[\s:-]+\|[\s|:-]*$"))
            {
                var tableLines = new List<string> { trimmed };
                i += 2;
                while (i < lines.Length && lines[i].Trim().Contains('|'))
                {
                    tableLines.Add(lines[i].Trim());
                    i++;
                }
                var xTable = new XElement("table");
                for (int r = 0; r < tableLines.Count; r++)
                {
                    var cells = tableLines[r].Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                    var tr = new XElement("tr");
                    foreach (var c in cells)
                        tr.Add(new XElement(r == 0 ? "th" : "td", c));
                    xTable.Add(tr);
                }
                RenderTable(blocks, xTable);
                continue;
            }

            // Checklist item
            var cbMatch = Regex.Match(trimmed, @"^[-*]\s+\[([ xX])\]\s+(.+)$");
            if (cbMatch.Success)
            {
                bool isChecked = cbMatch.Groups[1].Value is "x" or "X";
                var p = new Paragraph { Margin = new Thickness(8, 2, 0, 4) };
                p.Inlines.Add(new Run(isChecked ? "☑ " : "☐ ")
                {
                    FontWeight = FontWeights.Bold,
                    Foreground = isChecked ? InkSuccess : InkSecondary
                });
                AddMarkdownInlines(p.Inlines, cbMatch.Groups[2].Value);
                blocks.Add(p);
                i++;
                continue;
            }

            // Bullet or numbered list
            var ulMatch = Regex.Match(trimmed, @"^[-*•]\s+(.+)$");
            var olMatch = Regex.Match(trimmed, @"^\d+\.\s+(.+)$");
            if (ulMatch.Success || olMatch.Success)
            {
                bool ordered = olMatch.Success;
                var list = new List
                {
                    MarkerStyle = ordered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
                    Margin = new Thickness(18, 4, 0, 10)
                };
                while (i < lines.Length)
                {
                    var m = ordered
                        ? Regex.Match(lines[i].Trim(), @"^\d+\.\s+(.+)$")
                        : Regex.Match(lines[i].Trim(), @"^[-*•]\s+(.+)$");
                    if (!m.Success) break;
                    var lp = new Paragraph { Margin = new Thickness(0, 2, 0, 3) };
                    AddMarkdownInlines(lp.Inlines, m.Groups[1].Value);
                    list.ListItems.Add(new ListItem(lp));
                    i++;
                }
                blocks.Add(list);
                continue;
            }

            // Blockquote
            if (trimmed.StartsWith('>'))
            {
                var qLines = new List<string>();
                while (i < lines.Length && lines[i].Trim().StartsWith('>'))
                {
                    qLines.Add(lines[i].Trim().TrimStart('>').Trim());
                    i++;
                }
                var xq = new XElement("blockquote", new XElement("p", string.Join(" ", qLines)));
                RenderBox(blocks, xq, SurfaceCard, BorderIndigo, new Thickness(3, 0, 0, 0), italic: true);
                continue;
            }

            // Standard paragraph
            var para = new Paragraph { Margin = new Thickness(0, 3, 0, 8) };
            AddMarkdownInlines(para.Inlines, trimmed);
            blocks.Add(para);
            i++;
        }
    }

    private static void AddMarkdownInlines(InlineCollection inlines, string text)
    {
        var tokenPattern = new Regex(@"(`[^`]+`|\*\*[^*]+\*\*|\*[^*]+\*|~~[^~]+~~|\$[^$\n]+\$)");
        int pos = 0;
        foreach (Match m in tokenPattern.Matches(text))
        {
            if (m.Index > pos)
                inlines.Add(new Run(text[pos..m.Index]));
            var tok = m.Value;
            if (tok.StartsWith('`'))
                inlines.Add(new Run(tok[1..^1]) { FontFamily = CodeFont, Background = SurfaceHeader, Foreground = InkIndigo });
            else if (tok.StartsWith("**"))
                inlines.Add(new Bold(new Run(tok[2..^2])));
            else if (tok.StartsWith('*'))
                inlines.Add(new Italic(new Run(tok[1..^1])));
            else if (tok.StartsWith("~~"))
                inlines.Add(new Span(new Run(tok[2..^2])) { TextDecorations = TextDecorations.Strikethrough });
            else if (tok.StartsWith('$'))
                inlines.Add(new Run(FormatMath(tok)) { FontFamily = MathFont, Background = SurfaceHeader, Foreground = InkIndigo });
            pos = m.Index + m.Length;
        }
        if (pos < text.Length)
            inlines.Add(new Run(text[pos..]));
    }
}
