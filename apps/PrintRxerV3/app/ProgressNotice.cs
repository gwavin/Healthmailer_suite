using System.Drawing;
using System.Runtime.Versioning;
using System.Windows.Forms;

namespace PrintRxerV3.App;

[SupportedOSPlatform("windows")]
public sealed class ProgressNotice : Form
{
    public ProgressNotice(string message)
    {
        Text = "Preparing print job";
        Width = 480;
        Height = 190;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ControlBox = false;
        Font = new Font("Segoe UI", 10F);
        BackColor = Color.FromArgb(245, 247, 250);
        ForeColor = Color.FromArgb(35, 49, 65);

        TableLayoutPanel root = new()
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(22, 18, 22, 18)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        Label title = new()
        {
            Text = "printRxer — Preparing clinical document",
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            ForeColor = Color.FromArgb(24, 86, 111),
            AutoSize = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 8)
        };

        Label label = new()
        {
            Text = message,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };

        ProgressBar progress = new()
        {
            Dock = DockStyle.Bottom,
            Height = 14,
            Style = ProgressBarStyle.Marquee,
            MarqueeAnimationSpeed = 25
        };

        root.Controls.Add(title, 0, 0);
        root.Controls.Add(label, 0, 1);
        root.Controls.Add(progress, 0, 2);
        Controls.Add(root);
    }
}
