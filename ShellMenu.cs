// ShellMenu - pozycja "Porównaj (BinCompare)" w menu prawego przycisku myszy Eksploratora
//
// Działanie:
//  - zaznacz dwa pliki, prawy przycisk -> "Porównaj (BinCompare)"  => od razu porównanie
//  - albo: prawy na pierwszym pliku -> "Porównaj" (zostaje zapamiętany jako A),
//          potem prawy na drugim pliku -> "Porównaj"                => porównanie A z B
//
// Eksplorator uruchamia osobny proces dla każdego zaznaczonego pliku, więc procesy
// umawiają się przez plik "pending.txt" chroniony nazwanym muteksem.
using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BinCompare
{
    static class ShellMenu
    {
        const string KeyPath = @"Software\Classes\*\shell\BinCompare";
        const string MenuText = "Porównaj (BinCompare)";
        static readonly TimeSpan PendingTimeout = TimeSpan.FromMinutes(30);

        static string ExePath { get { return Application.ExecutablePath; } }

        static string PendingPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "BinCompare", "pending.txt");
            }
        }

        // ------------------------------------------------------------ rejestracja

        /// <summary>Czy pozycja menu istnieje i wskazuje na ten plik .exe.</summary>
        public static bool IsRegistered
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(KeyPath + @"\command"))
                {
                    if (k == null) return false;
                    var v = k.GetValue("") as string;
                    return v != null && v.IndexOf(ExePath, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
        }

        public static void Register()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath))
            {
                k.SetValue("", MenuText);
                k.SetValue("Icon", "\"" + ExePath + "\",0");
            }
            using (var k = Registry.CurrentUser.CreateSubKey(KeyPath + @"\command"))
            {
                k.SetValue("", "\"" + ExePath + "\" --pick \"%1\"");
            }
        }

        public static void Unregister()
        {
            Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false);
        }

        // ------------------------------------------------------------ wybór pliku z menu

        /// <summary>
        /// Obsługuje kliknięcie "Porównaj" na pliku. Zwraca parę {A, B} do porównania
        /// albo null, gdy plik został tylko zapamiętany jako A.
        /// </summary>
        public static string[] Pick(string file)
        {
            file = Path.GetFullPath(file);
            string other = null;

            using (var m = new Mutex(false, @"Local\BinCompare.Pick"))
            {
                bool owned = false;
                try { owned = m.WaitOne(5000); }
                catch (AbandonedMutexException) { owned = true; }
                try
                {
                    string pending = ReadPending();
                    if (pending != null && !string.Equals(pending, file, StringComparison.OrdinalIgnoreCase))
                    {
                        other = pending;
                        try { File.Delete(PendingPath); } catch { }
                    }
                    else WritePending(file);
                }
                finally { if (owned) m.ReleaseMutex(); }
            }

            if (other != null) return new[] { other, file };

            // Gdy zaznaczono dwa pliki, drugi proces za chwilę "zabierze" ten plik.
            // Pokaż podpowiedź tylko wtedy, gdy nikt go nie zabrał.
            Thread.Sleep(800);
            if (string.Equals(ReadPending(), file, StringComparison.OrdinalIgnoreCase))
                Application.Run(new PickToast(file));
            return null;
        }

        static string ReadPending()
        {
            try
            {
                if (!File.Exists(PendingPath)) return null;
                var lines = File.ReadAllLines(PendingPath);
                if (lines.Length < 2) return null;
                var when = new DateTime(long.Parse(lines[0]), DateTimeKind.Utc);
                if (DateTime.UtcNow - when > PendingTimeout) return null;
                return File.Exists(lines[1]) ? lines[1] : null;
            }
            catch { return null; }
        }

        static void WritePending(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingPath));
            File.WriteAllLines(PendingPath, new[] { DateTime.UtcNow.Ticks.ToString(), file });
        }
    }

    /// <summary>Małe okienko w rogu ekranu: "zapamiętano plik A".</summary>
    class PickToast : Form
    {
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 6000 };

        public PickToast(string file)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            Font = new Font("Segoe UI", 9.5f);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(14, 12, 18, 12);

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1 };
            var pic = new PictureBox { Size = new Size(32, 32), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 2, 12, 0) };
            try { pic.Image = Icon.ExtractAssociatedIcon(Application.ExecutablePath).ToBitmap(); } catch { }

            var text = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            var title = new Label { AutoSize = true, Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), Text = "Zapamiętano plik A" };
            var name = new Label { AutoSize = true, MaximumSize = new Size(420, 0), Text = Path.GetFileName(file), ForeColor = Color.FromArgb(0, 70, 150) };
            var hint = new Label
            {
                AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Color.FromArgb(90, 90, 90), Margin = new Padding(3, 6, 3, 0),
                Text = "Teraz kliknij prawym przyciskiem drugi plik\ni wybierz „Porównaj (BinCompare)”."
            };
            text.Controls.AddRange(new Control[] { title, name, hint });
            layout.Controls.Add(pic, 0, 0);
            layout.Controls.Add(text, 1, 0);
            Controls.Add(layout);

            foreach (Control c in new Control[] { this, layout, pic, text, title, name, hint }) c.Click += delegate { Close(); };
            timer.Tick += delegate { Close(); };
            Load += delegate
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
                timer.Start();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Color.FromArgb(59, 111, 224), 2))
                e.Graphics.DrawRectangle(p, 1, 1, Width - 2, Height - 2);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
