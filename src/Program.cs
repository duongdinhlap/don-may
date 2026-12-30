using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DonMay
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => { Util.Log(e.Exception.ToString()); MessageBox.Show("Có lỗi: " + e.Exception.Message, "Dọn Máy", MessageBoxButtons.OK, MessageBoxIcon.Error); };
            using (new Mutex(true, "DonMay-1", out bool first))
            {
                if (!first) { MessageBox.Show("Dọn Máy đang mở rồi.", "Dọn Máy"); return; }
                Application.Run(new MainForm());
            }
        }
    }

    class MainForm : Form
    {
        readonly float dpi;
        readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill };
        readonly Label status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Marquee, Visible = false };
        readonly Button skipBtn;
        readonly Label info = new Label { AutoSize = true };
        readonly ListView junk, apps, start, tweaks;
        readonly TextBox search = new TextBox();
        readonly CheckBox quiet = new CheckBox { Text = "Gỡ tự động, ít hỏi nhất có thể", Checked = true, AutoSize = true };
        readonly CheckBox restore = new CheckBox { Text = "Tạo điểm khôi phục Windows trước khi gỡ", Checked = true, AutoSize = true };
        readonly Label appCount = new Label { AutoSize = true };
        List<AppItem> allApps = new List<AppItem>();
        readonly HashSet<AppItem> chosen = new HashSet<AppItem>();
        volatile bool skip; bool busy, filling;

        int Px(int v) => (int)(v * dpi);

        public MainForm()
        {
            using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
            Text = "Dọn Máy"; Font = new Font("Segoe UI", 10f); BackColor = Color.White;
            ClientSize = new Size(Px(980), Px(640)); MinimumSize = new Size(Px(760), Px(500));
            StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.None;
            skipBtn = Btn("Bỏ qua mục này", () => skip = true); skipBtn.Visible = false;

            junk = List("Loại rác", 330, "Dung lượng", 120, "Ghi chú", 440);
            apps = List("Chương trình", 380, "Dung lượng", 100, "Ngày cài", 110, "Gợi ý", 110, "Nhà phát hành", 220);
            start = List("Chương trình", 260, "Đang", 80, "Vị trí", 560);
            tweaks = List("Tối ưu", 390, "Trạng thái", 120, "Ghi chú", 380);

            var infoPanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(Px(4)) };
            infoPanel.Controls.Add(info);
            infoPanel.Resize += (s, e) => info.MaximumSize = new Size(Math.Max(200, infoPanel.ClientSize.Width - Px(30)), 0);
            Page("Tình trạng máy", "Xem máy chậm vì đâu trước khi dọn.", infoPanel, Btn("Kiểm tra lại", LoadInfo));
            Page("Dọn rác", "Không đụng tới tài liệu, ảnh, màn hình nền và thư mục Tải xuống của bạn.", junk,
                Btn("Dọn các mục đã chọn", CleanJunk, true), Btn("Quét lại", LoadJunk), Btn("Dọn thêm bằng công cụ Windows", () => Open(Util.SystemExe("cleanmgr.exe"))));

            var filter = Flow(new Label { Text = "Tìm:", AutoSize = true, Margin = new Padding(3, Px(7), 3, 3) }, search, quiet, restore);
            search.Width = Px(200); quiet.Margin = restore.Margin = new Padding(Px(12), Px(6), 3, 3);
            search.TextChanged += (s, e) => FillApps();
            appCount.Margin = new Padding(Px(12), Px(12), 3, 3);
            Page("Gỡ chương trình", "Tích vào những chương trình không cần rồi gỡ một lượt. Mục màu xám nên giữ lại.", apps,
                filter, Btn("Gỡ các mục đã chọn", RemoveApps, true), Btn("Chọn theo gợi ý", () => { foreach (var a in allApps.Where(a => a.Suggest)) chosen.Add(a); FillApps(); }), Btn("Bỏ chọn hết", () => { chosen.Clear(); FillApps(); }), Btn("Tải lại", LoadApps), appCount);
            apps.ItemChecked += (s, e) => { if (filling) return; var a = (AppItem)e.Item.Tag; if (e.Item.Checked) chosen.Add(a); else chosen.Remove(a); CountApps(); };

            Page("Khởi động cùng máy", "Tắt bớt để máy mở nhanh hơn. Chương trình vẫn còn, và bật lại được bất cứ lúc nào.", start,
                Btn("Tắt các mục đã chọn", () => SetStart(false), true), Btn("Bật các mục đã chọn", () => SetStart(true)), Btn("Tải lại", LoadStart));
            Page("Tăng tốc", "Các thay đổi này đều hoàn tác được.", tweaks,
                Btn("Áp dụng mục đã chọn", () => DoTweaks(true), true), Btn("Hoàn tác mục đã chọn", () => DoTweaks(false)), Btn("Tối ưu ổ cài Windows", Optimize));

            var bottom = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = Px(46), ColumnCount = 3, RowCount = 1, Padding = new Padding(Px(10), Px(5), Px(10), Px(5)), BackColor = Color.FromArgb(243, 245, 248) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Px(170))); bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.Margin = new Padding(3, Px(10), 3, Px(10));
            bottom.Controls.Add(status, 0, 0); bottom.Controls.Add(bar, 1, 0); bottom.Controls.Add(skipBtn, 2, 0);
            Controls.Add(tabs); Controls.Add(bottom);

            Shown += async (s, e) =>
            {
                LoadStart(); LoadTweaks();
                await Work("Đang kiểm tra máy…", () =>
                {
                    var r = Info.Report(); Ui(() => info.Text = r);
                    var j = ScanJunk(); Ui(() => ShowJunk(j));
                    Say("Đang đọc danh sách chương trình…");
                    var a = ReadApps(); Ui(() => { allApps = a; FillApps(); });
                });
            };
            FormClosing += (s, e) =>
            {
                if (busy && e.CloseReason == CloseReason.UserClosing && !Ask("Đang làm dở. Bạn vẫn muốn đóng?")) e.Cancel = true;
            };
        }

        // ---- khung giao diện
        Button Btn(string t, Action a, bool main = false)
        {
            var b = new Button { Text = t, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(Px(8), Px(3), Px(8), Px(3)), Margin = new Padding(3, 3, Px(6), 3), FlatStyle = FlatStyle.Flat, BackColor = main ? Color.FromArgb(0, 95, 184) : Color.White, ForeColor = main ? Color.White : Color.Black };
            b.FlatAppearance.BorderColor = main ? b.BackColor : Color.Silver;
            b.Click += (s, e) => a();
            return b;
        }
        FlowLayoutPanel Flow(params Control[] c)
        {
            var f = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            f.Controls.AddRange(c); return f;
        }
        ListView List(params object[] cols)
        {
            var l = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, ShowItemToolTips = true, HeaderStyle = ColumnHeaderStyle.Nonclickable, BorderStyle = BorderStyle.FixedSingle };
            for (int i = 0; i < cols.Length; i += 2) l.Columns.Add((string)cols[i], Px((int)cols[i + 1]));
            return l;
        }
        void Page(string title, string hint, Control body, params Control[] buttons)
        {
            var p = new TabPage(title) { BackColor = Color.White, Padding = new Padding(Px(10)) };
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            void Row(Control c, SizeType st) { t.RowStyles.Add(new RowStyle(st, 100)); t.Controls.Add(c, 0, t.RowStyles.Count - 1); }
            Row(new Label { Text = hint, AutoSize = true, Margin = new Padding(3, 3, 3, Px(8)) }, SizeType.AutoSize);
            if (buttons[0] is FlowLayoutPanel) { Row(buttons[0], SizeType.AutoSize); buttons = buttons.Skip(1).ToArray(); }
            Row(body, SizeType.Percent);
            Row(Flow(buttons), SizeType.AutoSize);
            p.Controls.Add(t); tabs.TabPages.Add(p);
        }

        void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) Invoke(a); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { } }
        void Say(string s) => Ui(() => status.Text = s);
        bool Ask(string s) => MessageBox.Show(this, s, "Dọn Máy", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        void Tell(string s) => MessageBox.Show(this, s, "Dọn Máy", MessageBoxButtons.OK, MessageBoxIcon.Information);
        void Open(string f) { try { Process.Start(f); } catch (Exception ex) { Tell("Không mở được: " + ex.Message); } }

        async Task Work(string msg, Action a)
        {
            if (busy) return;
            busy = true; tabs.Enabled = false; bar.Visible = true; status.Text = msg;
            string done = "Sẵn sàng";
            try { await Task.Run(a); }
            catch (Exception ex) { Util.Log(ex.ToString()); done = "Có lỗi: " + ex.Message; }
            busy = false; tabs.Enabled = true; bar.Visible = false; skipBtn.Visible = false; status.Text = done;
        }

        // ---- tình trạng
        async void LoadInfo() => await Work("Đang kiểm tra máy…", () => { var r = Info.Report(); Ui(() => info.Text = r); });

        // ---- rác
        List<JunkItem> ScanJunk() { var l = Junk.Build(); foreach (var i in l) { Say("Đang quét: " + i.Name + "…"); Junk.Measure(i); } return l; }
        void ShowJunk(List<JunkItem> l)
        {
            junk.Items.Clear();
            foreach (var i in l) junk.Items.Add(new ListViewItem(new[] { i.Name, Util.Size(i.Size), i.Note }) { Tag = i, Checked = i.Default && i.Size > 0 });
        }
        async void LoadJunk() => await Work("Đang quét…", () => { var l = ScanJunk(); Ui(() => ShowJunk(l)); });
        async void CleanJunk()
        {
            var sel = junk.CheckedItems.Cast<ListViewItem>().Select(i => (JunkItem)i.Tag).ToList();
            if (sel.Count == 0) { Tell("Bạn chưa chọn mục nào."); return; }
            if (!Ask("Xoá hẳn " + Util.Size(sel.Sum(x => x.Size)) + " trong " + sel.Count + " mục?\n\n" + string.Join("\n", sel.Select(x => "•  " + x.Name)) + (sel.Any(x => x.IsRecycleBin) ? "\n\nFile trong Thùng rác sẽ không lấy lại được." : ""))) return;
            long total = 0; var notes = new StringBuilder();
            await Work("Đang dọn…", () =>
            {
                foreach (var i in sel)
                {
                    Say("Đang dọn: " + i.Name + "…");
                    long n = Junk.Clean(i, out var why); total += n;
                    if (why != null) notes.AppendLine("•  " + i.Name + ": " + why);
                    Util.Log("Dọn " + i.Name + ": " + Util.Size(n) + (why == null ? "" : " (" + why + ")"));
                }
                var l = ScanJunk(); Ui(() => ShowJunk(l));
            });
            Tell("Đã dọn " + Util.Size(total) + "." + (notes.Length > 0 ? "\n\nChưa dọn được:\n" + notes : "") + "\n\nFile đang được sử dụng sẽ tự động được bỏ qua.");
        }

        // ---- chương trình
        List<AppItem> ReadApps() { var a = Apps.Desktop(); a.AddRange(Apps.Store()); return a; }
        async void LoadApps() => await Work("Đang đọc danh sách chương trình…", () => { var a = ReadApps(); Ui(() => { allApps = a; chosen.Clear(); FillApps(); }); });
        void FillApps()
        {
            filling = true; apps.BeginUpdate(); apps.Items.Clear();
            var q = search.Text.Trim();
            foreach (var a in allApps.Where(a => q == "" || (a.Name + " " + a.Publisher).IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0))
                apps.Items.Add(new ListViewItem(new[] { a.Name, a.Size > 0 ? Util.Size(a.Size) : "", a.Date, a.Keep ? "Nên giữ" : a.Suggest ? "Có thể gỡ" : "", a.Publisher })
                { Tag = a, Checked = chosen.Contains(a), ForeColor = a.Keep ? Color.Gray : Color.Black });
            apps.EndUpdate(); filling = false; CountApps();
        }
        void CountApps() => appCount.Text = "Đã chọn " + chosen.Count + " / " + allApps.Count;

        async void RemoveApps()
        {
            var sel = allApps.Where(chosen.Contains).ToList();
            if (sel.Count == 0) { Tell("Bạn chưa chọn chương trình nào."); return; }
            var names = string.Join("\n", sel.Take(20).Select(a => "•  " + a.Name)) + (sel.Count > 20 ? "\n… và " + (sel.Count - 20) + " chương trình khác" : "");
            if (!Ask("Gỡ " + sel.Count + " chương trình này?\n\n" + names)) return;
            var keep = sel.Where(a => a.Keep).ToList();
            if (keep.Count > 0 && !Ask("Những mục này nên giữ, gỡ đi có thể làm máy hoặc chương trình khác bị lỗi:\n\n" + string.Join("\n", keep.Take(20).Select(a => "•  " + a.Name)) + "\n\nBạn vẫn muốn gỡ?")) return;
            bool q = quiet.Checked;
            if (restore.Checked)
            {
                bool ok = false;
                await Work("Đang tạo điểm khôi phục, có thể mất vài phút…", () => ok = Util.CreateRestorePoint());
                if (!ok && !Ask("Không tạo được điểm khôi phục (thường do Windows đang tắt System Protection).\n\nVẫn tiếp tục gỡ?")) return;
            }
            int good = 0; var bad = new StringBuilder();
            await Work("Đang gỡ…", () =>
            {
                for (int i = 0; i < sel.Count; i++)
                {
                    var a = sel[i]; skip = false;
                    Say("Đang gỡ " + (i + 1) + "/" + sel.Count + ": " + a.Name);
                    Ui(() => skipBtn.Visible = !a.IsStore);
                    var why = Apps.Remove(a, q, () => skip);
                    if (why == null) good++; else bad.AppendLine("•  " + a.Name + ": " + why);
                    Util.Log("Gỡ " + a.Name + ": " + (why ?? "xong"));
                }
                Say("Đang đọc lại danh sách…");
                var l = ReadApps(); Ui(() => { allApps = l; chosen.Clear(); FillApps(); LoadStart(); });
            });
            Tell("Đã gỡ " + good + "/" + sel.Count + " chương trình." + (bad.Length > 0 ? "\n\nChưa gỡ được:\n" + bad : "") + "\n\nNên khởi động lại máy sau khi gỡ.");
        }

        // ---- khởi động
        void LoadStart()
        {
            start.Items.Clear();
            foreach (var s in Startup.List()) start.Items.Add(new ListViewItem(new[] { s.Name, s.Enabled ? "Bật" : "Tắt", s.Command }) { Tag = s, ForeColor = s.Enabled ? Color.Black : Color.Gray });
        }
        void SetStart(bool on)
        {
            var sel = start.CheckedItems.Cast<ListViewItem>().Select(i => (StartItem)i.Tag).ToList();
            if (sel.Count == 0) { Tell("Bạn chưa chọn mục nào."); return; }
            var bad = new StringBuilder();
            foreach (var s in sel) try { Startup.Set(s, on); } catch (Exception ex) { bad.AppendLine("•  " + s.Name + ": " + ex.Message); }
            LoadStart();
            status.Text = bad.Length > 0 ? "Có mục chưa đổi được" : "Đã " + (on ? "bật " : "tắt ") + sel.Count + " mục, có tác dụng từ lần mở máy sau";
            if (bad.Length > 0) Tell("Chưa đổi được:\n" + bad);
        }

        // ---- tăng tốc
        void LoadTweaks()
        {
            tweaks.Items.Clear();
            foreach (var t in Tweaks.All) { bool on = Tweaks.Applied(t); tweaks.Items.Add(new ListViewItem(new[] { t.Name, on ? "Đã áp dụng" : "Chưa", t.Note }) { Tag = t, Checked = !on && t.Default }); }
        }
        async void DoTweaks(bool on)
        {
            var sel = tweaks.CheckedItems.Cast<ListViewItem>().Select(i => (Tweak)i.Tag).ToList();
            if (sel.Count == 0) { Tell("Bạn chưa chọn mục nào."); return; }
            var bad = new StringBuilder();
            await Work("Đang thay đổi…", () => { foreach (var t in sel) { string why; try { why = on ? Tweaks.Apply(t) : Tweaks.Revert(t); } catch (Exception ex) { why = ex.Message; } if (why != null) bad.AppendLine("•  " + t.Name + ": " + why); } });
            LoadTweaks();
            Tell(bad.Length > 0 ? "Chưa làm được:\n" + bad : (on ? "Đã áp dụng." : "Đã hoàn tác.") + " Hãy khởi động lại máy để có tác dụng đầy đủ.");
        }
        async void Optimize()
        {
            if (!Ask("Tối ưu ổ cài Windows? Ổ SSD chỉ mất ít phút, ổ HDD có thể mất hàng giờ. Trong lúc đó hãy cắm sạc.")) return;
            int rc = 0;
            await Work("Đang tối ưu ổ cứng, có thể rất lâu…", () => rc = Util.Run(Util.SystemExe("defrag.exe"), Environment.GetEnvironmentVariable("SystemDrive") + " /O", out _, 6 * 3600 * 1000));
            Util.Log("Tối ưu ổ cứng: mã " + rc);
            Tell(rc == 0 ? "Đã tối ưu xong." : "Windows không tối ưu được ổ này (mã " + rc + ").");
        }
    }
}
