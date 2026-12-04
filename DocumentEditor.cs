using System;

using System.Collections.Generic;

using System.IO;

using System.Text;

using System.Text.RegularExpressions;

using System.Threading.Tasks;

using System.Windows;

using System.Windows.Controls;

using System.Windows.Controls.Primitives;

using System.Windows.Documents;

using System.Windows.Input;

using System.Windows.Media;

using System.Windows.Media.Imaging;

using System.Windows.Threading;

using Microsoft.Web.WebView2.Core;

using Microsoft.Web.WebView2.Wpf;



namespace TradingWorkspace;



internal sealed class DocumentEditor : DockPanel

{

    private const string PrefixRtf = "rtf:v1:";

    private const string PrefixHtml = "html:v1:";

    private const string PrefixMarkdown = "md:v1:";

    private const string PrefixAuto = "code:v1:";



    private readonly string noteId;

    private readonly RichTextBox editor;

    private readonly TextBox title;

    private readonly TextBlock status;

    private readonly TextBlock breadcrumb;

    private readonly StackPanel outlineList;

    private readonly ColumnDefinition outlineColumn;

    private readonly Border outlinePanel;

    private readonly Border sheet;

    private readonly Border richToolbar;

    private readonly Grid richWorkspace;

    private readonly Popup selectionPopup;



    // HTML / Markdown direct-paste & live WebView2 renderer controls

    private readonly Border codeToolbar;

    private readonly Grid codeWorkspace;

    private readonly ColumnDefinition codeEditorCol;

    private readonly ColumnDefinition codeSplitterCol;

    private readonly ColumnDefinition codePreviewCol;

    private readonly GridSplitter codeSplitter;

    private readonly Border codeEditorHost;

    private readonly Border codePreviewHost;

    private readonly TextBox codeEditor;

    private readonly TextBlock previewStatus;

    private readonly Button richModeBtn;

    private readonly Button codeModeBtn;

    private readonly ComboBox formatPicker;

    private readonly ComboBox layoutPicker;

    private readonly DispatcherTimer renderTimer;

    private WebView2? webView;

    private bool webViewReady;

    private bool webViewInitStarted;

    private bool isCodeMode;

    private bool suppressCodeChange;



    private readonly Action<string, string> save;

    private readonly Func<Task<byte[]?>> capture;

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

        Func<Task<byte[]?>> capture,

        Action<byte[]> saveImage)

    {

        noteId = note.Id;

        this.batchName = batchName;

        this.save = save;

        this.capture = capture;

        this.saveImage = saveImage;

        lastTitle = note.Title;



        // --- Top Breadcrumb + Action Header ---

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



        // --- Rich Text Formatting Ribbon ---

        richToolbar = new Border

        {

            CornerRadius = new CornerRadius(10),

            Padding = new Thickness(8, 7, 4, 1),

            Margin = new Thickness(0, 0, 0, 12),

            BorderThickness = new Thickness(1)

        };

        richToolbar.SetResourceReference(BackgroundProperty, "Card");

        richToolbar.SetResourceReference(Border.BorderBrushProperty, "Line");

        var ribbon = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        richToolbar.Child = ribbon;

        SetDock(richToolbar, Dock.Top);

        Children.Add(richToolbar);



        // --- HTML / Markdown Mode Toolbar ---

        codeToolbar = new Border

        {

            CornerRadius = new CornerRadius(10),

            Padding = new Thickness(8, 7, 4, 1),

            Margin = new Thickness(0, 0, 0, 12),

            BorderThickness = new Thickness(1),

            Visibility = Visibility.Collapsed

        };

        codeToolbar.SetResourceReference(BackgroundProperty, "Card");

        codeToolbar.SetResourceReference(Border.BorderBrushProperty, "Line");

        var codeRibbon = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

        codeToolbar.Child = codeRibbon;

        SetDock(codeToolbar, Dock.Top);

        Children.Add(codeToolbar);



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



        selectionPopup = BuildSelectionPopup();



        // Populate Rich Ribbon Controls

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



        // Populate HTML / MD Ribbon Controls

        formatPicker = new ComboBox

        {

            ItemsSource = new[] { "Auto Detect", "Markdown", "HTML" },

            SelectedIndex = 0,

            Width = 118,

            Margin = new Thickness(0, 0, 6, 6),

            ToolTip = "Choose how pasted code is rendered"

        };

        formatPicker.SelectionChanged += (_, _) =>

        {

            if (isCodeMode)

            {

                changed = true;

                ScheduleRender(immediate: true);

            }

        };

        codeRibbon.Children.Add(formatPicker);



        layoutPicker = new ComboBox

        {

            ItemsSource = new[] { "Split View", "Preview Only", "Code Only" },

            SelectedIndex = 0,

            Width = 118,

            Margin = new Thickness(0, 0, 6, 6),

            ToolTip = "Switch between Split, Preview, and Code view"

        };

        layoutPicker.SelectionChanged += (_, _) => ApplyCodeLayout(layoutPicker.SelectedIndex);

        codeRibbon.Children.Add(layoutPicker);



        Button(codeRibbon, "Paste HTML/MD", PasteCodeFromClipboard, "Paste HTML or Markdown from clipboard and render immediately");

        Button(codeRibbon, "Import .md/.html", ImportCodeFile, "Load a .md or .html file from disk into this note");

        Button(codeRibbon, "Render Now", () => ScheduleRender(immediate: true), "Force re-render preview");

        Button(codeRibbon, "Clear Code", () =>

        {

            if (codeEditor is not null) codeEditor.Text = "";

            changed = true;

            ScheduleRender(immediate: true);

        }, "Clear pasted code");



        // Header Right Actions

        richModeBtn = Button(actions, "Rich Text", () => SetCodeMode(false), "Switch to Rich Text editor");

        codeModeBtn = Button(actions, "HTML / MD", () => SetCodeMode(true), "Switch to HTML & Markdown code renderer");

        Button(actions, "Paste HTML/MD", PasteCodeFromClipboard, "Paste HTML or Markdown from clipboard and render it now");

        Button(actions, "Outline", ToggleOutline, "Show/Hide document outline");

        Button(actions, "Capture", async () =>

        {

            try { var bytes = await this.capture(); if (bytes is not null) AddImage(bytes); }

            catch (Exception error) when (error is System.Runtime.InteropServices.ExternalException or IOException)

            { MessageBox.Show("Capture could not finish. " + error.Message, "Trading Workspace"); }

        }, "Capture screen region into note & Saved Img");

        if (Uri.TryCreate(note.Source, UriKind.Absolute, out var source) && source.Scheme == "https")

            Button(actions, "Source Chat", () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(source.AbsoluteUri) { UseShellExecute = true }), "Open original ChatGPT thread");

        Button(actions, "Export PDF", Print, "Export rendered note as PDF");

        Button(actions, "Save", Save, "Save note · Ctrl+S");



        // --- Body Host (holds both Rich Workspace and HTML/MD Workspace) ---

        var bodyHost = new Grid();



        // 1. Rich Text Workspace

        richWorkspace = new Grid();

        outlineColumn = new ColumnDefinition { Width = new GridLength(196) };

        richWorkspace.ColumnDefinitions.Add(outlineColumn);

        richWorkspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });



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

        richWorkspace.Children.Add(outlinePanel);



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

        richWorkspace.Children.Add(canvas);

        bodyHost.Children.Add(richWorkspace);



        // 2. HTML / Markdown Split Workspace

        codeWorkspace = new Grid { Visibility = Visibility.Collapsed };

        codeEditorCol = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };

        codeSplitterCol = new ColumnDefinition { Width = new GridLength(8) };

        codePreviewCol = new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) };

        codeWorkspace.ColumnDefinitions.Add(codeEditorCol);

        codeWorkspace.ColumnDefinitions.Add(codeSplitterCol);

        codeWorkspace.ColumnDefinitions.Add(codePreviewCol);



        codeEditor = new TextBox

        {

            AcceptsReturn = true,

            AcceptsTab = true,

            TextWrapping = TextWrapping.NoWrap,

            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,

            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,

            FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#JetBrains Mono"),

            FontSize = 13,

            BorderThickness = new Thickness(0),

            Padding = new Thickness(14)

        };

        codeEditor.SetResourceReference(BackgroundProperty, "Card");

        codeEditor.SetResourceReference(Control.ForegroundProperty, "Ink");



        var codeHeader = new TextBlock

        {

            Text = "SOURCE CODE  ·  Paste HTML or Markdown directly below (Ctrl+V)",

            FontSize = 11,

            FontWeight = FontWeights.SemiBold,

            Margin = new Thickness(12, 8, 12, 6)

        };

        codeHeader.SetResourceReference(TextBlock.ForegroundProperty, "Muted");



        var codeDock = new DockPanel();

        SetDock(codeHeader, Dock.Top);

        codeDock.Children.Add(codeHeader);

        codeDock.Children.Add(codeEditor);



        codeEditorHost = new Border

        {

            CornerRadius = new CornerRadius(12),

            BorderThickness = new Thickness(1),

            ClipToBounds = true,

            Child = codeDock

        };

        codeEditorHost.SetResourceReference(BackgroundProperty, "Card");

        codeEditorHost.SetResourceReference(Border.BorderBrushProperty, "Line");

        Grid.SetColumn(codeEditorHost, 0);

        codeWorkspace.Children.Add(codeEditorHost);



        codeSplitter = new GridSplitter

        {

            Width = 8,

            HorizontalAlignment = HorizontalAlignment.Center,

            VerticalAlignment = VerticalAlignment.Stretch,

            Background = Brushes.Transparent,

            Cursor = Cursors.SizeWE

        };

        Grid.SetColumn(codeSplitter, 1);

        codeWorkspace.Children.Add(codeSplitter);



        previewStatus = new TextBlock

        {

            Text = "Paste HTML or Markdown on the left (or click Import .md/.html) to see the live high-quality render here.",

            FontSize = 14,

            TextWrapping = TextWrapping.Wrap,

            HorizontalAlignment = HorizontalAlignment.Center,

            VerticalAlignment = VerticalAlignment.Center,

            Margin = new Thickness(24)

        };

        previewStatus.SetResourceReference(TextBlock.ForegroundProperty, "Muted");



        codePreviewHost = new Border

        {

            CornerRadius = new CornerRadius(12),

            BorderThickness = new Thickness(1),

            ClipToBounds = true,

            Child = previewStatus

        };

        codePreviewHost.SetResourceReference(BackgroundProperty, "Card");

        codePreviewHost.SetResourceReference(Border.BorderBrushProperty, "Line");

        Grid.SetColumn(codePreviewHost, 2);

        codeWorkspace.Children.Add(codePreviewHost);



        bodyHost.Children.Add(codeWorkspace);

        Children.Add(bodyHost);



        // Debounced live rendering timer

        renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };

        renderTimer.Tick += (_, _) =>

        {

            renderTimer.Stop();

            _ = RenderCodePreviewAsync();

        };



        codeEditor.TextChanged += (_, _) =>

        {

            if (suppressCodeChange) return;

            changed = true;

            status.Text = "Unsaved changes · Ctrl+S to save";

            ScheduleRender(immediate: false);

        };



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



        Unloaded += (_, _) =>

        {

            renderTimer.Stop();

            if (webView is not null)

            {

                try { webView.Dispose(); } catch { }

                webView = null;

                webViewReady = false;

                webViewInitStarted = false;

            }

        };



        // Load existing HTML / MD note directly into HTML / MD mode

        if (TryUnpackCodeBody(note.Body, out var formatIndex, out var rawCode))

        {

            suppressCodeChange = true;

            formatPicker.SelectedIndex = formatIndex;

            codeEditor.Text = rawCode;

            suppressCodeChange = false;

            layoutPicker.SelectedIndex = 1; // Open saved HTML/MD notes in clean Preview mode first

            SetCodeMode(true);

        }

        else

        {

            UpdateModeButtons();

            RefreshOutline();

        }

    }



    private static bool TryUnpackCodeBody(string body, out int formatIndex, out string rawCode)

    {

        if (body.StartsWith(PrefixHtml, StringComparison.Ordinal))

        {

            formatIndex = 2;

            rawCode = body[PrefixHtml.Length..];

            return true;

        }

        if (body.StartsWith(PrefixMarkdown, StringComparison.Ordinal))

        {

            formatIndex = 1;

            rawCode = body[PrefixMarkdown.Length..];

            return true;

        }

        if (body.StartsWith(PrefixAuto, StringComparison.Ordinal))

        {

            formatIndex = 0;

            rawCode = body[PrefixAuto.Length..];

            return true;

        }

        formatIndex = 0;

        rawCode = "";

        return false;

    }



    private void SetCodeMode(bool enabled)

    {

        isCodeMode = enabled;

        richToolbar.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;

        richWorkspace.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;

        codeToolbar.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

        codeWorkspace.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

        UpdateModeButtons();



        if (enabled)

        {

            ApplyCodeLayout(layoutPicker.SelectedIndex);

            ScheduleRender(immediate: true);

        }

    }



    private void UpdateModeButtons()

    {

        void StyleModeBtn(Button btn, bool active)

        {

            if (active)

            {

                btn.SetResourceReference(BackgroundProperty, "Accent");

                btn.Foreground = Brushes.White;

            }

            else

            {

                btn.SetResourceReference(BackgroundProperty, "Card");

                btn.SetResourceReference(Control.ForegroundProperty, "Ink");

            }

        }

        StyleModeBtn(richModeBtn, !isCodeMode);

        StyleModeBtn(codeModeBtn, isCodeMode);

    }



    private void ApplyCodeLayout(int index)

    {

        switch (index)

        {

            case 1: // Preview Only

                codeEditorCol.Width = new GridLength(0);

                codeSplitterCol.Width = new GridLength(0);

                codePreviewCol.Width = new GridLength(1, GridUnitType.Star);

                codeEditorHost.Visibility = Visibility.Collapsed;

                codeSplitter.Visibility = Visibility.Collapsed;

                codePreviewHost.Visibility = Visibility.Visible;

                break;

            case 2: // Code Only

                codeEditorCol.Width = new GridLength(1, GridUnitType.Star);

                codeSplitterCol.Width = new GridLength(0);

                codePreviewCol.Width = new GridLength(0);

                codeEditorHost.Visibility = Visibility.Visible;

                codeSplitter.Visibility = Visibility.Collapsed;

                codePreviewHost.Visibility = Visibility.Collapsed;

                break;

            default: // Split View

                codeEditorCol.Width = new GridLength(1, GridUnitType.Star);

                codeSplitterCol.Width = new GridLength(8);

                codePreviewCol.Width = new GridLength(1.25, GridUnitType.Star);

                codeEditorHost.Visibility = Visibility.Visible;

                codeSplitter.Visibility = Visibility.Visible;

                codePreviewHost.Visibility = Visibility.Visible;

                break;

        }

    }



    private void PasteCodeFromClipboard()

    {

        try

        {

            if (!Clipboard.ContainsText())

            {

                status.Text = "Clipboard has no HTML or Markdown text";

                return;

            }

            var pasted = Clipboard.GetText();

            if (string.IsNullOrWhiteSpace(pasted)) return;



            suppressCodeChange = true;

            codeEditor.Text = pasted;

            suppressCodeChange = false;



            if (string.IsNullOrWhiteSpace(title.Text) || title.Text.Trim().Equals("Untitled note", StringComparison.OrdinalIgnoreCase))

            {

                var inferred = InferTitle(pasted);

                if (!string.IsNullOrWhiteSpace(inferred)) title.Text = inferred;

            }



            changed = true;

            status.Text = "Pasted code · Ctrl+S to save";

            SetCodeMode(true);

            ScheduleRender(immediate: true);

        }

        catch (System.Runtime.InteropServices.ExternalException)

        {

            status.Text = "Clipboard is busy — try pasting again";

        }

    }



    private void ImportCodeFile()

    {

        var dialog = new Microsoft.Win32.OpenFileDialog

        {

            Title = "Import Markdown or HTML Note",

            Filter = "Markdown & HTML|*.md;*.markdown;*.html;*.htm;*.txt|All Files|*.*"

        };

        if (dialog.ShowDialog() != true) return;

        try

        {

            var content = File.ReadAllText(dialog.FileName, Encoding.UTF8);

            var ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();



            suppressCodeChange = true;

            formatPicker.SelectedIndex = ext is ".html" or ".htm" ? 2 : (ext is ".md" or ".markdown" ? 1 : 0);

            codeEditor.Text = content;

            suppressCodeChange = false;



            if (string.IsNullOrWhiteSpace(title.Text) || title.Text.Trim().Equals("Untitled note", StringComparison.OrdinalIgnoreCase))

                title.Text = Path.GetFileNameWithoutExtension(dialog.FileName);



            changed = true;

            status.Text = $"Imported {Path.GetFileName(dialog.FileName)} · Ctrl+S to save";

            SetCodeMode(true);

            ScheduleRender(immediate: true);

        }

        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)

        {

            MessageBox.Show("Could not read file: " + ex.Message, "Trading Workspace");

        }

    }



    private static string InferTitle(string content)

    {

        var htmlTitle = Regex.Match(content, @"<title[^>]*>\s*([^<]{2,120}?)\s*</title>", RegexOptions.IgnoreCase);

        if (htmlTitle.Success) return htmlTitle.Groups[1].Value.Trim();



        var mdHeading = Regex.Match(content, @"^\s*#\s+(.{2,120})$", RegexOptions.Multiline);

        if (mdHeading.Success) return mdHeading.Groups[1].Value.Trim();



        return "";

    }



    private void ScheduleRender(bool immediate)

    {

        renderTimer.Stop();

        if (immediate) _ = RenderCodePreviewAsync();

        else renderTimer.Start();

    }



    private async Task<bool> EnsureWebViewAsync()

    {

        if (webViewReady && webView?.CoreWebView2 is not null) return true;

        if (webViewInitStarted) return false;

        webViewInitStarted = true;



        try

        {

            previewStatus.Text = "Starting high-quality HTML / Markdown renderer…";

            var view = new WebView2();

            var userDataFolder = Path.Combine(Store.Folder, "WebView2");

            Directory.CreateDirectory(userDataFolder);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);

            await view.EnsureCoreWebView2Async(env);



            view.CoreWebView2.Settings.IsScriptEnabled = true;

            view.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;

            view.CoreWebView2.Settings.IsZoomControlEnabled = true;

            view.CoreWebView2.NewWindowRequested += (_, e) =>

            {

                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")

                {

                    e.Handled = true;

                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });

                }

            };



            webView = view;

            webViewReady = true;

            codePreviewHost.Child = webView;

            return true;

        }

        catch (Exception ex)

        {

            webViewInitStarted = false;

            previewStatus.Text = "WebView2 renderer could not initialize (" + ex.Message + "). Install Microsoft Edge WebView2 Runtime to preview HTML/Markdown.";

            codePreviewHost.Child = previewStatus;

            return false;

        }

    }



    private bool IsDarkTheme()

    {

        if (TryFindResource("Card") is SolidColorBrush brush)

        {

            var c = brush.Color;

            double lum = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;

            return lum < 0.5;

        }

        return false;

    }



    private static bool LooksLikeHtml(string text)

    {

        var trimmed = text.TrimStart();

        if (trimmed.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<html", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<head", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<body", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<style", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<div", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<section", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<article", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<table", StringComparison.OrdinalIgnoreCase) ||

            trimmed.StartsWith("<svg", StringComparison.OrdinalIgnoreCase))

            return true;



        return Regex.IsMatch(trimmed, @"<(html|body|style|head|table|section|article|div)\b[^>]*>", RegexOptions.IgnoreCase)

               && !Regex.IsMatch(trimmed, @"^\s*#{1,6}\s+", RegexOptions.Multiline);

    }



    private async Task RenderCodePreviewAsync()

    {

        if (!isCodeMode) return;

        var raw = codeEditor.Text ?? "";

        if (string.IsNullOrWhiteSpace(raw))

        {

            previewStatus.Text = "Paste HTML or Markdown on the left (or click Paste HTML/MD / Import .md/.html) to render it here.";

            if (codePreviewHost.Child != previewStatus) codePreviewHost.Child = previewStatus;

            return;

        }



        if (!await EnsureWebViewAsync() || webView?.CoreWebView2 is null) return;

        if (codePreviewHost.Child != webView) codePreviewHost.Child = webView;



        var mode = formatPicker.SelectedIndex; // 0=Auto, 1=Markdown, 2=HTML

        var renderAsHtml = mode == 2 || (mode == 0 && LooksLikeHtml(raw));

        var dark = IsDarkTheme();



        string finalHtml = renderAsHtml ? BuildHtmlDocument(raw, dark) : BuildMarkdownDocument(raw, dark);



        // Write to temp file and navigate via file:// URI (avoids WebView2's 2 MB NavigateToString limit)

        var previewDir = Path.Combine(Store.Folder, "preview");

        Directory.CreateDirectory(previewDir);

        var safeId = Regex.Replace(noteId, @"[^a-zA-Z0-9_-]", "_");

        var previewPath = Path.Combine(previewDir, $"note_{safeId}.html");

        File.WriteAllText(previewPath, finalHtml, Encoding.UTF8);



        webView.CoreWebView2.Navigate(new Uri(previewPath).AbsoluteUri + "?v=" + DateTimeOffset.UtcNow.Ticks);

    }



    private static string BuildHtmlDocument(string rawHtml, bool dark)

    {

        var isFullDoc = Regex.IsMatch(rawHtml, @"<!DOCTYPE\s+html|<html\b", RegexOptions.IgnoreCase);

        var isChatGptDump = rawHtml.Contains("chatgpt-theme", StringComparison.OrdinalIgnoreCase)

                         || rawHtml.Contains("/cdn/assets/", StringComparison.OrdinalIgnoreCase);



        if (isFullDoc)

        {

            if (!isChatGptDump) return rawHtml;



            // Saved ChatGPT HTML dumps contain SPA scripts & relative /cdn/assets/ CSS links that fail offline.

            // Strip SPA scripts and inject crisp self-contained typography + KaTeX CSS so equations, SVGs, tables & boxes render cleanly.

            var cleaned = Regex.Replace(rawHtml, @"<script\b[^>]*>[\s\S]*?</script>", "", RegexOptions.IgnoreCase);

            cleaned = Regex.Replace(cleaned, @"<link\b[^>]*href=""/cdn/[^""]*""[^>]*>", "", RegexOptions.IgnoreCase);

            var inject = GetSharedHeadAssets(dark, includeMarked: false);

            var headIdx = cleaned.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);

            return headIdx >= 0 ? cleaned.Insert(headIdx, inject) : inject + cleaned;

        }



        // HTML fragment: wrap in clean theme-matched shell with KaTeX support

        return $$"""

        <!DOCTYPE html>

        <html lang="en">

        <head>

          <meta charset="UTF-8" />

          <meta name="viewport" content="width=device-width, initial-scale=1.0" />

          {{GetSharedHeadAssets(dark, includeMarked: false)}}

        </head>

        <body>

          <main class="tw-doc">

            {{rawHtml}}

          </main>

          <script>

            document.addEventListener('DOMContentLoaded', function() {

              if (window.renderMathInElement) {

                renderMathInElement(document.body, {

                  delimiters: [

                    { left: '$$', right: '$$', display: true },

                    { left: '\\[', right: '\\]', display: true },

                    { left: '$', right: '$', display: false },

                    { left: '\\(', right: '\\)', display: false }

                  ],

                  throwOnError: false

                });

              }

            });

          </script>

        </body>

        </html>

        """;

    }



    private static string BuildMarkdownDocument(string rawMarkdown, bool dark)

    {

        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawMarkdown));

        return $$"""

        <!DOCTYPE html>

        <html lang="en">

        <head>

          <meta charset="UTF-8" />

          <meta name="viewport" content="width=device-width, initial-scale=1.0" />

          {{GetSharedHeadAssets(dark, includeMarked: true)}}

        </head>

        <body>

          <main id="tw-root" class="tw-doc"></main>

          <script>

            (function () {

              function decodeUtf8Base64(b64) {

                const bin = atob(b64);

                const bytes = new Uint8Array(bin.length);

                for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);

                return new TextDecoder('utf-8').decode(bytes);

              }



              const rawMd = decodeUtf8Base64("{{base64}}");

              const root = document.getElementById('tw-root');



              // 1. Extract fenced code blocks first so we don't touch math/escapes inside code,

              //    and render ```svg blocks directly as crisp inline vector graphics!

              const codeHolders = [];

              let src = rawMd.replace(/```([a-zA-Z0-9_-]*)\r?\n([\s\S]*?)```/g, function (match, lang, body) {

                const idx = codeHolders.length;

                codeHolders.push({ lang: (lang || '').toLowerCase(), body: body });

                return `\n\n@@TW_CODE_${idx}@@\n\n`;

              });



              // 2. Protect LaTeX math blocks ($$...$$, \[...\], $...$, \(...\)) before Markdown parsing

              const mathHolders = [];

              function stashMath(full) {

                const idx = mathHolders.length;

                mathHolders.push(full);

                return `@@TW_MATH_${idx}@@`;

              }

              src = src.replace(/\$\$[\s\S]*?\$\$/g, stashMath);

              src = src.replace(/\\\[[\s\S]*?\\\]/g, stashMath);

              src = src.replace(/\\\([\s\S]*?\\\)/g, stashMath);

              src = src.replace(/(^|[^\\$])\$([^\n$]+?)\$/g, function (_, pre, inner) {

                return pre + stashMath('$' + inner + '$');

              });



              // 3. Clean common ChatGPT Markdown export escapes outside code/math

              src = src.replace(/\\([#:.])/g, '$1');



              // 4. Parse Markdown (with offline fallback if CDN is unreachable)

              let html;

              if (window.marked && typeof window.marked.parse === 'function') {

                window.marked.setOptions({ gfm: true, breaks: false });

                html = window.marked.parse(src);

              } else {

                const esc = src.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

                html = '<pre class="tw-fallback">' + esc + '</pre>';

              }



              // 5. Restore math expressions

              html = html.replace(/@@TW_MATH_(\d+)@@/g, function (_, idx) {

                return mathHolders[Number(idx)] || '';

              });



              // 6. Restore code blocks (rendering ```svg as crisp live SVG!)

              function escapeHtml(s) {

                return s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

              }

              html = html.replace(/(?:<p>)?@@TW_CODE_(\d+)@@(?:<\/p>)?/g, function (_, idx) {

                const item = codeHolders[Number(idx)];

                if (!item) return '';

                if (item.lang === 'svg' && item.body.includes('<svg')) {

                  return '<figure class="tw-svg-card">' + item.body + '</figure>';

                }

                const badge = item.lang ? `<div class="tw-code-lang">${escapeHtml(item.lang.toUpperCase())}</div>` : '';

                return `<div class="tw-code-wrap">${badge}<pre><code>${escapeHtml(item.body)}</code></pre></div>`;

              });



              root.innerHTML = html;



              // 7. Render all LaTeX math with KaTeX

              if (window.renderMathInElement) {

                renderMathInElement(root, {

                  delimiters: [

                    { left: '$$', right: '$$', display: true },

                    { left: '\\[', right: '\\]', display: true },

                    { left: '$', right: '$', display: false },

                    { left: '\\(', right: '\\)', display: false }

                  ],

                  throwOnError: false,

                  strict: false

                });

              }

            })();

          </script>

        </body>

        </html>

        """;

    }



    private static string GetSharedHeadAssets(bool dark, bool includeMarked)

    {

        var bg = dark ? "#1A1614" : "#FFFFFF";

        var surface = dark ? "#24201D" : "#F8F6FC";

        var fg = dark ? "#F5F3F0" : "#1F192E";

        var muted = dark ? "#ABA49E" : "#645B72";

        var border = dark ? "#3A342F" : "#E4DCF0";

        var accent = dark ? "#A78BFA" : "#6D28D9";

        var codeBg = dark ? "#141218" : "#1E1B29";



        var markedScript = includeMarked

            ? """<script src="https://cdn.jsdelivr.net/npm/marked@12.0.2/marked.min.js"></script>"""

            : "";



        return $$"""

          <link rel="stylesheet" href="https://cdn.jsdelivr.net/npm/katex@0.16.11/dist/katex.min.css" />

          {{markedScript}}

          <script src="https://cdn.jsdelivr.net/npm/katex@0.16.11/dist/katex.min.js"></script>

          <script src="https://cdn.jsdelivr.net/npm/katex@0.16.11/dist/contrib/auto-render.min.js"></script>

          <style>

            :root {

              color-scheme: {{(dark ? "dark" : "light")}};

              --bg: {{bg}}; --surface: {{surface}}; --fg: {{fg}};

              --muted: {{muted}}; --border: {{border}}; --accent: {{accent}};

            }

            * { box-sizing: border-box; }

            html, body {

              margin: 0; padding: 0; background: var(--bg); color: var(--fg);

              font-family: 'Inter', 'Segoe UI', system-ui, -apple-system, sans-serif;

              font-size: 15.5px; line-height: 1.68; -webkit-font-smoothing: antialiased;

            }

            .tw-doc { max-width: 920px; margin: 0 auto; padding: 28px 34px 56px; }

            h1, h2, h3, h4 { color: var(--fg); line-height: 1.3; margin: 1.35em 0 0.55em; font-weight: 650; }

            h1 { font-size: 1.9em; border-bottom: 1px solid var(--border); padding-bottom: 0.3em; }

            h2 { font-size: 1.45em; }

            h3 { font-size: 1.18em; }

            p { margin: 0.65em 0; }

            a { color: var(--accent); text-decoration: none; }

            a:hover { text-decoration: underline; }

            hr { border: 0; border-top: 1px solid var(--border); margin: 24px 0; }

            blockquote {

              margin: 14px 0; padding: 12px 16px; border-left: 3.5px solid var(--accent);

              background: var(--surface); border-radius: 0 10px 10px 0;

            }

            table {

              width: 100%; border-collapse: collapse; margin: 16px 0;

              border: 1px solid var(--border); border-radius: 10px; overflow: hidden;

              font-size: 14px;

            }

            th, td { padding: 10px 12px; border: 1px solid var(--border); text-align: left; vertical-align: top; }

            th { background: var(--surface); font-weight: 650; }

            tr:nth-child(even) td { background: color-mix(in srgb, var(--surface) 45%, transparent); }

            code {

              font-family: 'JetBrains Mono', Consolas, monospace; font-size: 0.9em;

              background: var(--surface); padding: 2px 6px; border-radius: 5px;

              border: 1px solid var(--border);

            }

            .tw-code-wrap {

              margin: 16px 0; border-radius: 10px; overflow: hidden;

              background: {{codeBg}}; border: 1px solid #352F47;

            }

            .tw-code-lang {

              font-size: 11px; font-weight: 700; letter-spacing: 0.06em;

              color: #C4B5FD; padding: 7px 14px; border-bottom: 1px solid #2D2740;

            }

            pre {

              margin: 0; padding: 14px 16px; overflow-x: auto;

              background: {{codeBg}}; color: #F4F4F8; border-radius: 10px;

              font-family: 'JetBrains Mono', Consolas, monospace; font-size: 13px; line-height: 1.55;

            }

            pre code { background: transparent; border: 0; padding: 0; color: inherit; }

            .tw-svg-card {

              margin: 18px 0; padding: 16px; background: var(--surface);

              border: 1px solid var(--border); border-radius: 12px; text-align: center;

              overflow-x: auto;

            }

            .tw-svg-card svg, svg { max-width: 100%; height: auto; }

            img { max-width: 100%; height: auto; border-radius: 8px; }

            .katex-display { overflow-x: auto; overflow-y: hidden; padding: 8px 4px; }

            box, card {

              display: block; margin: 14px 0; padding: 14px 16px;

              background: var(--surface); border: 1px solid var(--border); border-radius: 12px;

            }

            @media print {

              body { background: #FFFFFF !important; color: #111111 !important; }

              .tw-doc { max-width: 100%; padding: 0; }

              pre, .tw-code-wrap, table, .tw-svg-card { break-inside: avoid; }

            }

          </style>

        """;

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

        if (isCodeMode) return;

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

        if (note.Body.StartsWith(PrefixRtf, StringComparison.Ordinal))

        {

            try

            {

                var doc = new FlowDocument();

                using var stream = new MemoryStream(Convert.FromBase64String(note.Body[PrefixRtf.Length..]));

                new TextRange(doc.ContentStart, doc.ContentEnd).Load(stream, DataFormats.Rtf);

                return doc;

            }

            catch (Exception error) when (error is FormatException or ArgumentException or IOException) { }

        }

        if (TryUnpackCodeBody(note.Body, out _, out _))

            return new FlowDocument();



        var document = note.Rich.Length > 0 ? RichNote.Render(note.Rich) : new FlowDocument();

        if (note.Body.Length > 0 && !note.Body.StartsWith(PrefixRtf, StringComparison.Ordinal))

            document.Blocks.Add(new Paragraph(new Run(note.Body)));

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



    private static Button Button(Panel ribbon, string label, Action action, string? tooltip = null)

    {

        var button = new Button { Content = label, ToolTip = tooltip, Focusable = false, Margin = new Thickness(0, 0, 5, 6), Padding = new Thickness(9, 5, 9, 5), FontSize = 12.5 };

        if (label == "Save")

        {

            button.SetResourceReference(BackgroundProperty, "Accent");

            button.Foreground = Brushes.White;

        }

        button.Click += (_, _) => action();

        ribbon.Children.Add(button);

        return button;

    }



    public void Save()

    {

        var nextTitle = string.IsNullOrWhiteSpace(title.Text) ? "Untitled note" : title.Text.Trim();

        if (!changed && nextTitle == lastTitle) return;



        string body;

        if (isCodeMode)

        {

            var prefix = formatPicker.SelectedIndex switch

            {

                1 => PrefixMarkdown,

                2 => PrefixHtml,

                _ => PrefixAuto

            };

            body = prefix + (codeEditor.Text ?? "");

        }

        else

        {

            using var stream = new MemoryStream();

            new TextRange(editor.Document.ContentStart, editor.Document.ContentEnd).Save(stream, DataFormats.Rtf);

            body = PrefixRtf + Convert.ToBase64String(stream.ToArray());

        }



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

        if (isCodeMode && webViewReady && webView?.CoreWebView2 is not null)

        {

            webView.CoreWebView2.ShowPrintUI(CoreWebView2PrintDialogKind.Browser);

            return;

        }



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

        var heading = new Paragraph(new Run(title.Text))

        {

            FontSize = 24,

            FontWeight = FontWeights.Bold,

            Foreground = Brushes.Black,

            Margin = new Thickness(0, 0, 0, 14)

        };

        if (copy.Blocks.FirstBlock is not null)

            copy.Blocks.InsertBefore(copy.Blocks.FirstBlock, heading);

        else

            copy.Blocks.Add(heading);

        dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, title.Text);

    }

}

