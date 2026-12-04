using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Microsoft.AspNetCore.Builder;

namespace TradingWorkspace;

public partial class MainWindow : Window
{
    private readonly Store store = new();
    private readonly Dictionary<string, Button> nav = new();
    private Preferences settings;
    private WebApplication? bridge;
    private string page = "Home";
    private string batchId = "inbox";
    private string? noteId;
    private string noteSearch = "";
    private StackPanel? noteList;
    private ComboBox? batchPicker;
    private bool refreshing;
    private bool compact;
    private double normalWidth;
    private double normalHeight;
    private WindowState normalState;
    private Action? saveDraft;

    public MainWindow(bool startBridge = true)
    {
        InitializeComponent();
        settings = Store.LoadPreferences();
        ApplyTheme(settings.Theme);
        Topmost = settings.Floating;
        foreach (var (name, icon) in new[] { ("Home", "⌂"), ("Notes", "▤"), ("Calculators", "⊞"), ("Strategies", "◇"), ("Saved Img", "▧"), ("AI", "✦"), ("Settings", "⚙") })
        {
            var button = MakeButton(icon + "    " + name, () => Navigate(name));
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 2, 0, 2);
            button.Padding = new Thickness(12, 10, 8, 10);
            Navigation.Children.Add(button);
            nav.Add(name, button);
        }
        Navigate("Home");
        Loaded += async (_, _) =>
        {
            if (!startBridge) return;
            await StartBridgeAsync();
        };
        Closing += (_, _) => saveDraft?.Invoke();
        Closed += (_, _) => { if (bridge is not null) bridge.DisposeAsync().AsTask().GetAwaiter().GetResult(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && saveDraft is not null)
            {
                saveDraft();
                e.Handled = true;
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (page != "Saved Img" || e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
            PasteImage();
            e.Handled = true;
        };
    }

    private async Task StartBridgeAsync()
    {
        if (bridge is not null)
        {
            await bridge.DisposeAsync();
            bridge = null;
        }
        try
        {
            bridge = Bridge.Create(store, settings.PairingKey, () => Dispatcher.BeginInvoke(RefreshFromChrome));
            await bridge.StartAsync();
            StatusLabel.Text = "Chrome bridge ready · 127.0.0.1:43871";
        }
        catch (IOException)
        {
            StatusLabel.Text = "Chrome bridge port is in use";
        }
    }

    private void ApplyTheme(string theme)
    {
        var colors = theme switch
        {
            "Dark" => new[] { "#FCFCFC", "#BDB8B4", "#221D1A", "#1A1614", "#2B2622", "#423B35", "#EA2804" },
            "Midnight Slate" or "Slate" => new[] { "#F4F5F8", "#9CA3AF", "#161822", "#11131B", "#1C2030", "#2E3448", "#8B5CF6" },
            "Warm Cream" or "Light" => new[] { "#202020", "#646464", "#F3F0E8", "#F9F7F3", "#FFFFFF", "#DFDCD7", "#EA2804" },
            _ => new[] { "#231C32", "#685E78", "#F5EFFA", "#FAF8FF", "#FFFFFF", "#E6DEEF", "#7C3AED" } // Notatify Light
        };
        var keys = new[] { "Ink", "Muted", "Side", "Surface", "Card", "Line", "Accent" };
        for (int i = 0; i < keys.Length; i++)
            Resources[keys[i]] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i]));
    }

    private void UpdateSettings(Preferences value)
    {
        Store.SavePreferences(value);
        settings = value;
    }

    private Button MakeButton(string title, Action action, bool primary = false)
    {
        var button = new Button { Content = title };
        if (primary)
        {
            button.SetResourceReference(BackgroundProperty, "Accent");
            button.Foreground = Brushes.White;
        }
        button.Click += (_, _) => action();
        return button;
    }

    private TextBlock Text(string content, double size = 14, bool muted = false)
    {
        var label = new TextBlock { Text = content, FontSize = size, TextWrapping = TextWrapping.Wrap };
        if (size >= 23) label.FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./Fonts/#Bricolage Grotesque");
        label.SetResourceReference(ForegroundProperty, muted ? "Muted" : "Ink");
        return label;
    }

    private StackPanel Stack() => new();
    private static StackPanel Row() => new() { Orientation = Orientation.Horizontal };
    private static ScrollViewer Scroll(UIElement child) => new() { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private static void Space(Panel panel, double height = 14) => panel.Children.Add(new Border { Height = height });

    private Border Card(UIElement element, double padding = 18)
    {
        var card = new Border { Child = element, CornerRadius = new CornerRadius(16), Padding = new Thickness(padding), BorderThickness = new Thickness(1) };
        card.SetResourceReference(BackgroundProperty, "Card");
        card.SetResourceReference(BorderBrushProperty, "Line");
        return card;
    }

    private void Heading(Panel panel, string title, string? detail = null)
    {
        var heading = Text(title, 34);
        heading.FontWeight = FontWeights.SemiBold;
        panel.Children.Add(heading);
        if (detail is not null)
        {
            Space(panel, 6);
            panel.Children.Add(Text(detail, 14, true));
        }
        Space(panel, 18);
    }

    private void Navigate(string name)
    {
        saveDraft?.Invoke();
        saveDraft = null;
        page = name;
        LocationLabel.Text = Topmost ? $"{name}  ·  Floating" : name;
        foreach (var (key, button) in nav)
        {
            var selected = key == name;
            button.SetResourceReference(BackgroundProperty, selected ? "Card" : "Side");
            button.SetResourceReference(BorderBrushProperty, selected ? "Line" : "Side");
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
        FrameworkElement view = name switch
        {
            "Home" => Home(),
            "Notes" => Notes(),
            "Saved Img" => Gallery(),
            "Settings" => Settings(),
            _ => Placeholder(name)
        };
        ContentArea.Content = view;
        if (SystemParameters.ClientAreaAnimation)
        {
            var offset = new TranslateTransform();
            view.RenderTransform = offset;
            offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(5, 0, TimeSpan.FromMilliseconds(180))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(0.7, 1, TimeSpan.FromMilliseconds(210))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    private FrameworkElement Home()
    {
        var panel = Stack();
        var hour = DateTime.Now.Hour;
        var greeting = Stack();
        greeting.Children.Add(Text(DateTime.Now.ToString("dddd, d MMMM yyyy"), 13, true));
        Space(greeting, 6);
        Heading(greeting, hour < 12 ? "Good morning, Trader" : hour < 18 ? "Good afternoon, Trader" : "Good evening, Trader");
        var heroActions = Row();
        heroActions.Children.Add(MakeButton("Open Notes", () => Navigate("Notes"), true));
        heroActions.Children.Add(MakeButton("+ New Note", CreateNote));
        heroActions.Children.Add(MakeButton("Capture Screenshot", CaptureRegion));
        greeting.Children.Add(heroActions);
        var hero = Card(greeting, 24);
        hero.Background = new LinearGradientBrush(((SolidColorBrush)Resources["Side"]).Color,
            ((SolidColorBrush)Resources["Card"]).Color, 24);
        panel.Children.Add(hero);
        Space(panel, 16);

        // Live Workspace Stats Widgets
        var statsGrid = new Grid();
        for (int i = 0; i < 3; i++) statsGrid.ColumnDefinitions.Add(new ColumnDefinition());
        var allNotes = store.Notes();
        var allBatches = store.Batches();
        var allImages = store.Images();

        void AddStat(int col, string value, string label, Action onClick)
        {
            var box = Stack();
            var big = Text(value, 28);
            big.FontWeight = FontWeights.Bold;
            box.Children.Add(big);
            box.Children.Add(Text(label, 13, true));
            var card = Card(box, 16);
            card.Margin = new Thickness(col == 0 ? 0 : 8, 0, col == 2 ? 0 : 8, 0);
            card.Cursor = Cursors.Hand;
            card.MouseLeftButtonUp += (_, _) => onClick();
            Grid.SetColumn(card, col);
            statsGrid.Children.Add(card);
        }

        AddStat(0, allNotes.Count.ToString(), "Synced & Created Notes", () => Navigate("Notes"));
        AddStat(1, allBatches.Count.ToString(), "Note Batches / Sections", () => Navigate("Notes"));
        AddStat(2, allImages.Count.ToString(), "Saved Screenshots", () => Navigate("Saved Img"));
        panel.Children.Add(statsGrid);
        Space(panel, 16);

        var shortcuts = Stack();
        shortcuts.Children.Add(Text("Quick Shortcuts", 21));
        Space(shortcuts, 10);
        var actions = new WrapPanel();
        foreach (var shortcut in settings.Shortcuts) actions.Children.Add(MakeButton(shortcut, () => Navigate(shortcut)));
        actions.Children.Add(MakeButton("Customize", () => Navigate("Settings")));
        shortcuts.Children.Add(actions);
        panel.Children.Add(Card(shortcuts));
        Space(panel, 20);

        panel.Children.Add(Text("Recent Notes", 23));
        Space(panel, 10);
        var recent = allNotes.Take(8).ToList();
        var batchNames = allBatches.ToDictionary(b => b.Id, b => b.Name);
        if (recent.Count == 0)
            panel.Children.Add(Card(Text("Create a note or send a ChatGPT trading class lesson from Chrome to see it here.", 14, true)));
        foreach (var note in recent)
        {
            var bName = batchNames.TryGetValue(note.BatchId, out var found) ? found : "Inbox";
            var button = MakeButton($"{note.Title}\n{bName}  ·  Edited {LocalTime(note.Updated)}", () => { batchId = note.BatchId; noteId = note.Id; Navigate("Notes"); });
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 0, 7);
            panel.Children.Add(button);
        }
        return Scroll(panel);
    }

    private FrameworkElement Placeholder(string name)
    {
        var panel = Stack();
        Heading(panel, name, "Reserved for a future trading ecosystem module.");
        panel.Children.Add(Card(Text($"The {name} workspace is ready to be connected in the next phase of your Trading Ecosystem.", 14, true)));
        return panel;
    }

    private static string LocalTime(string time) => DateTimeOffset.Parse(time).LocalDateTime.ToString("d MMM yyyy, HH:mm");
    private static string NoteLabel(Note note) => $"{note.Title}\nEdited {LocalTime(note.Updated)}";

    private FrameworkElement Notes()
    {
        var dock = new DockPanel();
        var heading = Stack();
        var controls = Row();
        batchPicker = new ComboBox { Width = 176, Margin = new Thickness(0, 0, 8, 0), DisplayMemberPath = "Name", SelectedValuePath = "Id" };
        controls.Children.Add(batchPicker);
        controls.Children.Add(MakeButton("+ Batch", CreateBatch));
        controls.Children.Add(MakeButton("+ Create", CreateNote, true));

        var searchBox = new TextBox { Text = noteSearch, Width = 190, Margin = new Thickness(4, 0, 8, 0), Padding = new Thickness(10, 6, 10, 6), ToolTip = "Filter notes by title" };
        searchBox.TextChanged += (_, _) =>
        {
            noteSearch = searchBox.Text;
            UpdateNoteList(store.Notes(batchId, noteSearch));
        };
        controls.Children.Add(searchBox);

        if (noteId is not null)
        {
            controls.Children.Add(MakeButton("Delete Note", DeleteCurrentNote));
        }
        controls.Children.Add(MakeButton("Clear Batch", ClearCurrentBatch));

        heading.Children.Add(controls);
        Space(heading, 10);
        DockPanel.SetDock(heading, Dock.Top);
        dock.Children.Add(heading);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 0 : 226) });
        layout.ColumnDefinitions.Add(new ColumnDefinition());
        noteList = Stack();
        var listScroll = Scroll(noteList);
        listScroll.Margin = new Thickness(0, 0, 12, 0);
        layout.Children.Add(listScroll);
        var notes = store.Notes(batchId, noteSearch);
        var note = notes.FirstOrDefault(item => item.Id == noteId) ?? notes.FirstOrDefault();
        noteId = note?.Id;
        UpdateNoteList(notes);
        var currentBatchName = store.GetBatch(batchId)?.Name ?? "Inbox";
        var editor = note is null
            ? Card(Text("Click + Create to start a note or export a ChatGPT lesson from Chrome into this batch.", 15, true))
            : EditNote(note, currentBatchName);
        Grid.SetColumn(editor, 1);
        layout.Children.Add(editor);
        dock.Children.Add(layout);

        SetBatches();
        batchPicker.SelectionChanged += (_, _) =>
        {
            if (refreshing || batchPicker.SelectedValue is not string selected || selected == batchId) return;
            batchId = selected;
            noteId = null;
            Navigate("Notes");
        };
        return dock;
    }

    private void DeleteCurrentNote()
    {
        if (noteId is null) return;
        if (MessageBox.Show("Delete this note permanently?", "Trading Workspace", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        saveDraft = null;
        store.DeleteNote(noteId);
        noteId = null;
        StatusLabel.Text = "Note deleted";
        Navigate("Notes");
    }

    private void SetBatches()
    {
        if (batchPicker is null) return;
        refreshing = true;
        batchPicker.ItemsSource = store.Batches();
        batchPicker.SelectedValue = batchId;
        refreshing = false;
    }

    private void ClearCurrentBatch()
    {
        var count = store.Notes(batchId).Count;
        if (count == 0) return;
        var bName = store.GetBatch(batchId)?.Name ?? "this batch";
        if (MessageBox.Show($"Delete all {count} note(s) in '{bName}' permanently?", "Trading Workspace", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        saveDraft = null;
        store.DeleteNotesInBatch(batchId);
        noteId = null;
        StatusLabel.Text = $"Cleared {count} note(s)";
        Navigate("Notes");
    }

    private void DeleteNoteById(Note target)
    {
        if (MessageBox.Show($"Delete '{target.Title}' permanently?", "Trading Workspace", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;
        if (noteId == target.Id)
        {
            saveDraft = null;
            noteId = null;
        }
        store.DeleteNote(target.Id);
        StatusLabel.Text = "Note deleted";
        Navigate("Notes");
    }

    private void UpdateNoteList(List<Note> notes)
    {
        if (noteList is null) return;
        noteList.Children.Clear();
        foreach (var note in notes)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var del = MakeButton("✕", () => DeleteNoteById(note));
            del.Padding = new Thickness(7, 4, 7, 4);
            del.Margin = new Thickness(4, 0, 0, 0);
            del.ToolTip = "Delete note";
            del.VerticalAlignment = VerticalAlignment.Stretch;
            DockPanel.SetDock(del, Dock.Right);
            row.Children.Add(del);

            var label = Text(NoteLabel(note), 12.5);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.MaxHeight = 52;
            var button = MakeButton("", () => { noteId = note.Id; Navigate("Notes"); });
            button.Content = label;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0);
            if (note.Id == noteId) button.SetResourceReference(BorderBrushProperty, "Accent");
            row.Children.Add(button);
            noteList.Children.Add(row);
        }
    }

    private void RefreshFromChrome()
    {
        StatusLabel.Text = "Synced from Chrome · " + DateTime.Now.ToString("HH:mm");
        if (page == "Home") Navigate("Home");
        if (page != "Notes") return;
        if (noteId is null) { Navigate("Notes"); return; }
        SetBatches();
        UpdateNoteList(store.Notes(batchId, noteSearch));
    }

    private void CreateBatch()
    {
        var panel = new StackPanel { Margin = new Thickness(18) };
        var dialog = new Window { Owner = this, Title = "Create batch", Width = 360, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, Content = panel };
        var input = new TextBox { MaxLength = 80 };
        panel.Children.Add(Text("Batch / Section name"));
        Space(panel, 6);
        panel.Children.Add(input);
        Space(panel);
        var submit = MakeButton("Create batch", () =>
        {
            if (string.IsNullOrWhiteSpace(input.Text)) return;
            batchId = store.CreateBatch(input.Text).Id;
            noteId = null;
            dialog.DialogResult = true;
        }, true);
        submit.IsDefault = true;
        panel.Children.Add(submit);
        input.Focus();
        if (dialog.ShowDialog() == true) Navigate("Notes");
    }

    private void CreateNote()
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        noteId = Guid.NewGuid().ToString();
        store.Save(new(noteId, batchId, "Untitled note", "", "", "", now, now));
        Navigate("Notes");
    }

    private FrameworkElement EditNote(Note note, string currentBatchName)
    {
        var editor = new DocumentEditor(note, currentBatchName, (title, body) =>
        {
            var now = DateTimeOffset.UtcNow.ToString("O");
            store.Save(note with { Title = title, Body = body, Updated = now });
            StatusLabel.Text = "Note saved";
            UpdateNoteList(store.Notes(note.BatchId, noteSearch));
        }, CaptureForNote, bytes => store.AddImage("Note image · " + DateTime.Now.ToString("d MMM, HH:mm"), bytes));
        saveDraft = editor.Save;
        return editor;
    }

    private async Task<byte[]?> CaptureForNote()
    {
        Hide();
        try
        {
            await Task.Delay(220);
            return ScreenCapture.PickRegion();
        }
        finally { Show(); Activate(); }
    }

    private FrameworkElement Gallery()
    {
        var panel = Stack();
        Heading(panel, "Saved Img", "In-built region screenshot gallery — capture any part of your screen or paste with Ctrl+V.");
        var actions = Row();
        actions.Children.Add(MakeButton("Capture Region", CaptureRegion, true));
        actions.Children.Add(MakeButton("Paste Image (Ctrl+V)", PasteImage));
        panel.Children.Add(actions);
        Space(panel);
        var gallery = new WrapPanel();
        foreach (var item in store.Images())
        {
            var tile = Stack();
            var source = DecodeImage(item.Png, 460);
            var preview = new Image { Source = source, Width = 236, Height = 140, Stretch = Stretch.Uniform };
            var button = MakeButton("", () => ShowImage(item));
            button.Content = preview;
            button.Margin = new Thickness(0);
            tile.Children.Add(button);
            Space(tile, 8);
            var captionRow = new DockPanel();
            var del = MakeButton("✕", () =>
            {
                store.DeleteImage(item.Id);
                Navigate("Saved Img");
            });
            del.Padding = new Thickness(7, 3, 7, 3);
            del.Margin = new Thickness(6, 0, 0, 0);
            del.ToolTip = "Delete image";
            DockPanel.SetDock(del, Dock.Right);
            captionRow.Children.Add(del);
            captionRow.Children.Add(Text(item.Name, 12, true));
            tile.Children.Add(captionRow);
            var card = Card(tile, 10);
            card.Margin = new Thickness(0, 0, 12, 12);
            gallery.Children.Add(card);
        }
        if (gallery.Children.Count == 0) panel.Children.Add(Card(Text("Your captured and pasted trading screenshots will appear here.", 14, true)));
        panel.Children.Add(gallery);
        return Scroll(panel);
    }

    private static BitmapImage DecodeImage(byte[] bytes, int width = 0)
    {
        using var stream = new MemoryStream(bytes);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = stream;
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.DecodePixelWidth = width;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private void ShowImage(GalleryImage item)
    {
        var bmp = DecodeImage(item.Png);
        var dock = new DockPanel { Margin = new Thickness(12) };
        var bar = Row();
        bar.Margin = new Thickness(0, 0, 0, 10);
        bar.Children.Add(MakeButton("Copy to Clipboard", () =>
        {
            Clipboard.SetImage(bmp);
            StatusLabel.Text = "Image copied to clipboard";
        }, true));
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(new Image { Source = bmp, Stretch = Stretch.Uniform });
        var view = new Window { Owner = this, Title = item.Name, Width = 960, Height = 680, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = dock };
        view.ShowDialog();
    }

    private void PasteImage()
    {
        try
        {
            var image = Clipboard.GetImage();
            if (image is null) { StatusLabel.Text = "Clipboard has no image"; return; }
            using var stream = new MemoryStream();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(stream);
            store.AddImage("Pasted · " + DateTime.Now.ToString("d MMM, HH:mm"), stream.ToArray());
            Navigate("Saved Img");
        }
        catch (System.Runtime.InteropServices.ExternalException) { StatusLabel.Text = "Clipboard is busy. Try pasting again."; }
    }

    private async void CaptureRegion()
    {
        Hide();
        try
        {
            await Task.Delay(220);
            var data = ScreenCapture.PickRegion();
            if (data is not null)
                store.AddImage("Capture · " + DateTime.Now.ToString("d MMM, HH:mm"), data);
        }
        catch (System.Runtime.InteropServices.ExternalException) { StatusLabel.Text = "Screen capture unavailable"; }
        finally { Show(); Activate(); }
        Navigate("Saved Img");
    }

    private FrameworkElement Settings()
    {
        var panel = Stack();
        Heading(panel, "Settings", "Customize themes, floating overlay mode, Chrome extension sync, and dashboard shortcuts.");

        // Appearance & Floating
        var appearance = Stack();
        appearance.Children.Add(Text("Appearance & Floating Mode", 22));
        Space(appearance, 10);
        var themeRow = Row();
        themeRow.Children.Add(Text("Theme:   ", 14, true));
        var themeNames = new[] { "Notatify Light", "Warm Cream", "Dark", "Midnight Slate" };
        var currentTheme = themeNames.Contains(settings.Theme) ? settings.Theme : (settings.Theme == "Slate" ? "Midnight Slate" : "Notatify Light");
        var themes = new ComboBox { ItemsSource = themeNames, SelectedItem = currentTheme, Width = 190 };
        themes.SelectionChanged += (_, _) =>
        {
            if (themes.SelectedItem is not string theme) return;
            UpdateSettings(settings with { Theme = theme });
            ApplyTheme(theme);
        };
        themeRow.Children.Add(themes);
        appearance.Children.Add(themeRow);
        Space(appearance, 12);

        var floating = new CheckBox { Content = "Float above all apps (Always on top)", IsChecked = Topmost };
        floating.SetResourceReference(ForegroundProperty, "Ink");
        floating.Click += (_, _) =>
        {
            Topmost = floating.IsChecked == true;
            UpdateSettings(settings with { Floating = Topmost });
            LocationLabel.Text = Topmost ? $"{page}  ·  Floating" : page;
        };
        appearance.Children.Add(floating);
        Space(appearance, 10);

        var floatFeatureRow = Row();
        floatFeatureRow.Children.Add(Text("Single-feature floating focus:   ", 14, true));
        var floatFeatures = new[] { "Notes", "Saved Img", "Home" };
        var featurePicker = new ComboBox { ItemsSource = floatFeatures, SelectedItem = settings.FloatingFeature ?? "Notes", Width = 150, Margin = new Thickness(0, 0, 10, 0) };
        featurePicker.SelectionChanged += (_, _) =>
        {
            if (featurePicker.SelectedItem is not string f) return;
            UpdateSettings(settings with { FloatingFeature = f });
        };
        floatFeatureRow.Children.Add(featurePicker);
        floatFeatureRow.Children.Add(MakeButton("Launch Floating Feature", () =>
        {
            Topmost = true;
            UpdateSettings(settings with { Floating = true });
            Navigate(settings.FloatingFeature ?? "Notes");
            if (!compact) ToggleCompact(this, new RoutedEventArgs());
        }));
        appearance.Children.Add(floatFeatureRow);
        panel.Children.Add(Card(appearance));
        Space(panel);

        // Chrome Extension Pairing
        var pairing = Stack();
        pairing.Children.Add(Text("Connect Chrome Extension", 22));
        Space(pairing, 6);
        pairing.Children.Add(Text("Local bridge runs on http://127.0.0.1:43871. Copy this pairing key into the Trading Workspace Chrome extension.", 14, true));
        Space(pairing, 10);
        var keyRow = Row();
        keyRow.Children.Add(MakeButton("Copy Pairing Key", () =>
        {
            Clipboard.SetText(settings.PairingKey);
            StatusLabel.Text = "Pairing key copied to clipboard";
        }, true));
        keyRow.Children.Add(MakeButton("Regenerate Key", async () =>
        {
            var next = settings with { PairingKey = Store.GeneratePairingKey() };
            UpdateSettings(next);
            await StartBridgeAsync();
            Clipboard.SetText(next.PairingKey);
            StatusLabel.Text = "New pairing key generated & copied";
        }));
        pairing.Children.Add(keyRow);
        panel.Children.Add(Card(pairing));
        Space(panel);

        // Home Shortcuts
        var shortcuts = Stack();
        shortcuts.Children.Add(Text("Home Dashboard Shortcuts", 22));
        Space(shortcuts, 10);
        foreach (var name in new[] { "Notes", "Saved Img", "Calculators", "Strategies", "AI" })
        {
            var check = new CheckBox { Content = name, IsChecked = settings.Shortcuts.Contains(name), Margin = new Thickness(0, 0, 0, 8) };
            check.SetResourceReference(ForegroundProperty, "Ink");
            check.Click += (_, _) =>
            {
                var values = settings.Shortcuts.Where(item => item != name);
                if (check.IsChecked == true) values = values.Append(name);
                UpdateSettings(settings with { Shortcuts = values.ToArray() });
            };
            shortcuts.Children.Add(check);
        }
        panel.Children.Add(Card(shortcuts));
        return Scroll(panel);
    }

    private void ToggleCompact(object sender, RoutedEventArgs e)
    {
        compact = !compact;
        if (compact)
        {
            normalState = WindowState;
            normalWidth = RestoreBounds.Width;
            normalHeight = RestoreBounds.Height;
            WindowState = WindowState.Normal;
            MinWidth = 450;
            MinHeight = 360;
            Width = 520;
            Height = 640;
            Rail.Visibility = Visibility.Collapsed;
            RailColumn.Width = new GridLength(0);
            CompactButton.Content = "Full workspace";
        }
        else
        {
            MinWidth = 850;
            MinHeight = 560;
            Width = Math.Max(MinWidth, normalWidth);
            Height = Math.Max(MinHeight, normalHeight);
            WindowState = normalState;
            Rail.Visibility = Visibility.Visible;
            RailColumn.Width = new GridLength(224);
            CompactButton.Content = "Compact view";
        }
        Navigate(page);
    }
}
