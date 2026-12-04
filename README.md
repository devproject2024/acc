# Trading Workspace for Windows (v0.3.0)

Native C# / WPF (.NET 10) desktop app with SQLite storage, local Chrome Bridge (`http://127.0.0.1:43871`), in-built screen region capture, and a modern rich Notes editor.

## Quick Setup
1. **Build or Download EXE on Windows (.NET 10 SDK):**
   ```powershell
   dotnet publish TradingWorkspace.csproj -c Release -r win-x64 --self-contained true -o publish
   .\publish\TradingWorkspace.exe
   ```
   *(Or push this repository to GitHub and trigger the included `.github/workflows/windows.yml` workflow to produce `TradingWorkspace.exe` automatically!)*
2. **Connect the Chrome Extension:**
   - Open `chrome://extensions`, turn on **Developer mode**, click **Load unpacked**, and select the extracted `trading-workspace-extension` folder.
   - In the Windows app, go to **Settings → Copy Pairing Key**.
   - Click the **Trading Workspace** extension icon in Chrome, paste the pairing key, and click **Connect & Sync Batches**.
3. **Sync ChatGPT Lessons:**
   - Open any conversation on `https://chatgpt.com`.
   - Click the **EXPORT** button near ChatGPT's submit box to open the **Select Messages** panel.
   - Pick **All**, **Questions**, or **Answers**, choose or create a Notes **Batch**, select **Send to Notes App** (or **Markdown** / **PDF**), and click **EXPORT**.

## Key Features
- **Home Dashboard**: Time-based greeting, live stats widgets (notes, batches, screenshots), customizable Quick Shortcuts, and Recent Notes.
- **Notes Editor**: Breadcrumb navigation, collapsible **Document Outline** sidebar, full formatting ribbon (Undo/Redo, Zoom, Headings, Fonts, Size stepper, Bold/Italic/Underline/Strikethrough, Colors, Highlight, Alignment, Lists, Tables, Images, Print/PDF), and a **floating dark selection toolbar**.
- **Saved Img**: In-built drag-to-capture screen snipping tool + clipboard paste (`Ctrl+V`) + modern gallery with lightbox copy & delete.
- **Floating Overlay Mode**: Enable **Always on top** in Settings and launch **Single-feature floating focus** (or toggle **Compact view** anytime).
- **4 Themes**: Notatify Light, Warm Cream, Dark, and Midnight Slate.
