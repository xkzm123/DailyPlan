using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DailyPlan
{
    /// <summary>
    /// 每显示器 DPI 感知的弹窗基类，照 WallpaperDeskClock 的 ScaledForm 做法：
    /// .NET Framework 的 Form.DpiChanged 在混合缩放多显示器下不可靠，所以关闭 WinForms 自动缩放，
    /// 自己拦截 WM_DPICHANGED，按 newDpi/oldDpi 缩放窗体、控件树和字体，并通知派生类更新自绘缓存字体。
    /// </summary>
    abstract class DpiForm : Form
    {
        const int WM_DPICHANGED = 0x02E0;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int L, T, R, B; }

        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);

        int layoutDpi = 96;
        float uiScale = 1f;
        bool initialDpiHandled;

        protected DpiForm()
        {
            AutoScaleMode = AutoScaleMode.None;
        }

        /// <summary>相对 96 DPI 的绝对倍率（100% = 1，125% = 1.25）。自绘 OwnerDraw 用这个值缩放像素常量。</summary>
        protected float UiScale { get { return uiScale; } }
        protected int LayoutDpi { get { return layoutDpi; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Modernize(this);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (initialDpiHandled) return;
            int dpi = DeviceDpi > 0 ? DeviceDpi : 96;
            layoutDpi = 96;
            uiScale = 1f;
            initialDpiHandled = true;
            if (dpi != 96) ApplyDpi(dpi, ClientSize);
            else layoutDpi = dpi;
        }

        /// <summary>保留重写：真正的工作在 WndProc 中按 clock 的方式统一处理，避免框架重复缩放。</summary>
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_DPICHANGED && IsHandleCreated)
            {
                int newDpi = (int)(m.WParam.ToInt64() & 0xFFFF);
                Size before = ClientSize;

                base.WndProc(ref m); // 让 WinForms 套用系统建议的窗口矩形

                if (m.LParam != IntPtr.Zero && ClientSize == before)
                {
                    var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                    if (r.R > r.L && r.B > r.T) Location = new Point(r.L, r.T);
                }
                initialDpiHandled = true;
                ApplyDpi(newDpi, before);
                return;
            }
            base.WndProc(ref m);
        }

        void ApplyDpi(int newDpi, Size baseClient)
        {
            if (newDpi <= 0) return;
            int old = layoutDpi > 0 ? layoutDpi : 96;
            float k = newDpi / (float)old;
            if (Math.Abs(k - 1f) < 0.02f)
            {
                layoutDpi = newDpi;
                return;
            }
            layoutDpi = newDpi;
            uiScale = newDpi / 96f;
            ApplyScale(k, baseClient);
        }

        protected static Font ScaledFont(Font f, float k)
        {
            if (f == null) return null;
            return new Font(f.FontFamily, Math.Max(4f, f.Size * k), f.Style, f.Unit);
        }

        /// <summary>
        /// WM_DPICHANGED 处理期间 WinForms 可能仍按旧 DPI 的非客户区高度计算外框，
        /// 导致实际客户区比目标少几像素。这里按真实 GetClientRect 差值修正外框，保证 125%→100% 往返不丢高度。
        /// </summary>
        public static void SetExactClientSize(Form form, Size desired)
        {
            if (form == null) return;
            form.ClientSize = desired;
            if (!form.IsHandleCreated) return;
            RECT c;
            if (!GetClientRect(form.Handle, out c)) return;
            int dw = desired.Width - c.R;
            int dh = desired.Height - c.B;
            if (dw == 0 && dh == 0) return;
            RECT r;
            if (!GetWindowRect(form.Handle, out r)) return;
            int outerW = (r.R - r.L) + dw;
            int outerH = (r.B - r.T) + dh;
            SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, outerW, outerH, 0x0002 | 0x0004 | 0x0010); // NOMOVE | NOZORDER | NOACTIVATE
        }

        static void RememberFont(List<Font> list, Font f)
        {
            if (f == null) return;
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], f)) return;
            list.Add(f);
        }

        void ApplyScale(float k, Size baseClient)
        {
            SuspendLayout();
            var oldFonts = new List<Font>();
            try
            {
                Font old = Font;
                if (old != null)
                {
                    Font = ScaledFont(old, k);
                    RememberFont(oldFonts, old);
                }
                SetExactClientSize(this, new Size(
                    Math.Max(1, (int)Math.Round(baseClient.Width * k)),
                    Math.Max(1, (int)Math.Round(baseClient.Height * k))));
                ScaleTree(this, k, oldFonts);
                // 派生类在这里重建它自己缓存的字体/行高（OwnerDraw 列表不会自动跟着控件树走）。
                OnDpiScaleApplied(uiScale);
            }
            finally
            {
                ResumeLayout(true);
                // 所有子控件都已拿到新字体后再释放旧字体；派生字段里可能还引用同一个旧对象，Dispose 可重复调用。
                for (int i = 0; i < oldFonts.Count; i++) { try { oldFonts[i].Dispose(); } catch { } }
            }
            PerformLayout();
            Invalidate(true);
        }

        static void ScaleTree(Control parent, float k, List<Font> oldFonts)
        {
            foreach (Control c in parent.Controls)
            {
                bool ownFont = !ReferenceEquals(c.Font, parent.Font);
                Font old = c.Font;
                c.Location = new Point((int)Math.Round(c.Location.X * k), (int)Math.Round(c.Location.Y * k));
                if (!c.AutoSize)
                    c.Size = new Size(
                        Math.Max(1, (int)Math.Round(c.Size.Width * k)),
                        Math.Max(1, (int)Math.Round(c.Size.Height * k)));
                if (ownFont && old != null)
                {
                    Font scaled = ScaledFont(old, k);
                    c.Font = scaled;
                    if (ReferenceEquals(c.Font, old)) { try { scaled.Dispose(); } catch { } }
                    else RememberFont(oldFonts, old);
                }
                ScaleTree(c, k, oldFonts);
            }
        }

        /// <summary>DPI 变化并完成通用控件树缩放后调用；派生类用绝对倍率重建自绘字体和行高。</summary>
        protected virtual void OnDpiScaleApplied(float scale) { }
    }
}
