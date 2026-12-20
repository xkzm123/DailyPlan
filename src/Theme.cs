using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 亮色主题：浅灰蓝底 + 白色圆角卡片 + 深灰蓝文字。
    /// 主色取自新图标的浅蓝 #98C4D8（压深以保证按钮/文字对比度），奶油 #EFD9A0 只做达标与强调。
    /// </summary>
    static class Theme
    {
        // 画布与表面
        public static readonly Color Bg = Color.FromArgb(243, 247, 249);
        public static readonly Color Card = Color.White;
        public static readonly Color CardHover = Color.FromArgb(250, 253, 254);
        public static readonly Color Border = Color.FromArgb(221, 230, 236);
        public static readonly Color Divider = Color.FromArgb(232, 239, 243);

        // 文字
        public static readonly Color Text = Color.FromArgb(30, 39, 47);
        public static readonly Color Secondary = Color.FromArgb(75, 92, 105);
        public static readonly Color Muted = Color.FromArgb(112, 128, 140);
        public static readonly Color DisabledText = Color.FromArgb(155, 168, 178);

        // 浅蓝主色（图标蓝 #98C4D8 的深色可读版本）
        public static readonly Color AccentPale = Color.FromArgb(152, 196, 216);   // #98C4D8 图标原色
        public static readonly Color Accent = Color.FromArgb(47, 116, 145);        // #2F7491 主按钮/强调文字
        public static readonly Color AccentHover = Color.FromArgb(39, 102, 128);
        public static readonly Color AccentDown = Color.FromArgb(32, 86, 108);
        public static readonly Color AccentSoft = Color.FromArgb(234, 244, 248);
        public static readonly Color AccentSoftHover = Color.FromArgb(223, 238, 245);
        public static readonly Color AccentBorder = Color.FromArgb(180, 214, 228);

        // 奶油色（图标原色 #EFD9A0，只用于达标/完成态）
        public static readonly Color Cream = Color.FromArgb(239, 217, 160);       // #EFD9A0
        public static readonly Color CreamSoft = Color.FromArgb(253, 247, 229);
        public static readonly Color CreamHover = Color.FromArgb(251, 241, 212);
        public static readonly Color CreamBorder = Color.FromArgb(232, 209, 150);
        public static readonly Color CreamInk = Color.FromArgb(122, 88, 22);
        public static readonly Color CreamProgress = Color.FromArgb(214, 172, 88);

        // 轨道、输入与危险态
        public static readonly Color Track = Color.FromArgb(223, 233, 239);
        public static readonly Color TrackSoft = Color.FromArgb(240, 245, 248);
        public static readonly Color InputBg = Color.FromArgb(247, 250, 252);
        public static readonly Color InputBorder = Color.FromArgb(208, 221, 229);
        public static readonly Color Danger = Color.FromArgb(181, 66, 66);
        public static readonly Color DangerSoft = Color.FromArgb(253, 240, 240);
        public static readonly Color DangerHover = Color.FromArgb(251, 230, 230);
        public static readonly Color DangerBorder = Color.FromArgb(236, 201, 201);
        public static readonly Color DisabledFill = Color.FromArgb(241, 245, 247);
        public static readonly Color DisabledBorder = Color.FromArgb(229, 235, 239);

        public static Font Ui(float pixelSize, FontStyle style)
        {
            try { return new Font("Microsoft YaHei UI", pixelSize, style, GraphicsUnit.Pixel); }
            catch
            {
                try { return new Font("Microsoft YaHei", pixelSize, style, GraphicsUnit.Pixel); }
                catch { return new Font(FontFamily.GenericSansSerif, pixelSize, style, GraphicsUnit.Pixel); }
            }
        }

        public static Font Mono(float pixelSize, FontStyle style)
        {
            try { return new Font("Consolas", pixelSize, style, GraphicsUnit.Pixel); }
            catch { return new Font(FontFamily.GenericMonospace, pixelSize, style, GraphicsUnit.Pixel); }
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)Math.Round(a.A + (b.A - a.A) * t),
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static float Ease(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            SetRoundedRect(p, r, radius);
            return p;
        }

        /// <summary>把已有路径重置为圆角矩形，供热路径复用，避免每次重绘创建新的 GDI+ 路径对象。</summary>
        public static void SetRoundedRect(GraphicsPath p, RectangleF r, float radius)
        {
            p.Reset();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.2f) { p.AddRectangle(r); return; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
        }

        /// <summary>窗体/托盘图标：优先使用 exe 旁边的 ICO，其次 exe 内嵌资源。</summary>
        public static Icon LoadAppIcon(int size)
        {
            try
            {
                if (!string.IsNullOrEmpty(AppPaths.IconFile) && File.Exists(AppPaths.IconFile))
                    return new Icon(AppPaths.IconFile, size, size);
            }
            catch { }
            try { return Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }
            return (Icon)SystemIcons.Application.Clone();
        }

        /// <summary>按父级表面颜色绘制文字/图标，避免在白色卡片上出现灰色底块。</summary>
        public static Color SurfaceOf(Control control)
        {
            Control p = control == null ? null : control.Parent;
            return p != null ? p.BackColor : Bg;
        }

        /// <summary>和 clock 项目一样：强制浅色标题栏 + Win11 圆角，旧系统不支持时静默忽略。</summary>
        public static void Modernize(Form form)
        {
            if (form == null || !form.IsHandleCreated) return;
            try
            {
                int light = 0; // DWMWA_USE_IMMERSIVE_DARK_MODE = 0，禁止跟随系统深色标题栏
                Native.DwmSetWindowAttribute(form.Handle, 20, ref light, sizeof(int));
            }
            catch { }
            try
            {
                int round = 2; // DWMWCP_ROUND
                Native.DwmSetWindowAttribute(form.Handle, 33, ref round, sizeof(int));
            }
            catch { }
        }
    }

    /// <summary>白色圆角卡片，抗锯齿绘制；子控件直接放在卡片上，四角露出父级底色。</summary>
    sealed class Card : Panel
    {
        public Color FillColor = Theme.Card;
        public Color BorderColor = Theme.Border;
        public int Radius = 12;
        public bool DrawBorder = true;

        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundedRect(r, Radius))
            using (var fill = new SolidBrush(FillColor))
            {
                g.FillPath(fill, path);
                if (DrawBorder)
                {
                    using (var pen = new Pen(BorderColor, 1f)) g.DrawPath(pen, path);
                }
            }
        }
    }

    /// <summary>页头应用图标：直接绘制 ICO 的 32bpp 透明图像，与托盘/快捷方式保持同一套颜色。</summary>
    sealed class LogoBox : Control
    {
        readonly Icon icon;

        public LogoBox(Icon icon, int size)
        {
            this.icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Size = new Size(size, size);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (icon == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            try { g.DrawIcon(icon, new Rectangle(0, 0, Width, Height)); } catch { }
        }
    }

    /// <summary>浅色圆角输入区域：内部 TextBox 使用同一底色并留出内边距。</summary>
    sealed class FieldBox : Panel
    {
        public int Radius = 8;

        public FieldBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.InputBg;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Theme.Card);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundedRect(r, Radius))
            using (var fill = new SolidBrush(Theme.InputBg))
            using (var pen = new Pen(Theme.InputBorder, 1f))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>自绘圆角按钮：Primary 为浅蓝深色实心，Danger 为红字白底，其余为白底细边框。</summary>
    sealed class SoftButton : Button
    {
        bool hover, down, primary, danger;

        public bool Primary
        {
            get { return primary; }
            set { primary = value; Invalidate(); }
        }

        public bool Danger
        {
            get { return danger; }
            set { danger = value; Invalidate(); }
        }

        public SoftButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui(13f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            Size = new Size(96, 34);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null) BackColor = Parent.BackColor;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(BackColor);

            Color fill, border, text;
            if (!Enabled)
            {
                fill = Theme.DisabledFill;
                border = Theme.DisabledBorder;
                text = Theme.DisabledText;
            }
            else if (primary)
            {
                fill = down ? Theme.AccentDown : (hover ? Theme.AccentHover : Theme.Accent);
                border = fill;
                text = Color.White;
            }
            else if (danger)
            {
                fill = down ? Theme.DangerHover : (hover ? Theme.DangerSoft : Theme.Card);
                border = hover || down ? Theme.DangerBorder : Color.FromArgb(228, 207, 207);
                text = Theme.Danger;
            }
            else
            {
                fill = down ? Theme.AccentSoftHover : (hover ? Color.FromArgb(246, 250, 252) : Theme.Card);
                border = hover || down ? Theme.AccentBorder : Theme.Border;
                text = Theme.Text;
            }

            float radius = Math.Min(8f, Height / 2f);
            RectangleF rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            using (GraphicsPath path = Theme.RoundedRect(rect, radius))
            using (var b = new SolidBrush(fill))
            using (var p = new Pen(border, 1f))
            {
                g.FillPath(b, path);
                g.DrawPath(p, path);
            }

            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            if (Focused && ShowFocusCues)
            {
                RectangleF fr = new RectangleF(3f, 3f, Width - 6f, Height - 6f);
                using (GraphicsPath fp = Theme.RoundedRect(fr, Math.Max(1f, radius - 2f)))
                using (var pen = new Pen(primary ? Color.FromArgb(220, 240, 248, 251) : Theme.Accent, 1f))
                    g.DrawPath(pen, fp);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) down = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { down = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Font != null) { try { Font.Dispose(); } catch { } }
            base.Dispose(disposing);
        }
    }

    /// <summary>扁平开关：关闭为浅灰轨道，打开为浅蓝主色，滑块只做 150ms 过渡。</summary>
    sealed class SoftSwitch : Control
    {
        const int AnimMs = 150;
        bool on;
        float anim;
        Timer timer;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return on; }
            set
            {
                if (on == value) return;
                on = value;
                StartAnim();
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public SoftSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            Size = new Size(46, 26);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            if (Parent != null) BackColor = Parent.BackColor;
        }

        void StartAnim()
        {
            if (timer == null)
            {
                timer = new Timer();
                timer.Interval = 15;
                timer.Tick += delegate { StepAnim(); };
            }
            if (!timer.Enabled) timer.Start();
        }

        void StepAnim()
        {
            float target = on ? 1f : 0f;
            float step = 15f / AnimMs;
            anim = anim < target ? Math.Min(target, anim + step) : Math.Max(target, anim - step);
            Invalidate();
            if (Math.Abs(anim - target) < 0.001f)
            {
                anim = target;
                if (timer != null) timer.Stop();
            }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Enabled) Checked = !Checked;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter))
            {
                Checked = !Checked;
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(BackColor);

            float t = Theme.Ease(anim);
            int w = Width, h = Height;
            RectangleF track = new RectangleF(0f, 2f, w - 1f, h - 5f);
            Color trackColor;
            if (!Enabled) trackColor = Theme.Lerp(Color.FromArgb(225, 232, 237), Color.FromArgb(180, 200, 210), t);
            else trackColor = Theme.Lerp(Theme.Track, Theme.Accent, t);

            using (GraphicsPath path = Theme.RoundedRect(track, track.Height / 2f))
            using (var b = new SolidBrush(trackColor)) g.FillPath(b, path);

            float d = h - 9f;
            float kx = 3f + (w - d - 6f) * t;
            using (var b = new SolidBrush(Enabled ? Color.White : Color.FromArgb(245, 248, 250)))
                g.FillEllipse(b, kx, 4.5f, d, d);

            if (Focused && ShowFocusCues)
            {
                using (var pen = new Pen(Theme.Accent, 1f))
                using (GraphicsPath fp = Theme.RoundedRect(new RectangleF(1f, 1f, w - 3f, h - 3f), (h - 3f) / 2f))
                    g.DrawPath(pen, fp);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) { try { timer.Stop(); timer.Dispose(); } catch { } timer = null; }
            base.Dispose(disposing);
        }
    }
}
