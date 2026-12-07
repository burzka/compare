// HexView - wirtualny podgląd szesnastkowy dwóch plików obok siebie (rysuje tylko widoczne wiersze)
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace BinCompare
{
    /// <summary>Okno odczytu pliku z prostym buforem (plik może być dowolnie duży).</summary>
    class FileWindow : IDisposable
    {
        readonly FileStream fs;
        public readonly long Length;
        byte[] buf = new byte[0];
        long bufStart;
        int bufLen;

        public FileWindow(string path)
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Length = fs.Length;
        }

        public void Ensure(long start, long end)
        {
            if (start < 0) start = 0;
            if (end > Length) end = Length;
            if (start >= end) return;
            if (start >= bufStart && end <= bufStart + bufLen) return;

            long s = Math.Max(0, start - 32768);
            int len = (int)Math.Min(Math.Max(end - s + 32768, 131072), Length - s);
            if (buf.Length < len) buf = new byte[len];
            fs.Seek(s, SeekOrigin.Begin);
            int got = 0;
            while (got < len)
            {
                int n = fs.Read(buf, got, len - got);
                if (n <= 0) break;
                got += n;
            }
            bufStart = s;
            bufLen = got;
        }

        /// <summary>Bajt na pozycji albo -1, gdy poza plikiem.</summary>
        public int At(long o)
        {
            if (o < 0 || o >= Length) return -1;
            if (o < bufStart || o >= bufStart + bufLen)
            {
                try { Ensure(o, o + 1); } catch { return -1; }
                if (o < bufStart || o >= bufStart + bufLen) return -1;
            }
            return buf[o - bufStart];
        }

        public void Dispose() { fs.Dispose(); }
    }

    public class HexView : Control
    {
        // układ kolumn (w znakach)
        const int ColHexA = 10;                 // 8 znaków pozycji + 2 odstępu
        const int ColAscA = ColHexA + 50;       // 16*3 + 1 dodatkowa spacja w środku + 1
        const int ColHexB = ColAscA + 16 + 5;   // " │ " z marginesem
        const int ColAscB = ColHexB + 50;
        const int TotalCols = ColAscB + 16 + 1;
        const int HeaderLines = 2;
        const int Pad = 6;

        public const float MinFont = 6f, MaxFont = 36f;

        static readonly Color DiffBg = Color.FromArgb(255, 228, 228);
        static readonly Color SelDiffBg = Color.FromArgb(255, 200, 200);
        static readonly Color HoverBg = Color.FromArgb(210, 230, 255);
        static readonly Color HoverBorder = Color.FromArgb(0, 80, 220);
        static readonly Color HeaderBg = Color.FromArgb(234, 238, 246);
        static readonly Color OffsetFg = Color.FromArgb(130, 130, 130);
        static readonly Color HeaderFg = Color.FromArgb(0, 70, 150);
        const TextFormatFlags TF = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        readonly VScrollBar vbar = new VScrollBar();
        readonly HScrollBar hbar = new HScrollBar();

        FileWindow wa, wb;
        string titleA = "", titleB = "";
        long totalLines, topLine, lineScale = 1;
        int visibleFull = 1, hscroll;
        long selStart = -1, selLen;
        long hover = -1;

        float fontSize = 10f;
        Font font, fontBold;
        int charW, lineH;

        public event EventHandler HoverChanged;
        public event EventHandler FontSizeChanged;

        public HexView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.White;
            vbar.Dock = DockStyle.Right;
            hbar.Dock = DockStyle.Bottom;
            vbar.Scroll += (s, e) => { topLine = Math.Min((long)e.NewValue * lineScale, MaxTop()); Invalidate(); };
            hbar.Scroll += (s, e) => { hscroll = e.NewValue; Invalidate(); };
            Controls.Add(hbar);
            Controls.Add(vbar);
            ApplyFont();
        }

        // ------------------------------------------------------------ API

        public float FontSizePt
        {
            get { return fontSize; }
            set
            {
                float v = Math.Max(MinFont, Math.Min(MaxFont, value));
                if (v == fontSize) return;
                long keep = topLine;
                fontSize = v;
                ApplyFont();
                topLine = keep;
                UpdateScrollBars();
                Invalidate();
                if (FontSizeChanged != null) FontSizeChanged(this, EventArgs.Empty);
            }
        }

        public long HoverOffset { get { return hover; } }
        public bool IsLoaded { get { return wa != null; } }

        public int ByteA(long o) { return wa == null ? -1 : wa.At(o); }
        public int ByteB(long o) { return wb == null ? -1 : wb.At(o); }

        public void LoadFiles(string pathA, string pathB)
        {
            CloseFiles();
            wa = new FileWindow(pathA);
            try { wb = new FileWindow(pathB); }
            catch { CloseFiles(); throw; }
            titleA = "PLIK A: " + Path.GetFileName(pathA);
            titleB = "PLIK B: " + Path.GetFileName(pathB);
            totalLines = (Math.Max(wa.Length, wb.Length) + 15) / 16;
            topLine = 0;
            hscroll = 0;
            selStart = -1; selLen = 0;
            SetHover(-1);
            UpdateScrollBars();
            Invalidate();
        }

        public void CloseFiles()
        {
            if (wa != null) { wa.Dispose(); wa = null; }
            if (wb != null) { wb.Dispose(); wb = null; }
            totalLines = 0; topLine = 0; selStart = -1; selLen = 0;
            SetHover(-1);
            UpdateScrollBars();
            Invalidate();
        }

        public void SetSelection(long start, long len)
        {
            selStart = start; selLen = len;
            Invalidate();
        }

        /// <summary>Przewija tak, by pozycja była widoczna (ok. 1/3 wysokości od góry).</summary>
        public void ScrollToOffset(long offset)
        {
            long line = offset / 16;
            if (line >= topLine && line < topLine + visibleFull - 1) return;
            ScrollToLine(line - visibleFull / 3);
        }

        public void ScrollToLine(long line)
        {
            topLine = Math.Max(0, Math.Min(line, MaxTop()));
            SyncVBar();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (wa != null) wa.Dispose();
                if (wb != null) wb.Dispose();
                if (font != null) font.Dispose();
                if (fontBold != null) fontBold.Dispose();
            }
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ układ

        void ApplyFont()
        {
            if (font != null) font.Dispose();
            if (fontBold != null) fontBold.Dispose();
            font = new Font("Consolas", fontSize);
            fontBold = new Font("Consolas", fontSize, FontStyle.Bold);
            Size sz = TextRenderer.MeasureText(new string('0', 100), font, Size.Empty, TF);
            charW = Math.Max(1, (int)Math.Round(sz.Width / 100.0));
            lineH = font.Height + 2;
        }

        long MaxTop() { return Math.Max(0, totalLines - visibleFull); }

        int ViewWidth { get { return ClientSize.Width - vbar.Width; } }
        int ViewHeight { get { return ClientSize.Height - (hbar.Visible ? hbar.Height : 0); } }

        void UpdateScrollBars()
        {
            int contentW = TotalCols * charW + 2 * Pad;
            bool needH = contentW > ViewWidth;
            hbar.Visible = needH;
            if (needH)
            {
                hbar.Minimum = 0;
                hbar.Maximum = contentW;
                hbar.LargeChange = Math.Max(1, ViewWidth);
                hbar.SmallChange = charW * 4;
                hscroll = Math.Max(0, Math.Min(hscroll, contentW - ViewWidth));
                hbar.Value = hscroll;
            }
            else hscroll = 0;

            visibleFull = Math.Max(1, (ViewHeight - HeaderLines * lineH) / lineH);
            lineScale = Math.Max(1, (totalLines + 999999999L) / 1000000000L);
            vbar.Enabled = totalLines > visibleFull;
            vbar.Minimum = 0;
            vbar.Maximum = (int)(Math.Max(0, totalLines - 1) / lineScale);
            vbar.LargeChange = (int)Math.Max(1, visibleFull / lineScale);
            vbar.SmallChange = 1;
            topLine = Math.Min(topLine, MaxTop());
            SyncVBar();
        }

        void SyncVBar()
        {
            int maxVal = Math.Max(0, vbar.Maximum - vbar.LargeChange + 1);
            vbar.Value = (int)Math.Max(0, Math.Min(maxVal, topLine / lineScale));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollBars();
        }

        // ------------------------------------------------------------ rysowanie

        static int HexPos(int j) { return j * 3 + (j >= 8 ? 1 : 0); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            int x0 = Pad - hscroll;
            int headerH = HeaderLines * lineH;
            int width = ViewWidth;

            // --- nagłówek ---
            using (var b = new SolidBrush(HeaderBg)) g.FillRectangle(b, 0, 0, width, headerH);
            int colW = (16 * 3 + 1 + 1 + 16) * charW;
            TextRenderer.DrawText(g, titleA, fontBold, new Rectangle(x0 + ColHexA * charW, 1, colW, lineH), HeaderFg, TF | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, titleB, fontBold, new Rectangle(x0 + ColHexB * charW, 1, colW, lineH), HeaderFg, TF | TextFormatFlags.EndEllipsis);
            var cols = new char[49];
            for (int i = 0; i < cols.Length; i++) cols[i] = ' ';
            for (int j = 0; j < 16; j++) { string h = j.ToString("X2"); cols[HexPos(j)] = h[0]; cols[HexPos(j) + 1] = h[1]; }
            string colsStr = new string(cols);
            int y1 = lineH + 1;
            TextRenderer.DrawText(g, "Pozycja", font, new Point(x0, y1), OffsetFg, TF);
            TextRenderer.DrawText(g, colsStr, font, new Point(x0 + ColHexA * charW, y1), OffsetFg, TF);
            TextRenderer.DrawText(g, colsStr, font, new Point(x0 + ColHexB * charW, y1), OffsetFg, TF);
            TextRenderer.DrawText(g, "0123456789ABCDEF", font, new Point(x0 + ColAscA * charW, y1), OffsetFg, TF);
            TextRenderer.DrawText(g, "0123456789ABCDEF", font, new Point(x0 + ColAscB * charW, y1), OffsetFg, TF);

            int sepX = x0 + (int)((ColAscA + 16 + 2.5) * charW);
            using (var p = new Pen(Color.FromArgb(190, 190, 190)))
            {
                g.DrawLine(p, 0, headerH - 1, width, headerH - 1);
                g.DrawLine(p, sepX, 0, sepX, ViewHeight);
            }

            if (wa == null || totalLines == 0) return;

            int lines = (ViewHeight - headerH) / lineH + 1;
            long firstByte = topLine * 16, lastByte = (topLine + lines) * 16;
            try { wa.Ensure(firstByte, lastByte); wb.Ensure(firstByte, lastByte); } catch { }

            var hexChars = new char[49];
            var ascChars = new char[16];
            using (var diffBrush = new SolidBrush(DiffBg))
            using (var selBrush = new SolidBrush(SelDiffBg))
            using (var hoverBrush = new SolidBrush(HoverBg))
            using (var hoverPen = new Pen(HoverBorder, 2f))
            {
                for (int i = 0; i < lines; i++)
                {
                    long line = topLine + i;
                    if (line >= totalLines) break;
                    long off = line * 16;
                    int y = headerH + i * lineH;

                    TextRenderer.DrawText(g, off.ToString("X8"), font, new Point(x0, y + 1), OffsetFg, TF);

                    for (int side = 0; side < 2; side++)
                    {
                        FileWindow me = side == 0 ? wa : wb, other = side == 0 ? wb : wa;
                        int hexX = x0 + (side == 0 ? ColHexA : ColHexB) * charW;
                        int ascX = x0 + (side == 0 ? ColAscA : ColAscB) * charW;
                        for (int k = 0; k < hexChars.Length; k++) hexChars[k] = ' ';
                        for (int k = 0; k < ascChars.Length; k++) ascChars[k] = ' ';

                        for (int j = 0; j < 16; j++)
                        {
                            long o = off + j;
                            int bm = me.At(o), bo = other.At(o);
                            bool diff = bm != bo;
                            bool isHover = o == hover;
                            var hexRect = new Rectangle(hexX + HexPos(j) * charW - charW / 2, y, charW * 3, lineH);
                            var ascRect = new Rectangle(ascX + j * charW, y, charW, lineH);

                            if (diff)
                            {
                                Brush br = (o >= selStart && o < selStart + selLen) ? selBrush : diffBrush;
                                g.FillRectangle(br, hexRect);
                                g.FillRectangle(br, ascRect);
                            }
                            if (isHover)
                            {
                                if (!diff) { g.FillRectangle(hoverBrush, hexRect); g.FillRectangle(hoverBrush, ascRect); }
                                g.DrawRectangle(hoverPen, hexRect.X + 1, hexRect.Y + 1, hexRect.Width - 2, hexRect.Height - 2);
                                g.DrawRectangle(hoverPen, ascRect.X, ascRect.Y + 1, ascRect.Width, ascRect.Height - 2);
                            }
                            if (bm >= 0)
                            {
                                string h = bm.ToString("X2");
                                hexChars[HexPos(j)] = h[0];
                                hexChars[HexPos(j) + 1] = h[1];
                                ascChars[j] = bm >= 32 && bm < 127 ? (char)bm : '.';
                            }
                        }
                        TextRenderer.DrawText(g, new string(hexChars), font, new Point(hexX, y + 1), ForeColor, TF);
                        TextRenderer.DrawText(g, new string(ascChars), font, new Point(ascX, y + 1), ForeColor, TF);
                    }
                }
            }
        }

        // ------------------------------------------------------------ mysz i klawiatura

        long HitTest(int x, int y)
        {
            if (wa == null || y < HeaderLines * lineH || y >= ViewHeight || x >= ViewWidth) return -1;
            long line = topLine + (y - HeaderLines * lineH) / lineH;
            if (line >= totalLines) return -1;
            int c = (int)Math.Floor((x + hscroll - Pad) / (double)charW);
            int j = -1;
            foreach (int baseCol in new[] { ColHexA, ColHexB })
            {
                int rel = c - baseCol;
                if (rel >= 0 && rel < 49) j = rel < 24 ? rel / 3 : (rel - 1) / 3;
            }
            foreach (int baseCol in new[] { ColAscA, ColAscB })
            {
                int rel = c - baseCol;
                if (rel >= 0 && rel < 16) j = rel;
            }
            if (j < 0) return -1;
            long o = line * 16 + j;
            return o < Math.Max(wa.Length, wb.Length) ? o : -1;
        }

        void SetHover(long o)
        {
            if (o == hover) return;
            hover = o;
            Invalidate();
            if (HoverChanged != null) HoverChanged(this, EventArgs.Empty);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(HitTest(e.X, e.Y));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Control) != 0)
            {
                FontSizePt = fontSize + (e.Delta > 0 ? 1 : -1);
                return;
            }
            ScrollToLine(topLine - (e.Delta / 120) * 3);
            SetHover(HitTest(e.X, e.Y));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.PageUp: case Keys.PageDown: case Keys.Home: case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Up: ScrollToLine(topLine - 1); break;
                case Keys.Down: ScrollToLine(topLine + 1); break;
                case Keys.PageUp: ScrollToLine(topLine - visibleFull); break;
                case Keys.PageDown: ScrollToLine(topLine + visibleFull); break;
                case Keys.Home: ScrollToLine(0); break;
                case Keys.End: ScrollToLine(long.MaxValue); break;
                default: return;
            }
            e.Handled = true;
        }
    }
}
