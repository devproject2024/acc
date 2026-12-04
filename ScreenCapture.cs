using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace TradingWorkspace;

internal sealed class ScreenCapture : Form
{
    private readonly Bitmap desktop;
    private Point? origin;
    private Rectangle selection;

    private ScreenCapture(Rectangle bounds, Bitmap desktop)
    {
        this.desktop = desktop;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        DoubleBuffered = true;
        KeyPreview = true;
    }

    public static byte[]? PickRegion()
    {
        var bounds = SystemInformation.VirtualScreen;
        using var desktop = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(desktop))
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        using var picker = new ScreenCapture(bounds, desktop);
        if (picker.ShowDialog() != DialogResult.OK) return null;
        using var result = desktop.Clone(picker.selection, PixelFormat.Format32bppArgb);
        using var stream = new MemoryStream();
        result.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(desktop, 0, 0);
        using var shade = new SolidBrush(Color.FromArgb(140, 24, 17, 42));
        using var shadeArea = new Region(ClientRectangle);
        if (selection.Width > 0 && selection.Height > 0) shadeArea.Exclude(selection);
        e.Graphics.FillRegion(shade, shadeArea);
        using var pen = new Pen(Color.White, 2);
        if (selection.Width > 0 && selection.Height > 0) e.Graphics.DrawRectangle(pen, selection);
        else TextRenderer.DrawText(e.Graphics, "Drag to capture a region · Esc to cancel", Font, new Point(24, 24), Color.White);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        origin = e.Location;
        Capture = true;
    }

    private void UpdateSelection(Point point)
    {
        if (origin is not Point start) return;
        selection = Rectangle.Intersect(new Rectangle(Point.Empty, desktop.Size), Rectangle.FromLTRB(
            Math.Min(start.X, point.X), Math.Min(start.Y, point.Y),
            Math.Max(start.X, point.X), Math.Max(start.Y, point.Y)));
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e) => UpdateSelection(e.Location);

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || origin is null) return;
        UpdateSelection(e.Location);
        origin = null;
        Capture = false;
        if (selection.Width > 2 && selection.Height > 2) DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape) return base.ProcessCmdKey(ref msg, keyData);
        DialogResult = DialogResult.Cancel;
        return true;
    }
}
