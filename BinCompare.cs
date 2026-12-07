// BinCompare - proste porównywanie dwóch plików binarnych (Windows Forms, .NET Framework 4.x)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BinCompare
{
    public enum DiffKind { Different, OnlyInA, OnlyInB }

    public class DiffRange
    {
        public long Start;
        public long Length;
        public DiffKind Kind;

        public string KindText
        {
            get
            {
                switch (Kind)
                {
                    case DiffKind.OnlyInA: return "Tylko w pliku A";
                    case DiffKind.OnlyInB: return "Tylko w pliku B";
                    default: return "Różne bajty";
                }
            }
        }
    }

    public class CompareResult
    {
        public long SizeA, SizeB;
        public long DiffBytes;          // różne bajty we wspólnej części
        public long RangeCount;         // liczba obszarów różnic (łącznie z nadmiarem rozmiaru)
        public bool Truncated;          // lista obszarów została obcięta
        public List<DiffRange> Ranges = new List<DiffRange>();

        public bool Identical { get { return SizeA == SizeB && DiffBytes == 0; } }
        public long CommonSize { get { return Math.Min(SizeA, SizeB); } }
    }

    public static class Comparer
    {
        public const int MaxRanges = 100000;
        const int BufSize = 1 << 20;

        public static CompareResult Run(string pathA, string pathB, IProgress<int> progress, CancellationToken ct)
        {
            var r = new CompareResult();
            using (var fa = new FileStream(pathA, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufSize, FileOptions.SequentialScan))
            using (var fb = new FileStream(pathB, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, BufSize, FileOptions.SequentialScan))
            {
                r.SizeA = fa.Length;
                r.SizeB = fb.Length;
                long common = Math.Min(r.SizeA, r.SizeB);
                byte[] ba = new byte[BufSize], bb = new byte[BufSize];
                long pos = 0, lastDiff = -2;
                DiffRange cur = null;
                int lastPct = -1;

                while (pos < common)
                {
                    ct.ThrowIfCancellationRequested();
                    int want = (int)Math.Min(BufSize, common - pos);
                    ReadFull(fa, ba, want);
                    ReadFull(fb, bb, want);

                    for (int i = 0; i < want; i++)
                    {
                        if (ba[i] == bb[i]) continue;
                        long p = pos + i;
                        r.DiffBytes++;
                        if (lastDiff == p - 1)
                        {
                            if (cur != null) cur.Length++;
                        }
                        else
                        {
                            r.RangeCount++;
                            if (r.Ranges.Count < MaxRanges)
                            {
                                cur = new DiffRange { Start = p, Length = 1, Kind = DiffKind.Different };
                                r.Ranges.Add(cur);
                            }
                            else
                            {
                                cur = null;
                                r.Truncated = true;
                            }
                        }
                        lastDiff = p;
                    }
                    pos += want;

                    int pct = (int)(pos * 100 / common);
                    if (pct != lastPct && progress != null) { progress.Report(pct); lastPct = pct; }
                }

                if (r.SizeA != r.SizeB)
                {
                    r.RangeCount++;
                    var extra = new DiffRange
                    {
                        Start = common,
                        Length = Math.Abs(r.SizeA - r.SizeB),
                        Kind = r.SizeA > r.SizeB ? DiffKind.OnlyInA : DiffKind.OnlyInB
                    };
                    if (r.Ranges.Count < MaxRanges) r.Ranges.Add(extra); else r.Truncated = true;
                }
                if (progress != null) progress.Report(100);
            }
            return r;
        }

        static void ReadFull(Stream s, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int n = s.Read(buf, off, count - off);
                if (n <= 0) throw new IOException("Nieoczekiwany koniec pliku (plik zmienił się podczas porównywania?).");
                off += n;
            }
        }

        public static byte[] ReadAt(string path, long offset, int count)
        {
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (offset >= f.Length) return new byte[0];
                count = (int)Math.Min(count, f.Length - offset);
                var buf = new byte[count];
                f.Seek(offset, SeekOrigin.Begin);
                int off = 0;
                while (off < count)
                {
                    int n = f.Read(buf, off, count - off);
                    if (n <= 0) break;
                    off += n;
                }
                if (off < count) Array.Resize(ref buf, off);
                return buf;
            }
        }
    }

    public class MainForm : Form
    {
        TextBox txtA, txtB;
        Button btnBrowseA, btnBrowseB, btnCompare, btnSwap, btnPrev, btnNext, btnExport;
        ProgressBar progress;
        FlowLayoutPanel statusPanel;
        Label lblStatus, lblDetails, lblHexTitle, lblFontSize, lblHover;
        ListView list;
        HexView hex;
        SplitContainer split;

        CompareResult result;
        string resA, resB;
        CancellationTokenSource cts;
        float scale = 1f;

        static readonly Color NeutralBg = Color.FromArgb(240, 240, 240);
        static readonly Color OkBg = Color.FromArgb(214, 242, 214);
        static readonly Color OkFg = Color.FromArgb(20, 110, 20);
        static readonly Color BadBg = Color.FromArgb(253, 222, 222);
        static readonly Color BadFg = Color.FromArgb(180, 20, 20);

        int S(int v) { return (int)Math.Round(v * scale); }

        public MainForm()
        {
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;

            Text = "Porównywarka plików binarnych";
            Font = new Font("Segoe UI", 9f);
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(S(1500), S(850));
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(S(800), S(500));
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(S(10)) };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            // --- wybór plików ---
            var files = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, AutoSize = true };
            files.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            files.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            files.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            txtA = MakeFileRow(files, 0, "Plik A:", out btnBrowseA);
            txtB = MakeFileRow(files, 1, "Plik B:", out btnBrowseB);
            btnBrowseA.Click += delegate { Browse(txtA); };
            btnBrowseB.Click += delegate { Browse(txtB); };
            HookDrop(txtA, f => { if (f.Length >= 2) SetFiles(f[0], f[1]); else txtA.Text = f[0]; });
            HookDrop(txtB, f => { if (f.Length >= 2) SetFiles(f[0], f[1]); else txtB.Text = f[0]; });
            HookDrop(this, f =>
            {
                if (f.Length >= 2) SetFiles(f[0], f[1]);
                else if (txtA.Text.Trim().Length == 0) txtA.Text = f[0];
                else txtB.Text = f[0];
            });

            // --- przyciski akcji ---
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Margin = new Padding(0, S(6), 0, S(6)) };
            btnCompare = new Button
            {
                Text = "Porównaj",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                AutoSize = true,
                Padding = new Padding(S(18), S(4), S(18), S(4)),
            };
            btnCompare.Click += OnCompareClick;
            btnSwap = new Button { Text = "⇅ Zamień A i B", AutoSize = true, Padding = new Padding(S(6), S(4), S(6), S(4)), Margin = new Padding(S(8), S(6), S(3), S(3)) };
            btnSwap.Click += delegate { string t = txtA.Text; txtA.Text = txtB.Text; txtB.Text = t; };
            progress = new ProgressBar { Width = S(260), Height = S(22), Margin = new Padding(S(12), S(10), S(3), S(3)), Visible = false };
            var hint = new Label
            {
                AutoSize = true,
                ForeColor = Color.Gray,
                Margin = new Padding(S(12), S(11), S(3), S(3)),
                Text = "Wskazówka: przeciągnij pliki na okno.  Enter = porównaj,  F3 / Shift+F3 = następna / poprzednia różnica."
            };
            var chkShell = new CheckBox
            {
                Text = "Dodaj „Porównaj” do menu prawego przycisku myszy",
                AutoSize = true,
                Margin = new Padding(S(16), S(11), S(3), S(3))
            };
            try { chkShell.Checked = ShellMenu.IsRegistered; } catch { }
            chkShell.CheckedChanged += delegate
            {
                try
                {
                    if (chkShell.Checked) ShellMenu.Register(); else ShellMenu.Unregister();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zmienić menu kontekstowego:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            actions.Controls.AddRange(new Control[] { btnCompare, btnSwap, progress, chkShell, hint });
            AcceptButton = btnCompare;

            // --- wynik ---
            statusPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                BackColor = NeutralBg, Padding = new Padding(S(10), S(8), S(10), S(8)), Margin = new Padding(0, 0, 0, S(8))
            };
            lblStatus = new Label { AutoSize = true, Font = new Font("Segoe UI", 14f, FontStyle.Bold) };
            lblDetails = new Label { AutoSize = true, Margin = new Padding(S(3), S(4), S(3), 0) };
            statusPanel.Controls.Add(lblStatus);
            statusPanel.Controls.Add(lblDetails);

            // --- lista różnic + podgląd hex ---
            split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };

            list = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true,
                VirtualMode = true, HideSelection = false, MultiSelect = false
            };
            list.Columns.Add("Nr", S(55), HorizontalAlignment.Right);
            list.Columns.Add("Pozycja (hex)", S(105));
            list.Columns.Add("Pozycja (dec)", S(110), HorizontalAlignment.Right);
            list.Columns.Add("Długość", S(75), HorizontalAlignment.Right);
            list.Columns.Add("Typ", S(110));
            list.RetrieveVirtualItem += OnRetrieveItem;
            list.SelectedIndexChanged += delegate { if (list.SelectedIndices.Count > 0) ShowRange(list.SelectedIndices[0]); };

            var listButtons = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
            btnPrev = new Button { Text = "◀ Poprzednia", AutoSize = true };
            btnNext = new Button { Text = "Następna ▶", AutoSize = true };
            btnExport = new Button { Text = "Zapisz raport…", AutoSize = true };
            btnPrev.Click += delegate { GoRelative(-1); };
            btnNext.Click += delegate { GoRelative(+1); };
            btnExport.Click += delegate { ExportReport(); };
            listButtons.Controls.AddRange(new Control[] { btnPrev, btnNext, btnExport });

            split.Panel1.Controls.Add(list);          // Fill najpierw
            split.Panel1.Controls.Add(listButtons);   // potem Top

            hex = new HexView { Dock = DockStyle.Fill };
            hex.HoverChanged += delegate { UpdateHoverInfo(); };
            hex.FontSizeChanged += delegate { lblFontSize.Text = hex.FontSizePt.ToString("0") + " pt"; };

            var hexBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
            var lblFont = new Label { Text = "Czcionka:", AutoSize = true, Margin = new Padding(S(4), S(8), 0, 0) };
            var btnSmaller = new Button { Text = "A −", AutoSize = true, Font = new Font("Segoe UI", 8f, FontStyle.Bold) };
            lblFontSize = new Label { Text = "10 pt", AutoSize = false, Width = S(42), Height = S(28), TextAlign = ContentAlignment.MiddleCenter };
            var btnBigger = new Button { Text = "A +", AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            btnSmaller.Click += delegate { hex.FontSizePt -= 1; };
            btnBigger.Click += delegate { hex.FontSizePt += 1; };
            lblHexTitle = new Label { AutoSize = true, Margin = new Padding(S(14), S(8), 0, 0) };
            hexBar.Controls.AddRange(new Control[] { lblFont, btnSmaller, lblFontSize, btnBigger, lblHexTitle });

            lblHover = new Label
            {
                Dock = DockStyle.Bottom, AutoSize = false, Height = S(26), TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(S(4), 0, 0, 0), Font = new Font("Consolas", 10f), BackColor = Color.FromArgb(245, 245, 245)
            };

            split.Panel2.Controls.Add(hex);       // Fill najpierw
            split.Panel2.Controls.Add(hexBar);
            split.Panel2.Controls.Add(lblHover);

            main.Controls.Add(files, 0, 0);
            main.Controls.Add(actions, 0, 1);
            main.Controls.Add(statusPanel, 0, 2);
            main.Controls.Add(split, 0, 3);
            Controls.Add(main);

            Load += delegate
            {
                WindowState = FormWindowState.Maximized;
                try { split.SplitterDistance = S(420); } catch { }
            };
            KeyDown += OnKeyDown;
            Shown += delegate { if (AutoCompare) OnCompareClick(this, EventArgs.Empty); };

            ResetResult();
            SetStatus("Wybierz dwa pliki i kliknij „Porównaj”", "Pliki możesz wskazać przyciskiem „Przeglądaj…” albo przeciągnąć je myszką na okno.", NeutralBg, Color.FromArgb(60, 60, 60));
        }

        // ------------------------------------------------------------------ UI pomocnicze

        TextBox MakeFileRow(TableLayoutPanel t, int row, string caption, out Button browse)
        {
            var lbl = new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left, Font = new Font("Segoe UI", 10f, FontStyle.Bold) };
            var txt = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10f), Margin = new Padding(S(3), S(5), S(3), S(3)) };
            browse = new Button { Text = "Przeglądaj…", AutoSize = true, Padding = new Padding(S(6), 0, S(6), 0) };
            t.Controls.Add(lbl, 0, row);
            t.Controls.Add(txt, 1, row);
            t.Controls.Add(browse, 2, row);
            return txt;
        }

        void HookDrop(Control c, Action<string[]> onDrop)
        {
            c.AllowDrop = true;
            c.DragEnter += (s, e) =>
            {
                e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            c.DragDrop += (s, e) =>
            {
                var f = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (f != null && f.Length > 0 && cts == null) onDrop(f);
            };
        }

        public bool AutoCompare;

        public void SetFiles(string a, string b)
        {
            if (a != null) txtA.Text = a;
            if (b != null) txtB.Text = b;
        }

        void Browse(TextBox target)
        {
            using (var dlg = new OpenFileDialog { Title = "Wybierz plik", Filter = "Wszystkie pliki (*.*)|*.*", CheckFileExists = true })
            {
                string cur = target.Text.Trim().Trim('"');
                try { if (cur.Length > 0 && File.Exists(cur)) { dlg.InitialDirectory = Path.GetDirectoryName(cur); dlg.FileName = Path.GetFileName(cur); } } catch { }
                if (dlg.ShowDialog(this) == DialogResult.OK) target.Text = dlg.FileName;
            }
        }

        void SetStatus(string title, string details, Color bg, Color fg)
        {
            statusPanel.BackColor = bg;
            lblStatus.ForeColor = fg;
            lblStatus.Text = title;
            lblDetails.Text = details;
        }

        void ResetResult()
        {
            result = null;
            list.VirtualListSize = 0;
            hex.CloseFiles();
            lblHexTitle.Text = "";
            UpdateHoverInfo();
            UpdateButtons();
        }

        void UpdateButtons()
        {
            bool busy = cts != null;
            bool hasRanges = result != null && result.Ranges.Count > 0;
            btnPrev.Enabled = btnNext.Enabled = hasRanges && !busy;
            btnExport.Enabled = result != null && !busy;
            btnSwap.Enabled = btnBrowseA.Enabled = btnBrowseB.Enabled = !busy;
            txtA.ReadOnly = txtB.ReadOnly = busy;
        }

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F3)
            {
                GoRelative(e.Shift ? -1 : +1);
                e.Handled = true;
            }
        }

        // ------------------------------------------------------------------ porównanie

        async void OnCompareClick(object sender, EventArgs e)
        {
            if (cts != null) { cts.Cancel(); return; }

            string a = txtA.Text.Trim().Trim('"');
            string b = txtB.Text.Trim().Trim('"');
            if (a.Length == 0 || b.Length == 0)
            {
                MessageBox.Show(this, "Wybierz oba pliki do porównania.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!File.Exists(a)) { MessageBox.Show(this, "Nie znaleziono pliku A:\n" + a, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            if (!File.Exists(b)) { MessageBox.Show(this, "Nie znaleziono pliku B:\n" + b, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            ResetResult();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            btnCompare.Text = "Anuluj";
            progress.Value = 0;
            progress.Visible = true;
            UpdateButtons();
            SetStatus("Porównywanie…", Path.GetFileName(a) + "  ↔  " + Path.GetFileName(b), NeutralBg, Color.FromArgb(60, 60, 60));
            var prog = new Progress<int>(p => { if (p >= 0 && p <= 100) progress.Value = p; });

            try
            {
                var r = await Task.Run(() => Comparer.Run(a, b, prog, token));
                resA = a; resB = b;
                ShowResult(r);
            }
            catch (OperationCanceledException)
            {
                SetStatus("Porównanie przerwane", "Kliknij „Porównaj”, aby spróbować ponownie.", NeutralBg, Color.FromArgb(60, 60, 60));
            }
            catch (Exception ex)
            {
                SetStatus("Błąd", ex.Message, BadBg, BadFg);
                MessageBox.Show(this, "Nie udało się porównać plików:\n\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                cts.Dispose();
                cts = null;
                btnCompare.Text = "Porównaj";
                progress.Visible = false;
                UpdateButtons();
            }
        }

        void ShowResult(CompareResult r)
        {
            result = r;
            try
            {
                hex.LoadFiles(resA, resB);
                lblHexTitle.Text = r.Identical ? "Pliki są identyczne – brak różnic do zaznaczenia."
                                               : "Różnice zaznaczone czerwonym tłem. Ctrl + kółko myszy = rozmiar czcionki.";
            }
            catch (Exception ex)
            {
                lblHexTitle.Text = "Nie można otworzyć plików do podglądu: " + ex.Message;
            }
            var sb = new StringBuilder();
            sb.Append("Plik A: ").Append(FmtSize(r.SizeA)).Append("      Plik B: ").Append(FmtSize(r.SizeB));

            if (r.Identical)
            {
                sb.AppendLine().Append("Zawartość obu plików jest dokładnie taka sama (bajt w bajt).");
                SetStatus("✔  Pliki są identyczne", sb.ToString(), OkBg, OkFg);
            }
            else
            {
                if (r.DiffBytes > 0)
                {
                    double pct = r.CommonSize > 0 ? r.DiffBytes * 100.0 / r.CommonSize : 0;
                    sb.AppendLine().Append("Różnych bajtów: ").Append(r.DiffBytes.ToString("N0"))
                      .Append(" (").Append(pct.ToString(pct < 0.01 ? "0.####" : "0.##")).Append("% wspólnej części)");
                }
                sb.Append("      Obszarów różnic: ").Append(r.RangeCount.ToString("N0"));
                if (r.Ranges.Count > 0)
                {
                    long first = r.Ranges[0].Start;
                    sb.Append("      Pierwsza różnica: 0x").Append(first.ToString("X")).Append(" (").Append(first.ToString("N0")).Append(")");
                }
                if (r.SizeA != r.SizeB)
                {
                    long d = Math.Abs(r.SizeA - r.SizeB);
                    sb.AppendLine().Append("Rozmiary są różne – plik ").Append(r.SizeA > r.SizeB ? "A" : "B")
                      .Append(" jest dłuższy o ").Append(FmtSize(d)).Append(".");
                }
                if (r.Truncated)
                    sb.AppendLine().Append("Uwaga: lista pokazuje tylko pierwsze ").Append(Comparer.MaxRanges.ToString("N0")).Append(" obszarów różnic.");

                SetStatus("✘  Pliki się różnią", sb.ToString(), BadBg, BadFg);
                list.VirtualListSize = r.Ranges.Count;
                if (r.Ranges.Count > 0) SelectRange(0);
            }
            UpdateButtons();
        }

        static string FmtSize(long b)
        {
            string s = b.ToString("N0") + " B";
            if (b >= 1024)
            {
                double v = b;
                string[] u = { "KB", "MB", "GB", "TB" };
                int i = -1;
                while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
                s += " (" + v.ToString("0.##") + " " + u[i] + ")";
            }
            return s;
        }

        // ------------------------------------------------------------------ lista

        void OnRetrieveItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            var r = result.Ranges[e.ItemIndex];
            var it = new ListViewItem((e.ItemIndex + 1).ToString("N0"));
            it.SubItems.Add("0x" + r.Start.ToString("X8"));
            it.SubItems.Add(r.Start.ToString("N0"));
            it.SubItems.Add(r.Length.ToString("N0"));
            it.SubItems.Add(r.KindText);
            if (r.Kind != DiffKind.Different) it.ForeColor = Color.FromArgb(0, 84, 166);
            e.Item = it;
        }

        void SelectRange(int i)
        {
            list.SelectedIndices.Clear();
            list.SelectedIndices.Add(i);
            list.FocusedItem = list.Items[i];
            list.EnsureVisible(i);
        }

        void GoRelative(int delta)
        {
            if (result == null || result.Ranges.Count == 0 || cts != null) return;
            int cur = list.SelectedIndices.Count > 0 ? list.SelectedIndices[0] : -1;
            int n = cur < 0 ? 0 : Math.Max(0, Math.Min(result.Ranges.Count - 1, cur + delta));
            SelectRange(n);
        }

        // ------------------------------------------------------------------ podgląd hex

        void ShowRange(int index)
        {
            if (result == null || index < 0 || index >= result.Ranges.Count || !hex.IsLoaded) return;
            var r = result.Ranges[index];
            hex.SetSelection(r.Start, r.Length);
            hex.ScrollToOffset(r.Start);
            lblHexTitle.Text = "Obszar #" + (index + 1).ToString("N0") + " z " + result.Ranges.Count.ToString("N0") +
                               ":  pozycja 0x" + r.Start.ToString("X") + ",  długość " + r.Length.ToString("N0") + " B   (" + r.KindText + ")";
        }

        static string ByteInfo(int b)
        {
            if (b < 0) return "brak bajtu  ";
            string ch = b >= 32 && b < 127 ? "'" + (char)b + "'" : "   ";
            return "0x" + b.ToString("X2") + " " + b.ToString().PadLeft(3) + " " + ch;
        }

        void UpdateHoverInfo()
        {
            long o = hex.HoverOffset;
            if (o < 0)
            {
                lblHover.ForeColor = Color.Gray;
                lblHover.Text = hex.IsLoaded ? " Najedź myszką na bajt, aby zobaczyć szczegóły." : "";
                return;
            }
            int a = hex.ByteA(o), b = hex.ByteB(o);
            bool diff = a != b;
            lblHover.ForeColor = diff ? BadFg : Color.Black;
            lblHover.Text = " Pozycja 0x" + o.ToString("X8") + " (" + o.ToString("N0") + ")    A: " + ByteInfo(a) +
                            "    B: " + ByteInfo(b) + "    " + (diff ? "RÓŻNE" : "takie same");
        }

        // ------------------------------------------------------------------ raport

        void ExportReport()
        {
            if (result == null) return;
            using (var dlg = new SaveFileDialog { Title = "Zapisz raport", Filter = "Plik tekstowy (*.txt)|*.txt", FileName = "raport_porownania.txt" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var r = result;
                    var sb = new StringBuilder();
                    sb.AppendLine("Raport porównania plików binarnych");
                    sb.AppendLine("Data:    " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    sb.AppendLine("Plik A:  " + resA + "  [" + FmtSize(r.SizeA) + "]");
                    sb.AppendLine("Plik B:  " + resB + "  [" + FmtSize(r.SizeB) + "]");
                    sb.AppendLine("Wynik:   " + (r.Identical ? "PLIKI IDENTYCZNE" : "PLIKI RÓŻNE"));
                    if (!r.Identical)
                    {
                        sb.AppendLine("Różnych bajtów (wspólna część): " + r.DiffBytes.ToString("N0"));
                        sb.AppendLine("Obszarów różnic: " + r.RangeCount.ToString("N0") + (r.Truncated ? "  (w raporcie pierwsze " + r.Ranges.Count.ToString("N0") + ")" : ""));
                        sb.AppendLine();
                        sb.AppendLine(string.Format("{0,8}  {1,-18}  {2,18}  {3,14}  {4}", "Nr", "Pozycja (hex)", "Pozycja (dec)", "Długość", "Typ"));
                        sb.AppendLine(new string('-', 80));
                        for (int i = 0; i < r.Ranges.Count; i++)
                        {
                            var d = r.Ranges[i];
                            sb.AppendLine(string.Format("{0,8}  {1,-18}  {2,18}  {3,14}  {4}", i + 1, "0x" + d.Start.ToString("X8"), d.Start, d.Length, d.KindText));
                        }
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                    MessageBox.Show(this, "Raport zapisano:\n" + dlg.FileName, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Nie udało się zapisać raportu:\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // obsługa menu kontekstowego Eksploratora
            if (args.Length >= 1 && args[0] == "--register") { ShellMenu.Register(); return; }
            if (args.Length >= 1 && args[0] == "--unregister") { ShellMenu.Unregister(); return; }
            if (args.Length >= 2 && args[0] == "--pick")
            {
                var pair = ShellMenu.Pick(args[1]);
                if (pair == null) return;
                args = pair;
            }

            var f = new MainForm();
            f.SetFiles(args.Length > 0 ? args[0] : null, args.Length > 1 ? args[1] : null);
            f.AutoCompare = args.Length > 1;
            Application.Run(f);
        }
    }
}
