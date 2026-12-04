using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TradingWorkspace;

internal sealed class DocumentEditor : DockPanel
{
    private readonly RichTextBox editor;
    private readonly TextBox title;
    private readonly TextBlock status;
    private readonly TextBlock breadcrumb;
    private readonly StackPanel outlineList;
    private readonly ColumnDefinition outlineColumn;
    private readonly Border outlinePanel;
    private readonly Border sheet;
    private readonly Popup selectionPopup;
    private readonly Action<string, string> save;
    private readonly Func<System.Threading.Tasks.Task<byte[]?>> capture;
    private readonly Action<byte[]> saveImage;
    private readonly string batchName;
    private string lastTitle;
    private double currentFontSize = 16;
    private bool changed;
    private bool showOutline = true;

    public DocumentEditor(
        Note note,
        string batchName,
        Action<string, string> save,
        Func<System.Threading.Tasks.Task<byte[]?>> capture,
        Action<byte[]> saveImage)
    {
        this.batchName = batchName;
        this.save = save;
        this.capture = capture;
        this.saveImage = saveImage;
        lastTitle = note.Title;

        // --- Top Breadcrumb + Action Header (Notatify / SlothUI style) ---
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        SetDock(actions, Dock.Right);
        header.Children.Add(actions);

        var identity = new StackPanel();
        header.Children.Add(identity);

        breadcrumb = new TextBlock
        {
            Text = $"Notes  ›  {batchName}  ›  {note.Title}",
            FontSize = 12,
            Margin = new Thickness(4, 0, 0, 4)
        };
        breadcrumb.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        identity.Children.Add(breadcrumb);

        title = new TextBox
        {
            Text = note.Title,
            FontSize = 26,
            FontWeight = FontWeights.SemiBold,
            MaxLength = 200,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 2, 4, 2)
        };
        title.TextChanged += (_, _) =>
        {
            breadcrumb.Text = $"Notes  ›  {this.batchName}  ›  {(string.IsNullOrWhiteSpace(title.Text) ? "Untitled note" : title.Text.Trim())}";
            changed = true;
        };
        identity.Children.Add(title);

        status = new TextBlock
        {
            Text = "Created " + DateTimeOffset.Parse(note.Created).ToLocalTime().ToString("d MMM yyyy, HH:mm")
                 + "  ·  Edited " + DateTimeOffset.Parse(note.Updated).ToLocalTime().ToString("d MMM yyyy, HH:mm"),
            FontSize = 12,
            Margin = new Thickness(4, 3, 0, 0)
        };
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        identity.Children.Add(status);
        SetDock(header, Dock.Top);
        Children.Add(header);

        // --- Formatting Ribbon (SlothUI / Google Docs inspired) ---
        var toolbar = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 7, 4, 1),
            Margin = new Thickness(0, 0, 0, 12),
            BorderThickness = new Thickness(1)
        };
        toolbar.SetResourceReference(BackgroundProperty, "Card");
        toolbar.SetResourceReference(Border.BorderBrushProperty, "Line");
        var ribbon = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        toolbar.Child = ribbon;
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);

        // --- RichTextBox Document Canvas ---
        editor = new RichTextBox
        {
            Document = Load(note),
            AcceptsTab = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(40, 26, 40, 36),
            IsDocumentEnabled = true,
            SelectionBrush = new SolidColorBrush(Color.FromArgb(85, 124, 58, 237))
        };
        editor.SetResourceReference(BackgroundProperty, "Card");
        editor.SetResourceReference(Control.ForegroundProperty, "Ink");
        editor.Document.FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Inter");
        editor.Document.FontSize = 16;
        editor.Document.ColumnWidth = double.PositiveInfinity;
        editor.Document.PagePadding = new Thickness(8);
        editor.Document.LineHeight = 26;

        // --- Floating Dark Selection Toolbar (Notatify style) ---
        selectionPopup = BuildSelectionPopup();

        // Populate Ribbon Controls
        Command(ribbon, "↶", ApplicationCommands.Undo, "Undo · Ctrl+Z");
        Command(ribbon, "↷", ApplicationCommands.Redo, "Redo · Ctrl+Y");
        Button(ribbon, "Print", Print, "Print or Save as PDF");

        var zoomBox = new ComboBox { ItemsSource = new[] { "90%", "100%", "115%", "125%" }, SelectedIndex = 1, Width = 72, Margin = new Thickness(0, 0, 6, 6) };
        ribbon.Children.Add(zoomBox);

        var heading = new ComboBox { ItemsSource = new[] { "Paragraph", "Heading 1", "Heading 2", "Heading 3" }, SelectedIndex = 0, Width = 112, Margin = new Thickness(0, 0, 6, 6) };
        heading.SelectionChanged += (_, _) => ApplyHeading(heading.SelectedIndex);
        ribbon.Children.Add(heading);

        var family = new ComboBox { ItemsSource = new[] { "Inter", "Segoe UI", "Georgia", "JetBrains Mono", "Consolas" }, SelectedIndex = 0, Width = 114, Margin = new Thickness(0, 0, 6, 6) };
        family.SelectionChanged += (_, _) => Apply(TextElement.FontFamilyProperty, new FontFamily((string)family.SelectedItem));
        ribbon.Children.Add(family);

        var sizeLabel = new TextBlock { Text = "16", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 2, 6), MinWidth = 22, TextAlignment = TextAlignment.Center };
        sizeLabel.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Button(ribbon, "−", () =>
        {
            currentFontSize = Math.Max(10, currentFontSize - 2);
            sizeLabel.Text = currentFontSize.ToString("0");
            Apply(TextElement.FontSizeProperty, currentFontSize);
        }, "Decrease font size");
        ribbon.Children.Add(sizeLabel);
        Button(ribbon, "+", () =>
        {
            currentFontSize = Math.Min(48, currentFontSize + 2);
            sizeLabel.Text = currentFontSize.ToString("0");
            Apply(TextElement.FontSizeProperty, currentFontSize);
        }, "Increase font size");

        Command(ribbon, "B", EditingCommands.ToggleBold, "Bold · Ctrl+B");
        Command(ribbon, "I", EditingCommands.ToggleItalic, "Italic · Ctrl+I");
        Command(ribbon, "U", EditingCommands.ToggleUnderline, "Underline · Ctrl+U");
        Button(ribbon, "S", ToggleStrikethrough, "Strikethrough");

        var colors = new ComboBox { ItemsSource = new[] { "Color", "Ink", "Violet", "Orange", "Green", "Blue" }, SelectedIndex = 0, Width = 84, Margin = new Thickness(0, 0, 6, 6) };
        colors.SelectionChanged += (_, _) =>
        {
            if (colors.SelectedIndex == 0) return;
            var color = colors.SelectedIndex switch
            {
                2 => "#7C3AED",
                3 => "#EA2804",
                4 => "#15803D",
                5 => "#2563EB",
                _ => ((SolidColorBrush)FindResource("Ink")).Color.ToString()
            };
            Apply(TextElement.ForegroundProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)));
        };
        ribbon.Children.Add(colors);

        Button(ribbon, "Highlight", () => Apply(TextElement.BackgroundProperty, new SolidColorBrush(Color.FromRgb(233, 213, 255))), "Highlight selection");
        Command(ribbon, "≡L", EditingCommands.AlignLeft, "Align left");
        Command(ribbon, "≡C", EditingCommands.AlignCenter, "Align center");
        Command(ribbon, "≡R", EditingCommands.AlignRight, "Align right");
        Command(ribbon, "• List", EditingCommands.ToggleBullets, "Bullet list");
        Command(ribbon, "1. List", EditingCommands.ToggleNumbering, "Numbered list");
        Button(ribbon, "Table", InsertTable, "Insert 3x3 table");
        Button(ribbon, "Image", InsertFile, "Insert image from disk");
        Button(ribbon, "Paste Img", () => { if (Clipboard.GetImage() is BitmapSource image) AddImage(Encode(image)); }, "Paste image from clipboard");

        // Header Right Actions
        Button(actions, "Outline", ToggleOutline, "Show/Hide document outline");
        Button(actions, "Capture", async () =>
        {
            try { var bytes = await this.capture(); if (bytes is not null) AddImage(bytes); }
            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or IOException)
            { MessageBox.Show("Capture could not finish. " + error.Message, "Trading Workspace"); }
        }, "Capture screen region into note & Saved Img");
        if (Uri.TryCreate(note.Source, UriKind.Absolute, out var source) && source.Scheme == "https")
            Button(actions, "Source Chat", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(source.AbsoluteUri) { UseShellExecute = true }), "Open original ChatGPT thread");
        Button(actions, "Export PDF", Print, "Export the exact rendered note as a PDF (choose Microsoft Print to PDF)");
        Button(actions, "Save", Save, "Save note · Ctrl+S");

        // --- Body Split: Document Outline (Left) + Paper Sheet (Center) ---
        var workspace = new Grid();
        outlineColumn = new ColumnDefinition { Width = new GridLength(196) };
        workspace.ColumnDefinitions.Add(outlineColumn);
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        outlineList = new StackPanel();
        var outlineScroll = new ScrollViewer { Content = outlineList, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        outlinePanel = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 14, 10, 12),
            Margin = new Thickness(0, 0, 12, 0),
            BorderThickness = new Thickness(1),
            Child = outlineScroll
        };
        outlinePanel.SetResourceReference(BackgroundProperty, "Card");
        outlinePanel.SetResourceReference(Border.BorderBrushProperty, "Line");
        workspace.Children.Add(outlinePanel);

        var canvas = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 14, 18, 0) };
        canvas.SetResourceReference(BackgroundProperty, "Side");
        sheet = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            MaxWidth = 900,
            ClipToBounds = true,
            Child = editor
        };
        sheet.SetResourceReference(Border.BorderBrushProperty, "Line");
        sheet.SetResourceReference(BackgroundProperty, "Card");
        canvas.Child = sheet;
        Grid.SetColumn(canvas, 1);
        workspace.Children.Add(canvas);
        Children.Add(workspace);

        zoomBox.SelectionChanged += (_, _) =>
        {
            double scale = zoomBox.SelectedIndex switch { 0 => 0.9, 2 => 1.15, 3 => 1.25, _ => 1.0 };
            sheet.LayoutTransform = new ScaleTransform(scale, scale);
        };

        editor.TextChanged += (_, _) =>
        {
            changed = true;
            status.Text = "Unsaved changes · Ctrl+S to save";
            RefreshOutline();
        };

        editor.SelectionChanged += (_, _) => UpdateSelectionPopup();
        editor.LostKeyboardFocus += (_, _) =>
        {
            if (!selectionPopup.IsKeyboardFocusWithin) selectionPopup.IsOpen = false;
        };

        DataObject.AddPastingHandler(editor, (_, args) =>
        {
            if (!args.SourceDataObject.GetDataPresent(DataFormats.Bitmap)) return;
            if (args.SourceDataObject.GetData(DataFormats.Bitmap) is not BitmapSource bitmap) return;
            AddImage(Encode(bitmap));
            args.CancelCommand();
        });

        RefreshOutline();
    }

    private Popup BuildSelectionPopup()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        void AddPopBtn(string label, Action onClick, bool bold = false, bool italic = false)
        {
            var btn = new Button
            {
                Content = label,
                Focusable = false,
                Background = Brushes.Transparent,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(1, 0, 1, 0),
                FontSize = 12.5,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Medium,
                FontStyle = italic ? FontStyles.Italic : FontStyles.Normal
            };
            btn.Click += (_, _) => { onClick(); selectionPopup.IsOpen = false; };
            bar.Children.Add(btn);
        }

        AddPopBtn("Paragraph", () => ApplyHeading(0));
        AddPopBtn("H1", () => ApplyHeading(1), bold: true);
        AddPopBtn("H2", () => ApplyHeading(2), bold: true);
        AddPopBtn("B", () => EditingCommands.ToggleBold.Execute(null, editor), bold: true);
        AddPopBtn("I", () => EditingCommands.ToggleItalic.Execute(null, editor), italic: true);
        AddPopBtn("U", () => EditingCommands.ToggleUnderline.Execute(null, editor));
        AddPopBtn("S", ToggleStrikethrough);
        AddPopBtn("✦", () => Apply(TextElement.BackgroundProperty, new SolidColorBrush(Color.FromRgb(233, 213, 255))));

        var pill = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(28, 25, 36)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(68, 60, 88)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(6, 3, 6, 3),
            Child = bar
        };

        return new Popup
        {
            Child = pill,
            Placement = PlacementMode.Relative,
            PlacementTarget = editor,
            AllowsTransparency = true,
            StaysOpen = true
        };
    }

    private void UpdateSelectionPopup()
    {
        if (editor.Selection.IsEmpty || string.IsNullOrWhiteSpace(editor.Selection.Text))
        {
            selectionPopup.IsOpen = false;
            return;
        }
        try
        {
            var rect = editor.Selection.Start.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty) { selectionPopup.IsOpen = false; return; }
            selectionPopup.HorizontalOffset = Math.Max(8, rect.Left);
            selectionPopup.VerticalOffset = Math.Max(4, rect.Top - 44);
            selectionPopup.IsOpen = true;
        }
        catch { selectionPopup.IsOpen = false; }
    }

    private void ToggleOutline()
    {
        showOutline = !showOutline;
        outlineColumn.Width = new GridLength(showOutline ? 196 : 0);
        outlinePanel.Visibility = showOutline ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshOutline()
    {
        outlineList.Children.Clear();
        var headingLabel = new TextBlock
        {
            Text = "DOCUMENT OUTLINE",
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(4, 0, 0, 10)
        };
        headingLabel.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        outlineList.Children.Add(headingLabel);

        var headings = new List<(string Text, int Level, Paragraph Target)>();
        CollectHeadings(editor.Document.Blocks, headings);

        if (headings.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = "Use Heading 1–3 to build a clickable outline.",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 0)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            outlineList.Children.Add(empty);
            return;
        }

        foreach (var (text, level, target) in headings)
        {
            var itemText = new TextBlock
            {
                Text = text,
                FontSize = level == 1 ? 13 : 12,
                FontWeight = level == 1 ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            itemText.SetResourceReference(TextBlock.ForegroundProperty, level == 1 ? "Ink" : "Muted");
            var btn = new Button
            {
                Content = itemText,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(level == 1 ? 4 : (level == 2 ? 14 : 22), 5, 4, 5),
                Margin = new Thickness(0, 1, 0, 1),
                Focusable = false
            };
            btn.Click += (_, _) => { target.BringIntoView(); editor.Focus(); };
            outlineList.Children.Add(btn);
        }
    }

    private static void CollectHeadings(BlockCollection blocks, List<(string Text, int Level, Paragraph Target)> results)
    {
        foreach (var block in blocks)
        {
            if (block is Section section)
            {
                CollectHeadings(section.Blocks, results);
            }
            else if (block is Paragraph p)
            {
                var raw = new TextRange(p.ContentStart, p.ContentEnd).Text.Trim();
                if (string.IsNullOrWhiteSpace(raw) || raw.Length > 90) continue;
                if (p.FontSize >= 26) results.Add((raw, 1, p));
                else if (p.FontSize >= 20) results.Add((raw, 2, p));
                else if (p.FontSize >= 18 && p.FontWeight >= FontWeights.SemiBold) results.Add((raw, 3, p));
            }
        }
    }

    private void ApplyHeading(int index)
    {
        var paragraph = editor.CaretPosition.Paragraph;
        if (paragraph is null) return;
        paragraph.FontSize = index switch { 1 => 30, 2 => 23, 3 => 19, _ => 16 };
        paragraph.FontWeight = index == 0 ? FontWeights.Normal : FontWeights.SemiBold;
        changed = true;
        RefreshOutline();
        editor.Focus();
    }

    private void ToggleStrikethrough()
    {
        var current = editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty);
        if (current is TextDecorationCollection col && col.Count > 0)
            Apply(Inline.TextDecorationsProperty, null!);
        else
            Apply(Inline.TextDecorationsProperty, TextDecorations.Strikethrough);
    }

    private static FlowDocument Load(Note note)
    {
        if (note.Body.StartsWith("rtf:v1:"))
        {
            try
            {
                var doc = new FlowDocument();
                using var stream = new MemoryStream(Convert.FromBase64String(note.Body[7..]));
                new TextRange(doc.ContentStart, doc.ContentEnd).Load(stream, DataFormats.Rtf);
                return doc;
            }
            catch (Exception error) when (error is FormatException or ArgumentException or IOException) { }
        }
        var document = note.Rich.Length > 0 ? RichNote.Render(note.Rich) : new FlowDocument();
        if (note.Body.Length > 0 && !note.Body.StartsWith("rtf:v1:")) document.Blocks.Add(new Paragraph(new Run(note.Body)));
        return document;
    }

    private void Apply(DependencyProperty property, object value)
    {
        editor.Selection.ApplyPropertyValue(property, value);
        editor.Focus();
    }

    private void Command(Panel ribbon, string label, RoutedCommand command, string tooltip)
    {
        var button = new Button { Content = label, Command = command, CommandTarget = editor, ToolTip = tooltip, Focusable = false, Margin = new Thickness(0, 0, 5, 6), Padding = new Thickness(8, 5, 8, 5), FontSize = 12.5 };
        if (label == "B") button.FontWeight = FontWeights.Bold;
        if (label == "I") button.FontStyle = FontStyles.Italic;
        ribbon.Children.Add(button);
    }

    private static void Button(Panel ribbon, string label, Action action, string? tooltip = null)
    {
        var button = new Button { Content = label, ToolTip = tooltip, Focusable = false, Margin = new Thickness(0, 0, 5, 6), Padding = new Thickness(9, 5, 9, 5), FontSize = 12.5 };
        if (label == "Save")
        {
            button.SetResourceReference(BackgroundProperty, "Accent");
            button.Foreground = Brushes.White;
        }
        button.Click += (_, _) => action();
        ribbon.Children.Add(button);
    }

    public void Save()
    {
        var nextTitle = string.IsNullOrWhiteSpace(title.Text) ? "Untitled note" : title.Text.Trim();
        if (!changed && nextTitle == lastTitle) return;
        using var stream = new MemoryStream();
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Rtf);
        var body = "rtf:v1:" + Convert.ToBase64String(stream.ToArray());
        save(nextTitle, body);
        lastTitle = nextTitle;
        changed = false;
        status.Text = "Saved " + DateTime.Now.ToString("d MMM yyyy, HH:mm");
    }

    private void InsertTable()
    {
        var table = new Table { CellSpacing = 0 };
        var rows = new TableRowGroup();
        for (int row = 0; row < 3; row++)
        {
            var item = new TableRow();
            for (int col = 0; col < 3; col++)
                item.Cells.Add(new TableCell(new Paragraph(new Run(row == 0 ? "Heading" : "Text")))
                {
                    Padding = new Thickness(8),
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(0.5),
                    FontWeight = row == 0 ? FontWeights.SemiBold : FontWeights.Normal
                });
            rows.Rows.Add(item);
        }
        table.RowGroups.Add(rows);
        var anchor = editor.CaretPosition.Paragraph;
        if (anchor?.Parent is FlowDocument) editor.Document.Blocks.InsertAfter(anchor, table);
        else editor.Document.Blocks.Add(table);
        changed = true;
    }

    private void InsertFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog() == true)
        {
            var bitmap = new BitmapImage(new Uri(dialog.FileName));
            AddImage(Encode(bitmap));
        }
    }

    private static byte[] Encode(BitmapSource source)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        return stream.ToArray();
    }

    private void AddImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var source = new BitmapImage();
        source.BeginInit(); source.StreamSource = stream; source.CacheOption = BitmapCacheOption.OnLoad; source.EndInit();
        var image = new Image { Source = source, Width = Math.Min(640, source.Width), Stretch = Stretch.Uniform };
        new InlineUIContainer(image, editor.CaretPosition);
        saveImage(bytes);
        changed = true;
        editor.Focus();
    }

    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        using var stream = new MemoryStream();
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Rtf);
        stream.Position = 0;
        var copy = new FlowDocument { PageWidth = dialog.PrintableAreaWidth, PageHeight = dialog.PrintableAreaHeight, PagePadding = new Thickness(36), ColumnWidth = double.PositiveInfinity };
        new TextRange(copy.ContentStart, copy.ContentEnd).Load(stream, DataFormats.Rtf);
        dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, title.Text);
    }

    private void AddImage(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var source = new BitmapImage();
        source.BeginInit(); source.StreamSource = stream; source.CacheOption = BitmapCacheOption.OnLoad; source.EndInit();
        source.Freeze();
        var image = new Image { Source = source, MaxWidth = 760, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        new InlineUIContainer(image, editor.CaretPosition);
        saveImage(bytes);
        changed = true;
        editor.Focus();
    }

    private void Print()
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        using var stream = new MemoryStream();
        new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Rtf);
        stream.Position = 0;
        var copy = new FlowDocument
        {
            PageWidth = dialog.PrintableAreaWidth,
            PageHeight = dialog.PrintableAreaHeight,
            PagePadding = new Thickness(44),
            ColumnWidth = double.PositiveInfinity,
            Background = Brushes.White,
            Foreground = Brushes.Black,
            FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Inter"),
            FontSize = 14
        };
        new TextRange(copy.ContentStart, copy.ContentEnd).Load(stream, DataFormats.Rtf);
        // Add note title header at the top of the exported PDF
        copy.Blocks.InsertBefore(copy.Blocks.FirstBlock, new Paragraph(new Run(title.Text))
        {
            FontSize = 24,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.Black,
            Margin = new Thickness(0, 0, 0, 14)
        });
        dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, title.Text);
    }
}
