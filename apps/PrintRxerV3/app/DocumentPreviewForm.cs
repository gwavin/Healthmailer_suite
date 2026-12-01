using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.Versioning;
using System.Windows.Forms;

namespace PrintRxerV3.App;

[SupportedOSPlatform("windows")]
public sealed class DocumentPreviewForm : Form
{
    private const double MinZoom = 0.50;
    private const double MaxZoom = 3.00;
    private const double ZoomStep = 0.25;

    private readonly IReadOnlyList<Image> _pages;
    private readonly PreviewCanvas _canvas;
    private readonly Label _pageLabel = new() { AutoSize = true, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(10, 9, 10, 0) };
    private readonly Label _zoomHintLabel = new()
    {
        AutoSize = true,
        ForeColor = Color.FromArgb(95, 110, 128),
        TextAlign = ContentAlignment.MiddleLeft,
        Margin = new Padding(6, 9, 10, 0)
    };
    private readonly Button _previousButton = CreateButton("Previous page", 124);
    private readonly Button _nextButton = CreateButton("Next page", 124);
    private int _pageIndex;

    public DocumentPreviewForm(IReadOnlyList<byte[]> pageImages)
    {
        if (pageImages.Count == 0)
        {
            throw new ArgumentException("Document preview requires at least one page.", nameof(pageImages));
        }

        _pages = pageImages.Select(LoadImage).ToArray();
        Text = "Document preview";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(1020, 880);
        MinimumSize = new Size(680, 540);
        ShowInTaskbar = false;
        KeyPreview = true;
        Font = new Font("Segoe UI", 9.5F);
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(35, 49, 65);

        Panel banner = new()
        {
            Dock = DockStyle.Top,
            Height = 36,
            BackColor = Color.FromArgb(232, 241, 246),
            Padding = new Padding(14, 8, 14, 6)
        };
        banner.Controls.Add(new Label
        {
            Text = "Controlled in-app clinical preview — rendered in memory only (no external viewer or file export).",
            AutoSize = true,
            ForeColor = Color.FromArgb(24, 86, 111),
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Dock = DockStyle.Left
        });

        _canvas = new PreviewCanvas(UpdateZoomIndicator)
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(52, 58, 66)
        };

        Button closeButton = CreateButton("Close", 104);
        closeButton.DialogResult = DialogResult.OK;

        _previousButton.Click += (_, _) => ShowPage(_pageIndex - 1);
        _nextButton.Click += (_, _) => ShowPage(_pageIndex + 1);

        TableLayoutPanel footer = new()
        {
            Dock = DockStyle.Bottom,
            Height = 54,
            ColumnCount = 5,
            Padding = new Padding(10, 8, 10, 8),
            BackColor = Color.FromArgb(245, 247, 250)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        footer.Controls.Add(_previousButton, 0, 0);
        footer.Controls.Add(_nextButton, 1, 0);
        footer.Controls.Add(_pageLabel, 2, 0);
        footer.Controls.Add(_zoomHintLabel, 3, 0);
        footer.Controls.Add(closeButton, 4, 0);

        Controls.Add(_canvas);
        Controls.Add(banner);
        Controls.Add(footer);
        AcceptButton = closeButton;
        CancelButton = closeButton;
        KeyDown += HandlePreviewKeyDown;
        FormClosed += (_, _) => DisposePages();
        ShowPage(0);
    }

    private void HandlePreviewKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.PageUp:
            case Keys.Left when !_canvas.IsZoomedIn:
                if (_pageIndex > 0)
                {
                    ShowPage(_pageIndex - 1);
                    e.Handled = true;
                }
                break;
            case Keys.PageDown:
            case Keys.Right when !_canvas.IsZoomedIn:
                if (_pageIndex < _pages.Count - 1)
                {
                    ShowPage(_pageIndex + 1);
                    e.Handled = true;
                }
                break;
            case Keys.Home when e.Control:
                ShowPage(0);
                e.Handled = true;
                break;
            case Keys.End when e.Control:
                ShowPage(_pages.Count - 1);
                e.Handled = true;
                break;
            case Keys.Oemplus:
            case Keys.Add:
                _canvas.AdjustZoom(ZoomStep);
                e.Handled = true;
                break;
            case Keys.OemMinus:
            case Keys.Subtract:
                _canvas.AdjustZoom(-ZoomStep);
                e.Handled = true;
                break;
            case Keys.D0:
            case Keys.NumPad0:
                _canvas.ResetZoomToPage();
                e.Handled = true;
                break;
        }
    }

    private void ShowPage(int index)
    {
        _pageIndex = Math.Clamp(index, 0, _pages.Count - 1);
        _canvas.SetPage(_pages[_pageIndex]);
        _pageLabel.Text = "Page " + (_pageIndex + 1) + " of " + _pages.Count;
        _previousButton.Enabled = _pageIndex > 0;
        _nextButton.Enabled = _pageIndex < _pages.Count - 1;
        UpdateZoomIndicator();
    }

    private void UpdateZoomIndicator()
    {
        string zoomText = _canvas.ZoomPercentText;
        _zoomHintLabel.Text = "Zoom: " + zoomText + "  •  Ctrl+Wheel or +/- to zoom, 0 to reset, drag to pan";
    }

    private void DisposePages()
    {
        _canvas.SetPage(null);
        foreach (Image page in _pages)
        {
            page.Dispose();
        }
    }

    private static Image LoadImage(byte[] bytes)
    {
        using MemoryStream stream = new(bytes);
        using Image source = Image.FromStream(stream);
        return new Bitmap(source);
    }

    private static Button CreateButton(string text, int width)
    {
        Button button = new()
        {
            Text = text,
            Width = width,
            Height = 36,
            Margin = new Padding(0, 0, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(35, 49, 65)
        };
        button.FlatAppearance.BorderColor = Color.FromArgb(190, 203, 214);
        button.FlatAppearance.MouseOverBackColor = Color.FromArgb(231, 239, 245);
        return button;
    }

    private sealed class PreviewCanvas : ScrollableControl
    {
        private const int CanvasPadding = 24;
        private readonly Action _onZoomChanged;
        private Image? _image;
        private double? _manualZoom;
        private bool _dragging;
        private Point _dragOrigin;
        private Point _scrollOrigin;

        public PreviewCanvas(Action onZoomChanged)
        {
            _onZoomChanged = onZoomChanged;
            DoubleBuffered = true;
            AutoScroll = true;
            TabStop = true;
        }

        public bool IsZoomedIn => _manualZoom is > 1.01;

        public string ZoomPercentText => Math.Round(EffectiveScale * 100).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";

        private double EffectiveScale
        {
            get
            {
                if (_image is null)
                {
                    return 1.0;
                }

                if (_manualZoom is double custom)
                {
                    return custom;
                }

                int availableWidth = Math.Max(64, ClientSize.Width - CanvasPadding * 2);
                int availableHeight = Math.Max(64, ClientSize.Height - CanvasPadding * 2);
                double scaleX = (double)availableWidth / Math.Max(1, _image.Width);
                double scaleY = (double)availableHeight / Math.Max(1, _image.Height);
                return Math.Clamp(Math.Min(scaleX, scaleY), 0.15, 2.0);
            }
        }

        public void SetPage(Image? image)
        {
            _image = image;
            _manualZoom = null;
            AutoScrollPosition = Point.Empty;
            UpdateScrollBounds();
            Invalidate();
        }

        public void ResetZoomToPage()
        {
            _manualZoom = null;
            AutoScrollPosition = Point.Empty;
            UpdateScrollBounds();
            _onZoomChanged();
            Invalidate();
        }

        public void AdjustZoom(double delta)
        {
            if (_image is null)
            {
                return;
            }

            double next = Math.Clamp(EffectiveScale + delta, MinZoom, MaxZoom);
            _manualZoom = next;
            UpdateScrollBounds();
            _onZoomChanged();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_manualZoom is null)
            {
                UpdateScrollBounds();
                _onZoomChanged();
            }
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) == Keys.Control)
            {
                AdjustZoom(e.Delta > 0 ? 0.15 : -0.15);
                return;
            }

            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Left && (HorizontalScroll.Visible || VerticalScroll.Visible))
            {
                _dragging = true;
                _dragOrigin = e.Location;
                _scrollOrigin = new Point(-AutoScrollPosition.X, -AutoScrollPosition.Y);
                Cursor = Cursors.SizeAll;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging)
            {
                return;
            }

            int dx = e.X - _dragOrigin.X;
            int dy = e.Y - _dragOrigin.Y;
            AutoScrollPosition = new Point(Math.Max(0, _scrollOrigin.X - dx), Math.Max(0, _scrollOrigin.Y - dy));
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Cursor = Cursors.Default;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_image is null)
            {
                return;
            }

            double scale = EffectiveScale;
            int drawWidth = Math.Max(1, (int)Math.Round(_image.Width * scale));
            int drawHeight = Math.Max(1, (int)Math.Round(_image.Height * scale));
            int offsetX = Math.Max(CanvasPadding, (ClientSize.Width - drawWidth) / 2) + AutoScrollPosition.X;
            int offsetY = Math.Max(CanvasPadding, (ClientSize.Height - drawHeight) / 2) + AutoScrollPosition.Y;

            Rectangle pageRect = new(offsetX, offsetY, drawWidth, drawHeight);
            Rectangle shadowRect = new(offsetX + 5, offsetY + 6, drawWidth, drawHeight);
            using (SolidBrush shadowBrush = new(Color.FromArgb(90, 0, 0, 0)))
            {
                e.Graphics.FillRectangle(shadowBrush, shadowRect);
            }

            e.Graphics.FillRectangle(Brushes.White, pageRect);
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            e.Graphics.DrawImage(_image, pageRect);
            using Pen borderPen = new(Color.FromArgb(180, 190, 200));
            e.Graphics.DrawRectangle(borderPen, pageRect);
        }

        private void UpdateScrollBounds()
        {
            if (_image is null || _manualZoom is null)
            {
                AutoScrollMinSize = Size.Empty;
                return;
            }

            double scale = EffectiveScale;
            int width = (int)Math.Round(_image.Width * scale) + CanvasPadding * 2;
            int height = (int)Math.Round(_image.Height * scale) + CanvasPadding * 2;
            AutoScrollMinSize = new Size(width, height);
        }
    }
}
