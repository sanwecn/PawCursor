using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

// PawCursor Studio — modern frameless control panel with a live high-refresh-rate 3D kitten stage.
// All fonts use GraphicsUnit.Pixel inside the DPI-scaled world transform so layout
// stays crisp and identical across 100%, 125%, 150%, 175% and 200% Windows DPI.
sealed class StudioWindow : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    const float LogicalW = 732f, LogicalH = 520f;
    const float TitleH = 54f, LeftW = 280f;

    public sealed class State
    {
        public int Coat, Size, VolumeIndex, Lang;
        public bool Yarn, HideFromCapture, Paused;
        public float Dpi;
    }

    public event Action<int> CoatPicked;
    public event Action<string> ActionPicked;
    public event Action<int> SizePicked;
    public event Action<int> VolumePicked;
    public event Action YarnToggled;
    public event Action CaptureHideToggled;
    public event Action<int> LangPicked;
    public event Action PauseToggled;
    public event Action QuitRequested;

    struct HitZone
    {
        public RectangleF Rect;
        public string Tag;
        public int Index;
    }

    static readonly string[] ActionKeys =
    {
        "wash", "knead", "pounce", "meow",
        "pawLeft", "pawRight", "pawBoth", "roll",
        "purr360", "spinFall", "sleep", "wake"
    };
    static readonly int[] VolLevels = { 0, 15, 35, 65, 100 };

    readonly Stopwatch watch = Stopwatch.StartNew();
    readonly Kitten previewKitten = new Kitten();
    readonly List<HitZone> zones = new List<HitZone>();
    Cat previewCat;
    State current = new State { Dpi = 1f };

    float dpi = 1f;
    bool dark;
    int activeTab; // 0 = Appearance, 1 = Actions, 2 = Audio & Language
    string hoverTag = "";
    int hoverIndex = -1;
    double lastTick;
    string queuedPreviewDemo = "";
    int queuedPreviewPress;
    PointF stagePointer = new PointF(124, 158);
    bool stageReset = true;
    string currentActionLabel = "";

    public StudioWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        Text = "PawCursor Studio";
    }

    static bool DetectDarkTheme()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (key != null)
                {
                    object val = key.GetValue("AppsUseLightTheme");
                    if (val is int) return ((int)val) == 0;
                }
            }
        }
        catch (Exception) { }
        return false;
    }

    void ApplyDwmFrame()
    {
        if (!IsHandleCreated) return;
        try
        {
            int corner = 2; // DWMWCP_ROUND (Windows 11 native rounded corners + shadow)
            DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int));
            int border = dark ? 0x00464050 : 0x00C8BEB4;
            DwmSetWindowAttribute(Handle, 34, ref border, sizeof(int));
        }
        catch (Exception) { }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDwmFrame();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (previewCat != null) { previewCat.Dispose(); previewCat = null; }
        }
        base.Dispose(disposing);
    }

    public void SyncState(State s)
    {
        current = s;
        if (Visible) Invalidate();
    }

    public void OpenNear(Point cursorScreen, Rectangle workArea, State s)
    {
        current = s;
        dark = DetectDarkTheme();
        dpi = Math.Max(1f, s.Dpi);
        int w = (int)Math.Ceiling(LogicalW * dpi);
        int h = (int)Math.Ceiling(LogicalH * dpi);
        Size = new Size(w, h);
        if (previewCat == null) previewCat = new Cat(2);

        int x = workArea.Left + (workArea.Width - w) / 2;
        int y = workArea.Top + (workArea.Height - h) / 2;
        int cx = cursorScreen.X - w / 2, cy = cursorScreen.Y - h / 2;
        int pad = (int)Math.Round(16 * dpi);
        x = Math.Max(workArea.Left + pad, Math.Min(workArea.Right - w - pad, (x + cx * 2) / 3));
        y = Math.Max(workArea.Top + pad, Math.Min(workArea.Bottom - h - pad, (y + cy * 2) / 3));
        Location = new Point(x, y);

        hoverTag = ""; hoverIndex = -1;
        zones.Clear();
        stageReset = true;
        lastTick = watch.Elapsed.TotalSeconds;
        ApplyDwmFrame();
        if (!Visible) Show();
        Activate();
        Invalidate();
    }

    public void HidePanel()
    {
        if (Visible) Hide();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            HidePanel();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    Rectangle StagePixelRect()
    {
        int x = Math.Max(0, (int)Math.Floor(22f * dpi) - 2);
        int y = Math.Max(0, (int)Math.Floor((TitleH + 42f) * dpi) - 2);
        int r = (int)Math.Ceiling((22f + LeftW - 44f) * dpi) + 2;
        int b = (int)Math.Ceiling((TitleH + 42f + 224f) * dpi) + 2;
        return new Rectangle(x, y, r - x, b - y);
    }

    public void PulseStage()
    {
        if (!Visible || IsDisposed) return;
        double now = watch.Elapsed.TotalSeconds;
        double dt = Math.Max(.001, Math.Min(.05, now - lastTick));
        lastTick = now;
        StepPreview(now, dt);
        Invalidate(StagePixelRect());
    }

    void StepPreview(double now, double dt)
    {
        var f = new FrameInput
        {
            time = now,
            dt = dt,
            x = stagePointer.X,
            y = stagePointer.Y,
            width = 240,
            height = 240,
            unit = 1.16,
            press = queuedPreviewPress,
            demo = queuedPreviewDemo,
            reset = stageReset
        };
        queuedPreviewDemo = "";
        queuedPreviewPress = 0;
        stageReset = false;
        previewKitten.Step(f);
    }

    static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    static void FillRound(Graphics g, RectangleF r, float radius, Color fill, Color border, float penW)
    {
        using (var path = RoundedRect(r, radius))
        {
            if (fill.A > 0) using (var br = new SolidBrush(fill)) g.FillPath(br, path);
            if (border.A > 0 && penW > 0) using (var pn = new Pen(border, penW)) g.DrawPath(pn, path);
        }
    }

    static void DrawMiniCat(Graphics g, float cx, float cy, float size, int coat)
    {
        Color[] furs = { Color.FromArgb(29,26,41), Color.FromArgb(255,157,73), Color.FromArgb(255,253,248), Color.FromArgb(255,241,216), Color.FromArgb(200,207,216), Color.FromArgb(192,144,107), Color.FromArgb(245,223,192) };
        Color[] marks = { Color.FromArgb(13,11,23), Color.FromArgb(193,91,39), Color.FromArgb(134,138,148), Color.FromArgb(50,43,55), Color.FromArgb(66,72,85), Color.FromArgb(77,48,39), Color.FromArgb(66,45,50) };
        Color[] eyes = { Color.FromArgb(255,204,83), Color.FromArgb(255,237,175), Color.FromArgb(85,200,197), Color.FromArgb(230,186,80), Color.FromArgb(175,212,92), Color.FromArgb(190,214,100), Color.FromArgb(93,202,250) };
        Color[] rims = { Color.FromArgb(244,244,240), Color.FromArgb(255,245,234), Color.FromArgb(130,124,145), Color.FromArgb(139,105,91), Color.FromArgb(88,98,114), Color.FromArgb(107,71,53), Color.FromArgb(137,103,96) };

        var st = g.Save();
        g.TranslateTransform(cx, cy);
        float s = size / 64f;
        g.ScaleTransform(s, s);
        g.TranslateTransform(-32f, -34f);

        Color fur = furs[coat], mark = marks[coat], eye = eyes[coat], rim = rims[coat];
        Color apricot = Color.FromArgb(244, 140, 69);
        Color earL = coat == 6 || coat == 3 ? mark : fur;
        Color earR = coat == 6 ? mark : coat == 3 ? apricot : fur;

        PointF[] leftEar = { new PointF(15, 29), new PointF(14, 11), new PointF(28, 20) };
        PointF[] rightEar = { new PointF(49, 29), new PointF(50, 11), new PointF(36, 20) };

        using (var rimPen = new Pen(rim, 3.2f) { LineJoin = LineJoin.Round })
        {
            using (var bL = new SolidBrush(earL)) { g.FillPolygon(bL, leftEar); g.DrawPolygon(rimPen, leftEar); }
            using (var bR = new SolidBrush(earR)) { g.FillPolygon(bR, rightEar); g.DrawPolygon(rimPen, rightEar); }
            using (var bF = new SolidBrush(fur)) { g.FillEllipse(bF, 12, 19, 40, 34); g.DrawEllipse(rimPen, 12, 19, 40, 34); }
        }
        using (var pink = new SolidBrush(Color.FromArgb(185, 255, 152, 162)))
        {
            g.FillPolygon(pink, new[] { new PointF(17.5f, 25), new PointF(16.8f, 15.5f), new PointF(25, 21.5f) });
            g.FillPolygon(pink, new[] { new PointF(46.5f, 25), new PointF(47.2f, 15.5f), new PointF(39, 21.5f) });
        }
        if (coat == 6)
        {
            using (var m = new SolidBrush(Color.FromArgb(236, mark)))
                g.FillEllipse(m, 18.5f, 27f, 27f, 19f);
        }
        else if (coat == 3)
        {
            using (var clip = new GraphicsPath())
            {
                clip.AddEllipse(12, 19, 40, 34);
                var st2 = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                using (var b1 = new SolidBrush(mark)) g.FillEllipse(b1, 8, 13, 25, 22);
                using (var b2 = new SolidBrush(apricot)) g.FillEllipse(b2, 33, 13, 24, 21);
                g.Restore(st2);
            }
        }
        else if (coat == 2)
        {
            using (var h = new GraphicsPath())
            {
                h.AddBezier(32, 32, 26, 28, 25.5f, 22.5f, 29, 22.5f);
                h.AddBezier(29, 22.5f, 31, 22.5f, 32, 24.5f, 32, 25.5f);
                h.AddBezier(32, 25.5f, 32, 24.5f, 33, 22.5f, 35, 22.5f);
                h.AddBezier(35, 22.5f, 38.5f, 22.5f, 38, 28, 32, 32);
                using (var br = new SolidBrush(mark)) g.FillPath(br, h);
            }
        }
        else if (coat == 1 || coat == 4 || coat == 5)
        {
            using (var pen = new Pen(mark, 2.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, 28.5f, 21, 29.5f, 27);
                g.DrawLine(pen, 32, 20, 32, 27);
                g.DrawLine(pen, 35.5f, 21, 34.5f, 27);
            }
        }
        using (var irisB = new SolidBrush(eye))
        using (var pupB = new SolidBrush(Color.FromArgb(22, 18, 30)))
        using (var hiB = new SolidBrush(Color.White))
        {
            g.FillEllipse(irisB, 19.2f, 30.8f, 9.6f, 9.6f);
            g.FillEllipse(irisB, 35.2f, 30.8f, 9.6f, 9.6f);
            g.FillEllipse(pupB, 20.8f, 32.4f, 6.4f, 6.4f);
            g.FillEllipse(pupB, 36.8f, 32.4f, 6.4f, 6.4f);
            g.FillEllipse(hiB, 21.6f, 32.8f, 2.8f, 2.8f);
            g.FillEllipse(hiB, 37.6f, 32.8f, 2.8f, 2.8f);
        }
        using (var bl = new SolidBrush(Color.FromArgb(125, 255, 138, 152)))
        {
            g.FillEllipse(bl, 15, 39.2f, 6.4f, 3.6f);
            g.FillEllipse(bl, 42.6f, 39.2f, 6.4f, 3.6f);
        }
        using (var nb = new SolidBrush(coat == 0 || coat == 6 ? Color.FromArgb(252, 166, 161) : Color.FromArgb(181, 101, 98)))
            g.FillPolygon(nb, new[] { new PointF(30, 39.2f), new PointF(34, 39.2f), new PointF(32, 41.6f) });

        g.Restore(st);
    }

    static void DrawPawIcon(Graphics g, float x, float y, Color ink, float scale)
    {
        using (var br = new SolidBrush(ink))
        {
            g.FillEllipse(br, x - 4.8f * scale, y - 0.6f * scale, 9.6f * scale, 7.0f * scale);
            g.FillEllipse(br, x - 6.8f * scale, y - 5.6f * scale, 3.4f * scale, 4.0f * scale);
            g.FillEllipse(br, x - 1.8f * scale, y - 7.6f * scale, 3.6f * scale, 4.2f * scale);
            g.FillEllipse(br, x + 3.2f * scale, y - 5.6f * scale, 3.4f * scale, 4.0f * scale);
        }
    }

    void AddZone(RectangleF r, string tag, int index)
    {
        zones.Add(new HitZone { Rect = r, Tag = tag, Index = index });
    }

    bool IsHover(string tag, int index)
    {
        return hoverTag == tag && hoverIndex == index;
    }

    public void RenderTo(Graphics g, bool darkMode, bool recordZones)
    {
        if (recordZones) zones.Clear();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        Locale loc = Locale.Get(current.Lang);

        // Warm porcelain Light palette / Cozy obsidian Dark palette
        Color bg = darkMode ? Color.FromArgb(26, 25, 32) : Color.FromArgb(248, 246, 241);
        Color titleBg = darkMode ? Color.FromArgb(34, 32, 42) : Color.FromArgb(255, 253, 250);
        Color stagePane = darkMode ? Color.FromArgb(30, 28, 37) : Color.FromArgb(242, 239, 233);
        Color card = darkMode ? Color.FromArgb(40, 38, 49) : Color.FromArgb(255, 254, 252);
        Color cardHover = darkMode ? Color.FromArgb(52, 49, 64) : Color.FromArgb(255, 247, 239);
        Color border = darkMode ? Color.FromArgb(66, 62, 78) : Color.FromArgb(224, 217, 208);
        Color accent = darkMode ? Color.FromArgb(242, 152, 74) : Color.FromArgb(234, 126, 54);
        Color accentSoft = darkMode ? Color.FromArgb(66, 48, 38) : Color.FromArgb(255, 240, 224);
        Color ink = darkMode ? Color.FromArgb(242, 239, 236) : Color.FromArgb(44, 38, 35);
        Color muted = darkMode ? Color.FromArgb(164, 158, 174) : Color.FromArgb(120, 110, 102);
        Color danger = Color.FromArgb(222, 78, 78);

        using (var bgB = new SolidBrush(bg)) g.FillRectangle(bgB, 0, 0, LogicalW, LogicalH);

        // IMPORTANT: Every font uses GraphicsUnit.Pixel so it scales strictly once
        // via g.ScaleTransform(dpi, dpi), preventing GDI+ double-scaling on 125-200% DPI!
        using (var titleFont = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var badgeFont = new Font("Segoe UI", 11f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var btnFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var secFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var nameFont = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var subFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var chipFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var tabFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var itemFont = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var noteFont = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Regular, GraphicsUnit.Pixel))
        using (var inkB = new SolidBrush(ink))
        using (var mutedB = new SolidBrush(muted))
        using (var fmtL = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        using (var fmtC = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
        using (var fmtR = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
        {
            // 1. Top Title Bar
            using (var tb = new SolidBrush(titleBg)) g.FillRectangle(tb, 0, 0, LogicalW, TitleH);
            using (var sep = new Pen(border, 1f)) g.DrawLine(sep, 0, TitleH, LogicalW, TitleH);

            DrawPawIcon(g, 26, TitleH * .5f + 1, accent, 1.1f);
            SizeF titleSz = g.MeasureString(loc.StudioTitle, titleFont);
            g.DrawString(loc.StudioTitle, titleFont, inkB, new RectangleF(44, 0, titleSz.Width + 12, TitleH), fmtL);

            // Alt+P badge placed dynamically right after measured title width (never overlaps or clips)
            float badgeX = 44 + titleSz.Width + 12;
            var badgeR = new RectangleF(badgeX, (TitleH - 22) * .5f, 52, 22);
            FillRound(g, badgeR, 7f, stagePane, border, 1f);
            g.DrawString("Alt+P", badgeFont, mutedB, badgeR, fmtC);

            // Pause/Resume pill button (auto-sized with generous padding)
            string pauseTxt = current.Paused ? loc.Resume : loc.Pause;
            float pauseW = Math.Max(92f, g.MeasureString(pauseTxt, btnFont).Width + 28f);
            var pauseR = new RectangleF(LogicalW - 56 - pauseW, (TitleH - 30) * .5f, pauseW, 30);
            bool pHov = IsHover("pause", 0);
            FillRound(g, pauseR, 15f, current.Paused ? accent : pHov ? cardHover : bg, current.Paused || pHov ? accent : border, 1.15f);
            using (var pb = new SolidBrush(current.Paused ? Color.White : ink))
                g.DrawString(pauseTxt, btnFont, pb, pauseR, fmtC);
            if (recordZones) AddZone(pauseR, "pause", 0);

            // Hide (X) button
            var closeR = new RectangleF(LogicalW - 44, (TitleH - 30) * .5f, 30, 30);
            bool cHov = IsHover("hide", 0);
            FillRound(g, closeR, 9f, cHov ? cardHover : Color.Transparent, cHov ? border : Color.Transparent, 1f);
            using (var cp = new Pen(cHov ? ink : muted, 1.7f) { StartCap = LineCap.Round })
            {
                g.DrawLine(cp, closeR.X + 9.5f, closeR.Y + 9.5f, closeR.Right - 9.5f, closeR.Bottom - 9.5f);
                g.DrawLine(cp, closeR.Right - 9.5f, closeR.Y + 9.5f, closeR.X + 9.5f, closeR.Bottom - 9.5f);
            }
            if (recordZones) AddZone(closeR, "hide", 0);

            // 2. Left Live Interactive Stage Pane
            using (var sp = new SolidBrush(stagePane)) g.FillRectangle(sp, 0, TitleH + 1, LeftW, LogicalH - TitleH - 1);
            using (var sep = new Pen(border, 1f)) g.DrawLine(sep, LeftW, TitleH, LeftW, LogicalH);

            float lx = 22, lwPane = LeftW - 44;
            g.DrawString(loc.StageTitle, secFont, mutedB, new RectangleF(lx, TitleH + 16, lwPane, 20), fmtL);

            // Live 3D Cat Stage Card
            var stageR = new RectangleF(lx, TitleH + 42, lwPane, 246);
            FillRound(g, stageR, 18f, card, border, 1.15f);
            if (recordZones) AddZone(stageR, "stage", 0);

            if (previewCat == null) previewCat = new Cat(2);
            if (stageReset) StepPreview(1.0, .016);
            using (var clip = RoundedRect(stageR, 18f))
            {
                var st = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                g.TranslateTransform(stageR.X + stageR.Width * .5f, stageR.Y + stageR.Height * .73f);
                g.ScaleTransform(1.24f, 1.24f);
                previewCat.Draw(g, current.Coat, previewKitten.pose, watch.Elapsed.TotalSeconds);
                g.Restore(st);
            }

            // Current Coat Name & Status
            g.DrawString(loc.Coats[current.Coat], nameFont, inkB, new RectangleF(lx, stageR.Bottom + 14, lwPane, 22), fmtC);
            string statusLine = !string.IsNullOrEmpty(currentActionLabel) ? currentActionLabel : (current.Paused ? loc.PausedNote : loc.RunningNote);
            g.DrawString(statusLine, subFont, mutedB, new RectangleF(lx, stageR.Bottom + 38, lwPane, 18), fmtC);

            // 3 Quick Stage Demo Chips (spacious, crisp short labels)
            float chipY = stageR.Bottom + 66, chipGap = 8f, chipW = (lwPane - chipGap * 2) / 3f;
            for (int i = 0; i < 3; i++)
            {
                var cr = new RectangleF(lx + i * (chipW + chipGap), chipY, chipW, 32);
                bool hov = IsHover("quick", i);
                FillRound(g, cr, 10f, hov ? accentSoft : card, hov ? accent : border, 1.1f);
                using (var cb = new SolidBrush(hov ? accent : ink))
                    g.DrawString(loc.QuickChips[i], chipFont, cb, cr, fmtC);
                if (recordZones) AddZone(cr, "quick", i);
            }

            // Bottom Quit Button (power icon dynamically centered next to measured label)
            var quitR = new RectangleF(lx, LogicalH - 50, lwPane, 34);
            bool qHov = IsHover("quit", 0);
            FillRound(g, quitR, 11f, qHov ? danger : card, qHov ? danger : border, 1.1f);
            Color qInk = qHov ? Color.White : muted;
            SizeF qTextSz = g.MeasureString(loc.Quit, chipFont);
            float qGroupW = 18 + qTextSz.Width;
            float qStartX = quitR.X + (quitR.Width - qGroupW) * .5f;
            using (var qp = new Pen(qInk, 1.6f) { StartCap = LineCap.Round })
            {
                float qx = qStartX + 6, qy = quitR.Y + quitR.Height * .5f;
                g.DrawArc(qp, qx - 5, qy - 5, 10, 10, -55, 290);
                g.DrawLine(qp, qx, qy - 6.4f, qx, qy - 1);
            }
            using (var qb = new SolidBrush(qInk))
                g.DrawString(loc.Quit, chipFont, qb, new RectangleF(qStartX + 18, quitR.Y, qTextSz.Width + 4, quitR.Height), fmtL);
            if (recordZones) AddZone(quitR, "quit", 0);

            // 3. Right Tabbed Control Area (generous 24px side padding)
            float rx = LeftW + 24, rw = LogicalW - LeftW - 48;
            var tabBarR = new RectangleF(rx, TitleH + 18, rw, 40);
            FillRound(g, tabBarR, 13f, stagePane, border, 1f);

            string[] tabLabels = { loc.TabLook, loc.TabActions, loc.TabSettings };
            float tabW = (rw - 8) / 3f;
            for (int i = 0; i < 3; i++)
            {
                var tr = new RectangleF(tabBarR.X + 4 + i * tabW, tabBarR.Y + 4, tabW, 32);
                bool active = activeTab == i, hov = IsHover("tab", i);
                if (active) FillRound(g, tr, 10f, accent, accent, 0);
                else if (hov) FillRound(g, tr, 10f, cardHover, Color.Transparent, 0);
                using (var tb = new SolidBrush(active ? Color.White : hov ? ink : muted))
                    g.DrawString(tabLabels[i], tabFont, tb, tr, fmtC);
                if (recordZones) AddZone(tr, "tab", i);
            }

            float contentY = tabBarR.Bottom + 18;

            if (activeTab == 0)
            {
                // Tab 0: 7 Coats + Random 2x4 Grid + Size 3-segment selector
                g.DrawString(loc.CoatSection, secFont, mutedB, new RectangleF(rx, contentY, rw, 20), fmtL);
                float cy = contentY + 26, cGap = 12f, rGap = 11f;
                float cw = (rw - cGap) / 2f, ch = 53f;
                for (int i = 0; i < 7; i++)
                {
                    int col = i % 2, row = i / 2;
                    var cr = new RectangleF(rx + col * (cw + cGap), cy + row * (ch + rGap), cw, ch);
                    bool sel = current.Coat == i, hov = IsHover("coat", i);
                    FillRound(g, cr, 13f, sel ? accentSoft : hov ? cardHover : card, sel ? accent : hov ? accent : border, sel ? 1.8f : 1.05f);
                    DrawMiniCat(g, cr.X + 26, cr.Y + ch * .5f, 34, i);
                    using (var tb = new SolidBrush(sel ? (darkMode ? Color.White : Color.FromArgb(148, 66, 18)) : ink))
                        g.DrawString(loc.Coats[i], itemFont, tb, new RectangleF(cr.X + 50, cr.Y, cr.Width - 58, ch), fmtL);
                    if (recordZones) AddZone(cr, "coat", i);
                }

                // 8th symmetric slot: Surprise / Random Coat button
                var randR = new RectangleF(rx + (cw + cGap), cy + 3 * (ch + rGap), cw, ch);
                bool rHov = IsHover("randomCoat", 0);
                FillRound(g, randR, 13f, rHov ? accentSoft : stagePane, rHov ? accent : border, rHov ? 1.5f : 1.05f);
                float dx = randR.X + 26, dy = randR.Y + ch * .5f;
                Color dCol = rHov ? accent : muted;
                using (var dp = new Pen(dCol, 1.6f))
                using (var dr = RoundedRect(new RectangleF(dx - 8.5f, dy - 8.5f, 17, 17), 4f))
                    g.DrawPath(dp, dr);
                using (var db = new SolidBrush(dCol))
                {
                    g.FillEllipse(db, dx - 5.2f, dy - 5.2f, 2.8f, 2.8f);
                    g.FillEllipse(db, dx + 2.4f, dy - 5.2f, 2.8f, 2.8f);
                    g.FillEllipse(db, dx - 1.4f, dy - 1.4f, 2.8f, 2.8f);
                    g.FillEllipse(db, dx - 5.2f, dy + 2.4f, 2.8f, 2.8f);
                    g.FillEllipse(db, dx + 2.4f, dy + 2.4f, 2.8f, 2.8f);
                }
                using (var tb = new SolidBrush(rHov ? accent : muted))
                    g.DrawString(loc.RandomCoat, itemFont, tb, new RectangleF(randR.X + 50, randR.Y, randR.Width - 58, ch), fmtL);
                if (recordZones) AddZone(randR, "randomCoat", 0);

                // Size Selector at bottom of Tab 0
                float sy = LogicalH - 86;
                using (var sep = new Pen(border, 1f)) g.DrawLine(sep, rx, sy - 12, rx + rw, sy - 12);
                g.DrawString(loc.SizeSection, secFont, mutedB, new RectangleF(rx, sy, rw, 20), fmtL);
                var sizeBarR = new RectangleF(rx, sy + 26, rw, 40);
                FillRound(g, sizeBarR, 12f, stagePane, border, 1f);
                float sw = (rw - 8) / 3f;
                for (int i = 0; i < 3; i++)
                {
                    var sr = new RectangleF(sizeBarR.X + 4 + i * sw, sizeBarR.Y + 4, sw, 32);
                    bool sel = current.Size == i, hov = IsHover("size", i);
                    if (sel) FillRound(g, sr, 9f, accent, accent, 0);
                    else if (hov) FillRound(g, sr, 9f, cardHover, Color.Transparent, 0);
                    using (var sb = new SolidBrush(sel ? Color.White : ink))
                        g.DrawString(loc.Sizes[i], itemFont, sb, sr, fmtC);
                    if (recordZones) AddZone(sr, "size", i);
                }
            }
            else if (activeTab == 1)
            {
                // Tab 1: 12 Action Preview Buttons (2 cols x 6 rows)
                float ay = contentY, cGap = 12f, rGap = 11f;
                float aw = (rw - cGap) / 2f, ah = 51f;
                for (int i = 0; i < ActionKeys.Length; i++)
                {
                    int col = i % 2, row = i / 2;
                    var ar = new RectangleF(rx + col * (aw + cGap), ay + row * (ah + rGap), aw, ah);
                    bool hov = IsHover("action", i);
                    FillRound(g, ar, 13f, hov ? accentSoft : card, hov ? accent : border, hov ? 1.5f : 1.05f);
                    Color pCol = hov ? accent : muted;
                    using (var pb = new SolidBrush(pCol))
                        g.FillPolygon(pb, new[] { new PointF(ar.X + 18, ar.Y + ah * .5f - 5), new PointF(ar.X + 18, ar.Y + ah * .5f + 5), new PointF(ar.X + 27, ar.Y + ah * .5f) });
                    using (var tb = new SolidBrush(hov ? (darkMode ? Color.White : Color.FromArgb(148, 66, 18)) : ink))
                        g.DrawString(loc.StudioActions[i], itemFont, tb, new RectangleF(ar.X + 38, ar.Y, ar.Width - 46, ah), fmtL);
                    if (recordZones) AddZone(ar, "action", i);
                }
            }
            else
            {
                // Tab 2: Volume + Yarn Toggle + Capture-Hide Toggle + 5 Languages + Hotkey Hint
                var volCard = new RectangleF(rx, contentY, rw, 86);
                FillRound(g, volCard, 14f, card, border, 1.05f);
                g.DrawString(loc.VolumeSection, secFont, mutedB, new RectangleF(volCard.X + 16, volCard.Y + 10, 180, 20), fmtL);
                string volText = VolLevels[current.VolumeIndex] == 0 ? loc.Mute : VolLevels[current.VolumeIndex] + "%";
                g.DrawString(volText, itemFont, inkB, new RectangleF(volCard.Right - 96, volCard.Y + 10, 80, 20), fmtR);

                float vw = (rw - 32 - 32) / 5f;
                for (int i = 0; i < 5; i++)
                {
                    var vr = new RectangleF(volCard.X + 16 + i * (vw + 8), volCard.Y + 38, vw, 34);
                    bool sel = current.VolumeIndex == i, hov = IsHover("vol", i);
                    FillRound(g, vr, 10f, sel ? accent : hov ? cardHover : stagePane, sel ? accent : border, 1f);
                    string lbl = i == 0 ? loc.Mute : VolLevels[i] + "%";
                    using (var vb = new SolidBrush(sel ? Color.White : ink))
                        g.DrawString(lbl, chipFont, vb, vr, fmtC);
                    if (recordZones) AddZone(vr, "vol", i);
                }

                // Yarn toggle card
                var yarnCard = new RectangleF(rx, volCard.Bottom + 10, rw, 50);
                bool yHov = IsHover("yarn", 0);
                FillRound(g, yarnCard, 14f, yHov ? cardHover : card, yHov ? accent : border, 1.05f);
                using (var yp = new Pen(Color.FromArgb(236, 92, 138), 1.8f) { StartCap = LineCap.Round })
                {
                    float yx = yarnCard.X + 26, yy = yarnCard.Y + 25;
                    g.DrawEllipse(yp, yx - 7, yy - 7, 14, 14);
                    g.DrawArc(yp, yx - 5.5f, yy - 4, 11, 7, 15, 150);
                    g.DrawBezier(yp, yx + 5, yy + 5, yx + 8.5f, yy + 7.5f, yx + 9.5f, yy + 2, yx + 12.5f, yy + 5);
                }
                g.DrawString(loc.YarnLabel, itemFont, inkB, new RectangleF(yarnCard.X + 48, yarnCard.Y, rw - 116, yarnCard.Height), fmtL);
                var togR = new RectangleF(yarnCard.Right - 58, yarnCard.Y + 12, 44, 26);
                FillRound(g, togR, 13f, current.Yarn ? accent : border, Color.Transparent, 0);
                float knobX = current.Yarn ? togR.Right - 22 : togR.X + 3;
                using (var kb = new SolidBrush(Color.White))
                    g.FillEllipse(kb, knobX, togR.Y + 3, 20, 20);
                if (recordZones) AddZone(yarnCard, "yarn", 0);

                // Hide from screenshots / recording toggle card
                var capCard = new RectangleF(rx, yarnCard.Bottom + 10, rw, 50);
                bool cHideHov = IsHover("captureHide", 0);
                FillRound(g, capCard, 14f, cHideHov ? cardHover : card, cHideHov ? accent : border, 1.05f);
                Color camCol = current.HideFromCapture ? accent : muted;
                using (var cp = new Pen(camCol, 1.75f) { StartCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    float cx = capCard.X + 26, cy2 = capCard.Y + 25;
                    using (var cr = RoundedRect(new RectangleF(cx - 8.5f, cy2 - 5.5f, 17, 11.5f), 2.5f))
                        g.DrawPath(cp, cr);
                    g.DrawEllipse(cp, cx - 3f, cy2 - 2.5f, 6f, 6f);
                    if (current.HideFromCapture)
                        g.DrawLine(cp, cx - 9.5f, cy2 + 7.5f, cx + 9.5f, cy2 - 7.5f);
                }
                g.DrawString(loc.CaptureHideLabel, itemFont, inkB, new RectangleF(capCard.X + 48, capCard.Y, rw - 116, capCard.Height), fmtL);
                var capTog = new RectangleF(capCard.Right - 58, capCard.Y + 12, 44, 26);
                FillRound(g, capTog, 13f, current.HideFromCapture ? accent : border, Color.Transparent, 0);
                float capKnob = current.HideFromCapture ? capTog.Right - 22 : capTog.X + 3;
                using (var kb = new SolidBrush(Color.White))
                    g.FillEllipse(kb, capKnob, capTog.Y + 3, 20, 20);
                if (recordZones) AddZone(capCard, "captureHide", 0);

                // Language card
                var langCard = new RectangleF(rx, capCard.Bottom + 10, rw, 102);
                FillRound(g, langCard, 14f, card, border, 1.05f);
                g.DrawString(loc.LanguageSection, secFont, mutedB, new RectangleF(langCard.X + 16, langCard.Y + 10, 220, 20), fmtL);
                float lw = (rw - 32 - 16) / 3f;
                for (int i = 0; i < Locale.Count; i++)
                {
                    int col = i % 3, row = i / 3;
                    var lr = new RectangleF(langCard.X + 16 + col * (lw + 8), langCard.Y + 34 + row * 32, lw, 27);
                    bool sel = current.Lang == i, hov = IsHover("lang", i);
                    FillRound(g, lr, 9f, sel ? accent : hov ? cardHover : stagePane, sel ? accent : border, 1f);
                    using (var lb = new SolidBrush(sel ? Color.White : ink))
                        g.DrawString(Locale.NativeNames[i], chipFont, lb, lr, fmtC);
                    if (recordZones) AddZone(lr, "lang", i);
                }

                // Hotkey tip note
                var tipR = new RectangleF(rx, langCard.Bottom + 10, rw, 44);
                FillRound(g, tipR, 12f, stagePane, border, 1f);
                using (var fmtWrap = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center })
                    g.DrawString(loc.HotkeyHint, noteFont, mutedB, new RectangleF(tipR.X + 14, tipR.Y + 4, tipR.Width - 28, tipR.Height - 8), fmtWrap);
            }
        }

        using (var outP = new Pen(border, 1f))
            g.DrawRectangle(outP, 0.5f, 0.5f, LogicalW - 1f, LogicalH - 1f);
    }

    void RenderStageOnly(Graphics g, bool darkMode)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.Bilinear;
        Color stagePane = darkMode ? Color.FromArgb(30, 28, 37) : Color.FromArgb(242, 239, 233);
        Color card = darkMode ? Color.FromArgb(40, 38, 49) : Color.FromArgb(255, 254, 252);
        Color border = darkMode ? Color.FromArgb(66, 62, 78) : Color.FromArgb(224, 217, 208);

        float lx = 22, lwPane = LeftW - 44;
        var stageR = new RectangleF(lx, TitleH + 42, lwPane, 224);
        using (var sp = new SolidBrush(stagePane))
            g.FillRectangle(sp, lx - 3, TitleH + 39, lwPane + 6, 230);
        FillRound(g, stageR, 18f, card, border, 1.15f);

        if (previewCat == null) previewCat = new Cat(2);
        if (stageReset) StepPreview(1.0, .016);
        using (var clip = RoundedRect(stageR, 18f))
        {
            var st = g.Save();
            g.SetClip(clip, CombineMode.Intersect);
            g.TranslateTransform(stageR.X + stageR.Width * .5f, stageR.Y + stageR.Height * .73f);
            g.ScaleTransform(1.24f, 1.24f);
            previewCat.Draw(g, current.Coat, previewKitten.pose, watch.Elapsed.TotalSeconds);
            g.Restore(st);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.ScaleTransform(dpi, dpi);
        if (zones.Count > 0 && StagePixelRect().Contains(e.ClipRectangle))
        {
            RenderStageOnly(e.Graphics, dark);
            return;
        }
        RenderTo(e.Graphics, dark, true);
    }

    bool FindZone(Point clientPt, out string tag, out int idx)
    {
        float lx = clientPt.X / dpi, ly = clientPt.Y / dpi;
        for (int i = zones.Count - 1; i >= 0; i--)
        {
            if (zones[i].Rect.Contains(lx, ly))
            {
                tag = zones[i].Tag;
                idx = zones[i].Index;
                return true;
            }
        }
        tag = ""; idx = -1;
        return false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        string tag; int idx;
        FindZone(e.Location, out tag, out idx);
        if (tag == "stage")
        {
            float lx = e.X / dpi, ly = e.Y / dpi;
            stagePointer = new PointF(Math.Max(30, Math.Min(210, (lx - 22) * 1.05f)), Math.Max(40, Math.Min(210, (ly - (TitleH + 42)) * 1.05f)));
        }
        if (tag != hoverTag || idx != hoverIndex)
        {
            hoverTag = tag; hoverIndex = idx;
            Cursor = tag != "" && tag != "stage" ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (hoverTag != "") { hoverTag = ""; hoverIndex = -1; Invalidate(); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        string tag; int idx;
        FindZone(e.Location, out tag, out idx);
        if (tag == "" && e.Y / dpi <= TitleH)
        {
            ReleaseCapture();
            SendMessage(Handle, 0xA1, 0x2, 0);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        string tag; int idx;
        if (!FindZone(e.Location, out tag, out idx)) return;

        Locale loc = Locale.Get(current.Lang);
        if (tag == "hide") { HidePanel(); return; }
        if (tag == "pause") { if (PauseToggled != null) PauseToggled(); return; }
        if (tag == "quit") { HidePanel(); if (QuitRequested != null) QuitRequested(); return; }
        if (tag == "tab") { activeTab = idx; Invalidate(); return; }
        if (tag == "stage") { queuedPreviewPress = 1; currentActionLabel = loc.StudioActions[4]; return; }
        if (tag == "coat") { if (CoatPicked != null) CoatPicked(idx); currentActionLabel = ""; return; }
        if (tag == "randomCoat")
        {
            int next = (current.Coat + 1 + new Random(Environment.TickCount).Next(6)) % 7;
            if (CoatPicked != null) CoatPicked(next);
            currentActionLabel = "";
            return;
        }
        if (tag == "size") { if (SizePicked != null) SizePicked(idx); return; }
        if (tag == "vol") { if (VolumePicked != null) VolumePicked(idx); return; }
        if (tag == "yarn") { if (YarnToggled != null) YarnToggled(); return; }
        if (tag == "captureHide") { if (CaptureHideToggled != null) CaptureHideToggled(); return; }
        if (tag == "lang") { if (LangPicked != null) LangPicked(idx); return; }
        if (tag == "quick" || tag == "action")
        {
            string key = (tag == "quick" && idx == 2) ? "swats3" : ActionKeys[idx];
            currentActionLabel = tag == "quick" ? loc.QuickChips[idx] : loc.StudioActions[idx];
            if (key == "swats3") queuedPreviewPress = 3;
            else queuedPreviewDemo = key;
            if (ActionPicked != null) ActionPicked(key);
            Invalidate();
        }
    }

    // Headless render helper that sets REAL physical DPI on the bitmap (e.g. 144 DPI for 150%)
    // so automated tests catch any DPI-dependent font scaling glitches!
    public Bitmap Snapshot(State s, int tab, bool darkMode)
    {
        current = s;
        activeTab = tab;
        hoverTag = ""; hoverIndex = -1;
        if (previewCat == null) previewCat = new Cat(2);
        stageReset = true;
        StepPreview(1.0, .016);
        float sc = Math.Max(1f, s.Dpi);
        var bmp = new Bitmap((int)Math.Ceiling(LogicalW * sc), (int)Math.Ceiling(LogicalH * sc), PixelFormat.Format32bppPArgb);
        bmp.SetResolution(96f * sc, 96f * sc);
        using (var g = Graphics.FromImage(bmp))
        {
            g.ScaleTransform(sc, sc);
            RenderTo(g, darkMode, false);
        }
        return bmp;
    }
}
